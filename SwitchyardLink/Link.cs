using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SwitchyardLink
{
    internal sealed class UpdateItem
    {
        public string Id, Name, Installed, Latest, Notes;
        public bool IsDll, BreaksPins, Queued;
    }

    internal sealed class NewMod
    {
        public string Title, Tagline, Slug, Repo;
        public bool Queued;
        public bool CanInstall => !string.IsNullOrEmpty(Repo);
    }

    internal sealed class WatchZip
    {
        public string FileName, Summary, Note;
        public bool IsDll, Queued;
    }

    internal enum LinkMode
    {
        Looking,    // first check still running
        Switchyard, // Switchyard is running: can queue updates
        Offline,    // Switchyard not running on this computer
    }

    // Talks to the Switchyard mod manager on this computer (http://127.0.0.1:<port>) and
    // nothing else: Switchyard does all the internet traffic. Switchyard installs queued
    // updates after the game closes, because the game keeps every mod's files open while it runs.
    internal sealed class Link : MonoBehaviour
    {
        private const int DefaultPort = 17420;
        private const float HeartbeatEvery = 10f, RetryEvery = 30f;

        internal LinkMode Mode = LinkMode.Looking;
        internal readonly List<UpdateItem> Updates = new List<UpdateItem>();
        // Mods new on railroadermods.com since Switchyard's previous check (Switchyard remembers the list).
        internal readonly List<NewMod> NewMods = new List<NewMod>();
        // Mod zips waiting in Switchyard's Watch Folder (e.g. DLL updates held while Railroader runs).
        internal readonly List<WatchZip> WatchZips = new List<WatchZip>();
        internal int SiteModCount;
        internal bool Busy, Relaunch;
        internal string Error = "", LastResult = "";
        internal int QueuedUpdateCount, QueuedWatchCount, Tracked;
        internal int QueuedCount => QueuedUpdateCount + QueuedWatchCount;
        internal string SwitchyardVersion = "";
        internal bool SelfUpdateAvailable, SelfCanApply, SelfUpdating;
        internal string SelfUpdateVersion = "";
        internal int Checks; // finished checks, so the panel can show a one-time "all good" notice

        private string _base;
        private string _railroaderDocs;
        private float _nextBeat, _nextRetry;
        private readonly ConcurrentQueue<Action> _mainThread = new ConcurrentQueue<Action>();

        private void Start()
        {
            _railroaderDocs = FindRailroaderDocs();
            Application.quitting += OnQuitting;
            CheckNow();
        }

        private void OnDestroy() => Application.quitting -= OnQuitting;

        private void Update()
        {
            while (_mainThread.TryDequeue(out Action a))
            {
                try { a(); }
                catch (Exception ex) { ModEntry.Log?.Error("SwitchyardLink: " + ex.Message); }
            }

            float now = Time.unscaledTime;
            if (Mode == LinkMode.Switchyard && now >= _nextBeat)
            {
                _nextBeat = now + HeartbeatEvery;
                Send("POST", "/api/game/heartbeat", "{}", 3000,
                    status => { if (!Busy && !string.IsNullOrEmpty(status)) ApplyStatus(status); },
                    null);
            }
            // Switchyard may be started after the game: look for it now and then.
            if (Mode == LinkMode.Offline && !Busy && now >= _nextRetry)
            {
                _nextRetry = now + RetryEvery;
                _base = "http://127.0.0.1:" + ReadPort();
                Send("GET", "/api/game/status", null, 1500, _ => CheckNow(), null);
            }
        }

        // Full check: Switchyard checks every tracked mod's repo and railroadermods.com.
        internal void CheckNow()
        {
            if (Busy)
                return;
            Busy = true;
            Error = "";
            _base = "http://127.0.0.1:" + ReadPort();
            Send("GET", "/api/game/status", null, 1500,
                status =>
                {
                    Mode = LinkMode.Switchyard;
                    ApplyStatus(status);
                    Send("POST", "/api/game/check", "{}", 180000,
                        checkedStatus =>
                        {
                            ApplyStatus(checkedStatus);
                            Busy = false;
                            Checks++;
                            ModEntry.Log?.Info($"SwitchyardLink: connected to Switchyard {SwitchyardVersion} at {_base}; {Tracked} mods tracked, {Updates.Count} update(s)");
                        },
                        err => { Error = "Switchyard couldn't check for updates: " + err; Busy = false; Checks++; });
                },
                _ =>
                {
                    Mode = LinkMode.Offline;
                    Updates.Clear();
                    NewMods.Clear();
                    WatchZips.Clear();
                    SelfUpdateAvailable = false;
                    SelfUpdateVersion = "";
                    SelfCanApply = false;
                    SelfUpdating = false;
                    QueuedUpdateCount = 0;
                    QueuedWatchCount = 0;
                    Busy = false;
                    Checks++;
                });
        }

        // Queue updates to install when the game closes (ids empty and all=false clears the queue).
        internal void Queue(IEnumerable<string> ids, bool all)
        {
            var body = new JObject
            {
                ["ids"] = new JArray(ids ?? Array.Empty<string>()),
                ["all"] = all,
                ["relaunch"] = Relaunch,
            };
            Busy = true;
            Send("POST", "/api/game/queue", body.ToString(), 10000,
                status => { ApplyStatus(status); Busy = false; },
                err => { Error = "Couldn't reach Switchyard: " + err; Busy = false; });
        }

        // Install a new railroadermods.com mod when the game closes (or take it off the queue).
        internal void QueueNewMod(string slug, bool queue)
        {
            var body = new JObject { ["slug"] = slug, ["queue"] = queue, ["relaunch"] = Relaunch };
            Busy = true;
            Send("POST", "/api/game/queue-new", body.ToString(), 60000,
                status => { ApplyStatus(status); Busy = false; },
                err => { Error = "Couldn't queue that mod: " + err; Busy = false; });
        }

        // Ask Switchyard to open its web UI to a specific tab (e.g. "settings").
        internal void OpenSwitchyardUI(string view = "settings")
        {
            var body = new JObject { ["view"] = view ?? "" };
            Send("POST", "/api/game/open-ui", body.ToString(), 5000, null,
                err => Error = "Couldn't open Switchyard: " + err);
        }

        // Tell Switchyard to download its latest release and restart itself cleanly.
        internal void ApplySelfUpdate()
        {
            if (SelfUpdating)
                return;
            SelfUpdating = true;
            Error = "";
            string target = SelfUpdateVersion;
            Send("POST", "/api/self-update/apply", "{}", 180000,
                _ =>
                {
                    SelfUpdating = false;
                    SelfUpdateAvailable = false;
                    LastResult = string.IsNullOrEmpty(target)
                        ? "Switchyard updated and restarted"
                        : $"Switchyard updated to {target} and restarted";
                },
                err =>
                {
                    SelfUpdating = false;
                    Error = "Couldn't update Switchyard: " + err;
                });
        }

        // Ask Switchyard to open its Discover tab in the browser showing this mod's
        // brief description and a link the player can click.
        internal void OpenInSwitchyard(string slug)
        {
            var body = new JObject { ["slug"] = slug ?? "" };
            Send("POST", "/api/game/open-mod", body.ToString(), 5000, null,
                err => Error = "Couldn't open Switchyard: " + err);
        }

        // Queue (or unqueue) watch-folder mod zip(s) to install when the game closes.
        internal void QueueWatchZip(string fileName, bool queue, bool all = false)
        {
            var body = new JObject
            {
                ["fileName"] = fileName ?? "",
                ["all"] = all,
                ["queue"] = queue,
                ["relaunch"] = Relaunch,
            };
            Busy = true;
            Send("POST", "/api/game/queue-watch", body.ToString(), 10000,
                status => { ApplyStatus(status); Busy = false; },
                err => { Error = "Couldn't queue that zip: " + err; Busy = false; });
        }

        // Dismiss one watch-folder zip (or all when fileName is empty).
        internal void DismissWatchZips(string fileName = "")
        {
            if (string.IsNullOrEmpty(fileName))
                WatchZips.Clear();
            else
                WatchZips.RemoveAll(z => z.FileName == fileName);
            var body = new JObject { ["fileName"] = fileName ?? "" };
            Send("POST", "/api/watch/dismiss", body.ToString(), 5000,
                _ => Send("GET", "/api/game/status", null, 3000, s => { if (!Busy && !string.IsNullOrEmpty(s)) ApplyStatus(s); }, null),
                null);
        }

        // The player has seen the new-mods list: Switchyard stops showing it.
        internal void DismissNews()
        {
            NewMods.Clear();
            Send("POST", "/api/site/dismiss", "{}", 5000, null, null);
        }

        private void ApplyStatus(string json)
        {
            JObject o = JObject.Parse(json);
            Updates.Clear();
            foreach (JToken u in o["updates"] ?? new JArray())
            {
                Updates.Add(new UpdateItem
                {
                    Id = (string)u["id"],
                    Name = (string)u["name"],
                    Installed = (string)u["installedVersion"],
                    Latest = (string)u["latestVersion"],
                    Notes = (string)u["notes"],
                    IsDll = (bool?)u["isDll"] ?? false,
                    BreaksPins = (bool?)u["breaksPins"] ?? false,
                    Queued = (bool?)u["queued"] ?? false,
                });
            }
            QueuedUpdateCount = (o["queued"] as JArray)?.Count ?? 0;
            QueuedWatchCount = (o["queuedWatch"] as JArray)?.Count ?? 0;
            if (QueuedCount > 0)
                Relaunch = (bool?)o["relaunch"] ?? Relaunch;
            LastResult = (string)o["lastResult"] ?? "";
            Tracked = (int?)o["tracked"] ?? Tracked;
            if (o["site"] is JObject site)
            {
                NewMods.Clear();
                foreach (JToken m in site["newMods"] ?? new JArray())
                    NewMods.Add(new NewMod
                    {
                        Title = (string)m["title"],
                        Tagline = (string)m["tagline"],
                        Slug = (string)m["slug"],
                        Repo = ((string)m["repo"] ?? "").Trim(),
                        Queued = (bool?)m["queued"] ?? false,
                    });
                SiteModCount = (int?)site["modCount"] ?? SiteModCount;
            }
            if (o["watch"] is JObject watch)
            {
                WatchZips.Clear();
                foreach (JToken z in watch["pending"] ?? new JArray())
                {
                    string fileName = (string)z["fileName"] ?? "";
                    var parts = new List<string>();
                    bool isDll = false;
                    foreach (JToken m in z["mods"] ?? new JArray())
                    {
                        string name = (string)m["name"] ?? "";
                        string ver = (string)m["version"] ?? "";
                        if ((bool?)m["isDll"] ?? false)
                            isDll = true;
                        if (!string.IsNullOrEmpty(name))
                            parts.Add(string.IsNullOrEmpty(ver) ? name : name + " " + ver);
                    }
                    WatchZips.Add(new WatchZip
                    {
                        FileName = fileName,
                        Summary = parts.Count > 0 ? string.Join(", ", parts) : fileName,
                        Note = (string)z["note"] ?? "",
                        IsDll = isDll,
                        Queued = (bool?)z["queued"] ?? false,
                    });
                }
            }
            if (o["selfUpdate"] is JObject su)
            {
                SelfUpdateAvailable = (bool?)su["updateAvailable"] ?? false;
                SelfUpdateVersion = (string)su["latestVersion"] ?? "";
                SelfCanApply = (bool?)su["canSelfUpdate"] ?? false;
            }
            SwitchyardVersion = (string)o["switchyardVersion"] ?? SwitchyardVersion;
        }

        // Tell Switchyard the game is closing so it can install the queue. Must be
        // synchronous: the game exits right after this returns.
        private void OnQuitting()
        {
            if (Mode != LinkMode.Switchyard || string.IsNullOrEmpty(_base))
                return;
            try
            {
                HttpWebRequest req = NewRequest("POST", "/api/game/exit", 1500);
                byte[] body = Encoding.UTF8.GetBytes(Relaunch ? "{\"relaunch\":true}" : "{\"relaunch\":false}");
                req.ContentLength = body.Length;
                using (Stream s = req.GetRequestStream())
                    s.Write(body, 0, body.Length);
                using (req.GetResponse()) { }
            }
            catch (Exception)
            {
                // Switchyard also notices when the heartbeats stop.
            }
        }

        // Sends a request to Switchyard on a worker thread; callbacks run on the main thread.
        private void Send(string method, string path, string json, int timeoutMs, Action<string> ok, Action<string> fail)
        {
            string baseUrl = _base;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    HttpWebRequest req = NewRequest(method, path, timeoutMs, baseUrl);
                    if (json != null)
                    {
                        byte[] body = Encoding.UTF8.GetBytes(json);
                        req.ContentLength = body.Length;
                        using (Stream s = req.GetRequestStream())
                            s.Write(body, 0, body.Length);
                    }
                    string text;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream()))
                        text = reader.ReadToEnd();
                    if (ok != null)
                        _mainThread.Enqueue(() => ok(text));
                }
                catch (Exception ex)
                {
                    string msg = ex is WebException we && we.Response is HttpWebResponse r
                        ? ((int)r.StatusCode) + " " + r.StatusDescription
                        : ex.Message;
                    if (fail != null)
                        _mainThread.Enqueue(() => fail(msg));
                }
            });
        }

        private HttpWebRequest NewRequest(string method, string path, int timeoutMs, string baseUrl = null)
        {
            var req = (HttpWebRequest)WebRequest.Create((baseUrl ?? _base) + path);
            req.Method = method;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null; // never send local traffic through a system proxy
            req.Headers["X-Switchyard-Request"] = "1";
            if (method != "GET")
                req.ContentType = "application/json";
            return req;
        }

        // Switchyard writes <Documents>/Railroader/switchyard.json with its port.
        private int ReadPort()
        {
            try
            {
                string file = _railroaderDocs == null ? null : Path.Combine(_railroaderDocs, "switchyard.json");
                if (file != null && File.Exists(file))
                {
                    int port = (int?)JObject.Parse(File.ReadAllText(file))["port"] ?? 0;
                    if (port > 0 && port < 65536)
                        return port;
                }
            }
            catch (Exception)
            {
                // Fall back to the default port.
            }
            return DefaultPort;
        }

        // This DLL lives in <Documents>/Railroader/Mods/<mod>/ (or ModDev/<mod>/).
        private static string FindRailroaderDocs()
        {
            try
            {
                string modDir = Path.GetDirectoryName(typeof(Link).Assembly.Location);
                string docs = Path.GetDirectoryName(Path.GetDirectoryName(modDir));
                if (docs != null && Directory.Exists(Path.Combine(docs, "Mods")))
                    return docs;
            }
            catch (Exception)
            {
                // Assembly.Location can be empty if the loader loads from bytes.
            }
            string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Railroader");
            return Directory.Exists(fallback) ? fallback : null;
        }
    }
}
