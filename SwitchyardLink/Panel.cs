using System;
using System.Collections.Generic;
using System.Linq;
using Game.State;
using Network;
using UI.CarEditor;
using UI.Menu;
using UnityEngine;

namespace SwitchyardLink
{
    // A small notice in the lower-right corner when updates are available, and a
    // window listing them. Drawn with IMGUI at a 1080p layout scaled to the screen.
    internal sealed class Panel : MonoBehaviour
    {
        internal Link Link;

        private const float RefHeight = 1080f;

        private const float NoticeSeconds = 10f;
        private bool _open, _dismissed, _newsDismissed, _watchDismissed, _selfUpdDismissed;
        private bool _confirmQuit, _savingToQuit;
        private string _lastWatchKey = "", _lastSelfUpdVer = "";
        private readonly HashSet<string> _seenNewsSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _noticeForCheck;      // which check the "all good" notice belongs to
        private float _noticeUntil = -1f;
        private Rect _windowRect = new Rect(0, 0, 780, 600);
        private Vector2 _scroll;
        private readonly HashSet<string> _selected = new HashSet<string>();
        private bool _selectionSeeded;
        private GUIStyle _wrap, _small;

        // Solid dark styles: the default IMGUI skin is see-through and hard to read over the game.
        private const float BottomMargin = 150f; // clear of the game's version text
        private GUIStyle _window, _button, _box, _label, _toggle;
        private readonly List<Texture2D> _textures = new List<Texture2D>();

        private void OnGUI()
        {
            if (Link == null)
                return;
            EnsureStyles();
            GUISkin skin = GUI.skin;
            GUIStyle oldButton = skin.button, oldBox = skin.box, oldLabel = skin.label, oldToggle = skin.toggle;
            skin.button = _button;
            skin.box = _box;
            skin.label = _label;
            skin.toggle = _toggle;
            try
            {
                Draw();
            }
            finally
            {
                // Put the shared skin back so other mods' windows look as before.
                skin.button = oldButton;
                skin.box = oldBox;
                skin.label = oldLabel;
                skin.toggle = oldToggle;
            }
        }

        private void OnDestroy()
        {
            foreach (Texture2D t in _textures)
                if (t != null)
                    Destroy(t);
        }

        private void Draw()
        {
            float scale = Screen.height / RefHeight;
            Matrix4x4 was = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale, h = Screen.height / scale;

            // Ctrl+Shift+U opens or closes the window at any time.
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.U && e.control && e.shift)
            {
                _open = !_open;
                if (_open)
                    SeedSelection();
                else
                    _confirmQuit = false;
                e.Use();
            }

            string watchKey = string.Join("|", Link.WatchZips.Select(z => z.FileName));
            if (watchKey != _lastWatchKey)
            {
                if (!string.IsNullOrEmpty(watchKey))
                    _watchDismissed = false;
                _lastWatchKey = watchKey;
            }
            if (Link.SelfUpdateAvailable && Link.SelfUpdateVersion != _lastSelfUpdVer)
            {
                _selfUpdDismissed = false;
                _lastSelfUpdVer = Link.SelfUpdateVersion;
            }
            if (Link.NewMods.Any(m => !string.IsNullOrEmpty(m.Slug) && !_seenNewsSlugs.Contains(m.Slug)))
                _newsDismissed = false;

            if (!_open)
            {
                float y = h - BottomMargin;
                bool showedBottom = false;
                if (!_dismissed && (Link.Updates.Count > 0 || Link.QueuedCount > 0))
                {
                    DrawBadge(w, y);
                    y -= 60f;
                    showedBottom = true;
                }
                if (!_watchDismissed && Link.WatchZips.Count > 0)
                {
                    DrawWatchBadge(w, y);
                    y -= 60f;
                    showedBottom = true;
                }
                if (!_selfUpdDismissed && Link.SelfUpdateAvailable)
                {
                    DrawSelfUpdateBadge(w, y);
                    y -= 60f;
                    showedBottom = true;
                }
                if (!_newsDismissed && Link.NewMods.Count > 0)
                {
                    DrawNewsBadge(w, y);
                    showedBottom = true;
                }
                if (!showedBottom)
                    DrawStartupNotice(w, h);
            }

            if (_open)
            {
                if (_windowRect.x == 0 && _windowRect.y == 0)
                    _windowRect.position = new Vector2((w - _windowRect.width) / 2f, (h - _windowRect.height) / 2f);
                _windowRect = GUI.Window(0x5717C4, _windowRect, DrawWindow, "Switchyard Link", _window);
            }
            GUI.matrix = was;
        }

        private void DrawBadge(float w, float y)
        {
            int n = Link.Updates.Count;
            string text = Link.QueuedCount > 0
                ? $"{Link.QueuedCount} mod{S(Link.QueuedCount)} install when you quit"
                : $"{n} mod update{S(n)} available";
            var rect = new Rect(w - 460f, y, 440f, 50f);
            if (GUI.Button(rect, text))
            {
                _open = true;
                SeedSelection();
            }
            if (GUI.Button(new Rect(rect.x - 44f, rect.y + 9f, 34f, 32f), "x"))
                _dismissed = true;
        }

        // Mod zips waiting in Switchyard's Watch Folder.
        private void DrawWatchBadge(float w, float y)
        {
            int n = Link.WatchZips.Count;
            var rect = new Rect(w - 460f, y, 440f, 50f);
            if (GUI.Button(rect, $"{n} downloaded mod zip{S(n)} ready"))
            {
                _open = true;
                SeedSelection();
            }
            if (GUI.Button(new Rect(rect.x - 44f, rect.y + 9f, 34f, 32f), "x"))
                _watchDismissed = true;
        }

        // New version of the Switchyard mod manager itself.
        private void DrawSelfUpdateBadge(float w, float y)
        {
            string ver = string.IsNullOrEmpty(Link.SelfUpdateVersion) ? "update" : Link.SelfUpdateVersion;
            var rect = new Rect(w - 460f, y, 440f, 50f);
            if (GUI.Button(rect, $"Switchyard {ver} available"))
            {
                _open = true;
                SeedSelection();
            }
            if (GUI.Button(new Rect(rect.x - 44f, rect.y + 9f, 34f, 32f), "x"))
                _selfUpdDismissed = true;
        }

        private void DrawSelfUpdate()
        {
            GUILayout.BeginHorizontal();
            string cur = string.IsNullOrEmpty(Link.SwitchyardVersion) ? "" : $"  <color=#999999>(running {Esc(Link.SwitchyardVersion)})</color>";
            GUILayout.Label($"<b>Switchyard {Esc(Link.SelfUpdateVersion)} is available</b>{cur}", _wrap);
            if (Link.SelfCanApply)
            {
                GUI.enabled = !Link.SelfUpdating && !Link.Busy;
                if (GUILayout.Button(Link.SelfUpdating ? "Updating…" : "Update Switchyard", GUILayout.Width(200)))
                    Link.ApplySelfUpdate();
                GUI.enabled = true;
            }
            if (GUILayout.Button("Open Switchyard", GUILayout.Width(175)))
                Link.OpenSwitchyardUI("settings");
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
        }

        // New mods on railroadermods.com since the last check.
        private void DrawNewsBadge(float w, float y)
        {
            int n = Link.NewMods.Count;
            var rect = new Rect(w - 460f, y, 440f, 50f);
            if (GUI.Button(rect, $"{n} new mod{S(n)} on railroadermods.com"))
            {
                _open = true;
                SeedSelection();
            }
            if (GUI.Button(new Rect(rect.x - 44f, rect.y + 9f, 34f, 32f), "x"))
            {
                MarkNewsSeen();
                _newsDismissed = true;
                Link.DismissNews();
            }
        }

        private void MarkNewsSeen()
        {
            foreach (NewMod m in Link.NewMods)
                if (!string.IsNullOrEmpty(m.Slug))
                    _seenNewsSlugs.Add(m.Slug);
        }

        private void DrawWatchZips()
        {
            int n = Link.WatchZips.Count;
            bool anyUnqueued = Link.WatchZips.Any(z => !z.Queued);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>Ready in Watch Folder</b>  <color=#999999>{n} zip{S(n)}</color>", _wrap);
            GUI.enabled = !Link.Busy;
            if (anyUnqueued && n > 1 && GUILayout.Button("Install all when I quit", GUILayout.Width(220)))
                Link.QueueWatchZip("", true, true);
            if (GUILayout.Button("Dismiss", GUILayout.Width(110)))
                Link.DismissWatchZips();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            foreach (WatchZip z in Link.WatchZips.ToList())
            {
                GUILayout.BeginHorizontal();
                string kind = z.IsDll ? "code mod" : "data mod";
                GUILayout.Label($"<b>{Esc(z.Summary)}</b>  <color=#999999>({kind})</color>", _wrap);
                GUI.enabled = !Link.Busy;
                if (z.Queued)
                {
                    if (GUILayout.Button("Queued (undo)", GUILayout.Width(170)))
                        Link.QueueWatchZip(z.FileName, false);
                }
                else if (GUILayout.Button("Install when I quit", GUILayout.Width(210)))
                    Link.QueueWatchZip(z.FileName, true);
                if (GUILayout.Button("x", GUILayout.Width(36)))
                    Link.DismissWatchZips(z.FileName);
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(10);
        }

        private void DrawNewMods()
        {
            int n = Link.NewMods.Count;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>New on railroadermods.com</b>  <color=#999999>{n} mod{S(n)} · {Link.SiteModCount} on the site now</color>", _wrap);
            if (GUILayout.Button("Dismiss", GUILayout.Width(120)))
                Link.DismissNews();
            GUILayout.EndHorizontal();
            foreach (NewMod m in Link.NewMods.Take(4).ToList())
            {
                GUILayout.BeginHorizontal();
                string tag = string.IsNullOrEmpty(m.Tagline) ? "" : $"  <color=#999999>{Esc(FirstLines(m.Tagline, 90))}</color>";
                GUILayout.Label($"<b>{Esc(m.Title)}</b>{tag}", _wrap);
                if (!string.IsNullOrEmpty(m.Slug) && GUILayout.Button("View in Switchyard", GUILayout.Width(185)))
                    Link.OpenInSwitchyard(m.Slug);
                if (m.Queued || m.CanInstall)
                {
                    GUI.enabled = !Link.Busy;
                    if (m.Queued)
                    {
                        if (GUILayout.Button("Queued (undo)", GUILayout.Width(170)))
                            Link.QueueNewMod(m.Slug, false);
                    }
                    else if (GUILayout.Button("Install when I quit", GUILayout.Width(210)))
                        Link.QueueNewMod(m.Slug, true);
                    GUI.enabled = true;
                }
                GUILayout.EndHorizontal();
            }
            if (n > 4 && GUILayout.Button($"See all {n} in Switchyard"))
                Link.OpenInSwitchyard("");
            GUILayout.Space(10);
        }

        // After each first-time check with nothing to update, say so briefly, so players can
        // tell the mod is working.
        private void DrawStartupNotice(float w, float h)
        {
            if (Link.Checks == 0 || Link.Updates.Count > 0 || _dismissed)
                return;
            if (_noticeForCheck == 0)
            {
                _noticeForCheck = 1;
                _noticeUntil = Time.unscaledTime + NoticeSeconds;
            }
            if (Time.unscaledTime > _noticeUntil)
                return;
            string text;
            switch (Link.Mode)
            {
                case LinkMode.Switchyard:
                    text = string.IsNullOrEmpty(Link.LastResult)
                        ? $"Switchyard Link: connected to Switchyard {Link.SwitchyardVersion} · all {Link.Tracked} mods up to date"
                        : $"Switchyard: {Link.LastResult} · all {Link.Tracked} mods up to date";
                    break;
                default:
                    text = "Switchyard Link: Switchyard isn't running";
                    break;
            }
            var rect = new Rect(w - 900f, h - BottomMargin, 880f, 50f);
            GUI.Box(rect, "");
            GUI.Label(new Rect(rect.x + 14f, rect.y + 12f, rect.width - 28f, 30f), text + "   (Ctrl+Shift+U)", _wrap);
        }

        private void DrawWindow(int id)
        {
            GUILayout.Space(4);
            if (Link.SelfUpdateAvailable || Link.SelfUpdating)
            {
                _selfUpdDismissed = true; // seen
                DrawSelfUpdate();
            }
            if (Link.WatchZips.Count > 0)
            {
                _watchDismissed = true; // seen
                DrawWatchZips();
            }
            if (Link.NewMods.Count > 0)
            {
                MarkNewsSeen();
                _newsDismissed = true; // seen
                DrawNewMods();
            }
            switch (Link.Mode)
            {
                case LinkMode.Looking:
                    GUILayout.Label("Looking for Switchyard…", _wrap);
                    break;
                case LinkMode.Switchyard:
                    DrawSwitchyard();
                    break;
                default:
                    GUILayout.Label("Switchyard isn't running. Start it to see mod updates and new mods here " +
                                    "(it will be noticed automatically). This mod only talks to Switchyard on this computer.", _wrap);
                    GUILayout.Label("Get Switchyard (free mod manager) at github.com/jamesplotts/switchyard or railroadermods.com.", _small);
                    break;
            }

            if (!string.IsNullOrEmpty(Link.Error))
                GUILayout.Label(Link.Error, _wrap);

            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            GUI.enabled = !Link.Busy;
            if (GUILayout.Button("Check again", GUILayout.Width(160)))
            {
                _selectionSeeded = false;
                Link.CheckNow();
            }
            GUI.enabled = true;
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", GUILayout.Width(130)))
            {
                _open = false;
                _confirmQuit = false;
            }
            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0, 0, 10000, 22));
        }

        private void DrawSwitchyard()
        {
            if (!string.IsNullOrEmpty(Link.LastResult))
                GUILayout.Label("Last time: " + Link.LastResult + ".", _small);

            if (Link.Busy && Link.Updates.Count == 0)
            {
                GUILayout.Label("Switchyard is checking your mods for updates…", _wrap);
                return;
            }
            if (Link.Updates.Count == 0)
            {
                GUILayout.Label($"All {Link.Tracked} mods Switchyard tracks are up to date (Switchyard {Link.SwitchyardVersion}).", _wrap);
                DrawQueued();
                return;
            }
            SeedSelection();

            GUILayout.Label("Updates can't be installed while Railroader is running. Pick the ones you want, " +
                            "and Switchyard installs them as soon as you quit the game.", _wrap);
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(270));
            foreach (UpdateItem u in Link.Updates)
            {
                GUILayout.BeginHorizontal();
                GUI.enabled = !u.BreaksPins;
                bool on = _selected.Contains(u.Id);
                bool now = GUILayout.Toggle(on, "", GUILayout.Width(28));
                if (now != on)
                {
                    if (now) _selected.Add(u.Id); else _selected.Remove(u.Id);
                }
                GUI.enabled = true;
                string kind = u.IsDll ? "code mod" : "data mod";
                string queued = u.Queued ? "  · queued" : "";
                GUILayout.Label($"<b>{Esc(u.Name)}</b>  {Esc(u.Installed)} → {Esc(u.Latest)}  <color=#999999>({kind}){queued}</color>", _wrap);
                GUILayout.EndHorizontal();
                if (u.BreaksPins)
                    GUILayout.Label("    Held back: another mod you have needs the current version.", _small);
                else if (!string.IsNullOrEmpty(u.Notes))
                    GUILayout.Label("    " + Esc(FirstLines(u.Notes, 160)), _small);
            }
            GUILayout.EndScrollView();

            bool relaunch = GUILayout.Toggle(Link.Relaunch, " Start Railroader again after updating (through Steam)");
            if (relaunch != Link.Relaunch)
            {
                Link.Relaunch = relaunch;
                // Already queued: tell Switchyard about the new choice now.
                if (Link.QueuedCount > 0 && !Link.Busy)
                    Link.Queue(Link.Updates.Where(u => u.Queued).Select(u => u.Id).ToList(), false);
            }

            GUILayout.BeginHorizontal();
            GUI.enabled = !Link.Busy && _selected.Count > 0;
            if (GUILayout.Button($"Update {_selected.Count} when I quit"))
                Link.Queue(_selected.ToList(), false);
            GUI.enabled = !Link.Busy && Link.QueuedUpdateCount > 0;
            if (GUILayout.Button("Cancel queued updates"))
                Link.Queue(null, false);
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            DrawQueued();
        }

        private void DrawQueued()
        {
            if (Link.QueuedCount == 0)
            {
                _confirmQuit = false;
                return;
            }
            GUILayout.Label($"{Link.QueuedCount} mod{S(Link.QueuedCount)} will install when you quit Railroader.", _wrap);
            if (Link.Updates.Count == 0)
            {
                bool relaunch = GUILayout.Toggle(Link.Relaunch, " Start Railroader again afterwards (through Steam)");
                if (relaunch != Link.Relaunch)
                {
                    Link.Relaunch = relaunch;
                    if (!Link.Busy)
                        Link.Queue(new string[0], true);
                }
            }

            if (_savingToQuit)
            {
                GUILayout.Label("Saving your game before quitting…", _wrap);
                return;
            }

            if (_confirmQuit && !IsInLoadedGame())
                _confirmQuit = false;

            if (_confirmQuit)
            {
                bool canSave = CanSaveCurrentGame();
                string rrName = CurrentRailroadName();
                string prompt = canSave
                    ? (string.IsNullOrEmpty(rrName)
                        ? "<b>Save your game before quitting Railroader?</b>"
                        : $"<b>Save \"{Esc(rrName)}\" before quitting Railroader?</b>")
                    : "<b>Quit Railroader now and install queued mods?</b>";
                GUILayout.Label(prompt, _wrap);
                GUILayout.BeginHorizontal();
                if (canSave && GUILayout.Button("Save & Quit"))
                {
                    _confirmQuit = false;
                    _savingToQuit = true;
                    _open = false; // keep Railroader's own overwrite/save alerts uncovered if shown
                    Link.Error = "";
                    try
                    {
                        PauseMenu.RequestSaveGame(
                            () =>
                            {
                                _savingToQuit = false;
                                Application.Quit();
                            },
                            () =>
                            {
                                _savingToQuit = false;
                                _open = true;
                                Link.Error = "Save was cancelled or failed — Railroader was not closed.";
                            });
                    }
                    catch (Exception ex)
                    {
                        _savingToQuit = false;
                        _open = true;
                        Link.Error = "Couldn't save the game: " + ex.Message;
                    }
                }
                if (GUILayout.Button(canSave ? "Quit Without Saving" : "Quit & Install"))
                {
                    _confirmQuit = false;
                    Application.Quit();
                }
                if (GUILayout.Button("Cancel", GUILayout.Width(120)))
                    _confirmQuit = false;
                GUILayout.EndHorizontal();
                return;
            }

            if (GUILayout.Button("Quit Railroader now and install"))
            {
                if (IsInLoadedGame())
                    _confirmQuit = true;
                else
                    Application.Quit();
            }
        }

        private static bool IsInLoadedGame()
        {
            try
            {
                StateManager sm = StateManager.Shared;
                return sm != null
                    && sm.IsSessionReady
                    && !StateManager.IsUnloading
                    && sm.Storage != null
                    && !SceneDescriptor.MainMenu.IsLoaded;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool CanSaveCurrentGame()
        {
            try
            {
                if (!IsInLoadedGame())
                    return false;
                StateManager sm = StateManager.Shared;
                return sm.GameSceneMode == GlobalGameManager.GameSceneMode.Standard
                    && !DefinitionEditorModeController.IsEditing
                    && Multiplayer.Mode != ConnectionMode.MultiplayerClient
                    && sm.SaveManager != null
                    && sm.SaveManager.CanSave;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string CurrentRailroadName()
        {
            try
            {
                return IsInLoadedGame() ? (StateManager.Shared?.Storage?.RailroadName ?? "") : "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        // Pre-tick every update that can be installed, once per check.
        private void SeedSelection()
        {
            if (_selectionSeeded || Link.Mode != LinkMode.Switchyard || Link.Busy)
                return;
            _selected.Clear();
            foreach (UpdateItem u in Link.Updates)
                if (!u.BreaksPins)
                    _selected.Add(u.Id);
            _selectionSeeded = true;
        }

        private void EnsureStyles()
        {
            if (_wrap != null)
                return;
            Color text = new Color(0.93f, 0.92f, 0.89f);
            Texture2D bg = Solid(new Color(0.10f, 0.10f, 0.11f, 0.98f));
            Texture2D btn = Solid(new Color(0.24f, 0.24f, 0.26f, 1f));
            Texture2D btnHover = Solid(new Color(0.94f, 0.49f, 0.10f, 1f)); // RailroaderMods orange
            Texture2D btnDown = Solid(new Color(0.70f, 0.36f, 0.07f, 1f));

            _window = new GUIStyle(GUI.skin.window) { padding = new RectOffset(18, 18, 38, 16), fontSize = 22 };
            _window.normal.background = _window.onNormal.background = bg;
            _window.normal.textColor = _window.onNormal.textColor = new Color(0.94f, 0.49f, 0.10f);
            _window.fontStyle = FontStyle.Bold;

            _button = new GUIStyle(GUI.skin.button) { fontSize = 19, padding = new RectOffset(12, 12, 7, 7) };
            _button.normal.background = btn;
            _button.hover.background = btnHover;
            _button.active.background = btnDown;
            _button.normal.textColor = _button.hover.textColor = _button.active.textColor = text;

            _box = new GUIStyle(GUI.skin.box);
            _box.normal.background = bg;

            _label = new GUIStyle(GUI.skin.label) { fontSize = 19 };
            _label.normal.textColor = text;

            _toggle = new GUIStyle(GUI.skin.toggle) { fontSize = 19 };
            _toggle.normal.textColor = _toggle.onNormal.textColor = _toggle.hover.textColor = _toggle.onHover.textColor = text;

            _wrap = new GUIStyle(_label) { wordWrap = true, richText = true };
            _small = new GUIStyle(_wrap) { fontSize = 16 };
            _small.normal.textColor = new Color(0.72f, 0.72f, 0.72f);
        }

        private Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            _textures.Add(t);
            return t;
        }

        private static string S(int n) => n == 1 ? "" : "s";

        // Rich text is on, so keep mod-supplied text from injecting tags.
        private static string Esc(string s) => (s ?? "").Replace("<", "‹").Replace(">", "›");

        private static string FirstLines(string s, int max)
        {
            s = (s ?? "").Replace("\r", "").Replace("#", "").Trim();
            s = string.Join(" ", s.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }
    }
}
