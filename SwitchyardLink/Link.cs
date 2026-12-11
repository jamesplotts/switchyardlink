using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace SwitchyardLink
{
    internal sealed class UpdateItem
    {
        public string Id, Name, Installed, Latest, Notes, Slug;
        public bool IsDll, BreaksPins, Queued;
    }

    internal sealed class NewMod
    {
        public string Title, Tagline, Slug;
    }

    internal enum LinkMode
    {
        Looking,    // first check still running
        Switchyard, // Switchyard is running: can queue updates
        SiteOnly,   // Switchyard not running: updates found via railroadermods.com
        Offline,    // neither reachable
    }

    // Talks to the Switchyard mod manager on this computer (http://127.0.0.1:<port>).
    // Switchyard installs queued updates after the game closes, because the game keeps
    // every mod's files open while it runs. Without Switchyard, it compares installed
    // mods with railroadermods.com.
    internal sealed class Link : MonoBehaviour
    {
        private const int DefaultPort = 17420;
        private const float HeartbeatEvery = 10f, RetryEvery = 30f;
        private const string SiteCatalog = "https://railroadermods.com/mods.json";

        internal LinkMode Mode = LinkMode.Looking;
        internal readonly List<UpdateItem> Updates = new List<UpdateItem>();
        // Mods new on railroadermods.com since Switchyard's previous check (Switchyard remembers the list).
        internal readonly List<NewMod> NewMods = new List<NewMod>();
        internal int SiteModCount;
        internal bool Busy, Relaunch;
        internal string Error = "", LastResult = "";
        internal int QueuedCount, Tracked;
        internal string SwitchyardVersion = "";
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
                Send("POST", "/api/game/heartbeat", "{}", 3000, null, null);
            }
            // Switchyard may be started after the game: look for it now and then.
            if ((Mode == LinkMode.SiteOnly || Mode == LinkMode.Offline) && !Busy && now >= _nextRetry)
            {
                _nextRetry = now + RetryEvery;
                _base = "http://127.0.0.1:" + ReadPort();
                Send("GET", "/api/game/status", null, 1500, _ => CheckNow(), null);
            }
        }

        // Full check: Switchyard first (it checks every tracked mod's repo), else the site.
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
                _ => StartCoroutine(CheckSite()));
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
            QueuedCount = (o["queued"] as JArray)?.Count ?? 0;
            if (QueuedCount > 0)
                Relaunch = (bool?)o["relaunch"] ?? Relaunch;
            LastResult = (string)o["lastResult"] ?? "";
            Tracked = (int?)o["tracked"] ?? Tracked;
            if (o["site"] is JObject site)
            {
                NewMods.Clear();
                foreach (JToken m in site["newMods"] ?? new JArray())
                    NewMods.Add(new NewMod { Title = (string)m["title"], Tagline = (string)m["tagline"], Slug = (string)m["slug"] });
                SiteModCount = (int?)site["modCount"] ?? SiteModCount;
            }
            SwitchyardVersion = (string)o["switchyardVersion"] ?? SwitchyardVersion;
        }

        // Without Switchyard: compare Mods/*/Info.json versions with railroadermods.com.
        private IEnumerator CheckSite()
        {
            Dictionary<string, (string name, string version)> installed = ScanInstalledMods();
            using (UnityWebRequest req = UnityWebRequest.Get(SiteCatalog))
            {
                req.timeout = 20;
                yield return req.SendWebRequest();
                Updates.Clear();
                NewMods.Clear();
                QueuedCount = 0;
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Mode = LinkMode.Offline;
                    Error = "Couldn't reach Switchyard or railroadermods.com.";
                    Busy = false;
                    Checks++;
                    yield break;
                }
                try
                {
                    foreach (JToken m in JArray.Parse(req.downloadHandler.text))
                    {
                        string id = ((string)m["identifier"] ?? "").ToLowerInvariant();
                        if (id == "" || !installed.TryGetValue(id, out var mine))
                            continue;
                        string latest = (string)m["version"] ?? "";
                        if (Versions.Compare(latest, mine.version) <= 0)
                            continue;
                        Updates.Add(new UpdateItem
                        {
                            Id = id,
                            Name = (string)m["title"] ?? mine.name,
                            Installed = mine.version,
                            Latest = latest,
                            Notes = (string)m["tagline"],
                            Slug = (string)m["slug"],
                            IsDll = (string)m["kind"] == "dll",
                        });
                    }
                    Updates.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                    Mode = LinkMode.SiteOnly;
                    Tracked = installed.Count;
                    ModEntry.Log?.Info($"SwitchyardLink: Switchyard not running; compared {installed.Count} installed mods with railroadermods.com, {Updates.Count} update(s)");
                }
                catch (Exception ex)
                {
                    Mode = LinkMode.Offline;
                    Error = "Couldn't read the railroadermods.com catalog: " + ex.Message;
                }
            }
            Busy = false;
            Checks++;
        }

        private Dictionary<string, (string name, string version)> ScanInstalledMods()
        {
            var found = new Dictionary<string, (string name, string version)>();
            if (_railroaderDocs == null)
                return found;
            string modsDir = Path.Combine(_railroaderDocs, "Mods");
            if (!Directory.Exists(modsDir))
                return found;
            foreach (string dir in Directory.GetDirectories(modsDir))
            {
                string info = Path.Combine(dir, "Info.json");
                if (!File.Exists(info))
                    continue;
                try
                {
                    JObject o = JObject.Parse(File.ReadAllText(info));
                    string id = ((string)o["identifier"] ?? "").ToLowerInvariant();
                    if (id != "")
                        found[id] = ((string)o["name"] ?? Path.GetFileName(dir), (string)o["version"] ?? "");
                }
                catch (Exception)
                {
                    // A broken Info.json in someone else's mod is not our problem.
                }
            }
            return found;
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

    internal static class Versions
    {
        // Compares "v1.2.10" style versions numerically; non-numeric parts compare as text.
        public static int Compare(string a, string b)
        {
            string[] pa = Clean(a).Split('.', '-', '+'), pb = Clean(b).Split('.', '-', '+');
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                string x = i < pa.Length ? pa[i] : "0", y = i < pb.Length ? pb[i] : "0";
                int c = int.TryParse(x, out int nx) && int.TryParse(y, out int ny)
                    ? nx.CompareTo(ny)
                    : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
                if (c != 0)
                    return c;
            }
            return 0;
        }

        private static string Clean(string v) => (v ?? "").Trim().TrimStart('v', 'V');
    }
}
