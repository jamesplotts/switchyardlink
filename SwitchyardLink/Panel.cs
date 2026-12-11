using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SwitchyardLink
{
    // A small notice in the lower-right corner when updates are available, and a
    // window listing them. Drawn with IMGUI at a 1080p layout scaled to the screen.
    internal sealed class Panel : MonoBehaviour
    {
        internal Link Link;

        private const float RefHeight = 1080f;
        private const string SwitchyardDownload = "https://github.com/jamesplotts/switchyard/releases/latest";
        private const string SiteModPage = "https://railroadermods.com/mod/";
        private const string SiteHome = "https://railroadermods.com/";

        private const float NoticeSeconds = 10f;
        private bool _open, _dismissed, _newsDismissed;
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
                e.Use();
            }

            if (!_open && !_newsDismissed && Link.NewMods.Count > 0)
                DrawNewsBadge(w, h);

            if (!_open && !_dismissed && Link.Updates.Count > 0)
                DrawBadge(w, h);
            else if (!_open)
                DrawStartupNotice(w, h);

            if (_open)
            {
                if (_windowRect.x == 0 && _windowRect.y == 0)
                    _windowRect.position = new Vector2((w - _windowRect.width) / 2f, (h - _windowRect.height) / 2f);
                _windowRect = GUI.Window(0x5717C4, _windowRect, DrawWindow, "Switchyard Link", _window);
            }
            GUI.matrix = was;
        }

        private void DrawBadge(float w, float h)
        {
            int n = Link.Updates.Count;
            string text = Link.QueuedCount > 0
                ? $"{Link.QueuedCount} mod update{S(Link.QueuedCount)} install when you quit"
                : $"{n} mod update{S(n)} available";
            var rect = new Rect(w - 460f, h - BottomMargin, 440f, 50f);
            if (GUI.Button(rect, text))
            {
                _open = true;
                SeedSelection();
            }
            if (GUI.Button(new Rect(rect.x - 44f, rect.y + 9f, 34f, 32f), "x"))
                _dismissed = true;
        }

        // New mods on railroadermods.com since the last check: a second button above the update one.
        private void DrawNewsBadge(float w, float h)
        {
            int n = Link.NewMods.Count;
            var rect = new Rect(w - 460f, h - BottomMargin - 60f, 440f, 50f);
            if (GUI.Button(rect, $"{n} new mod{S(n)} on railroadermods.com"))
            {
                _open = true;
                SeedSelection();
            }
            if (GUI.Button(new Rect(rect.x - 44f, rect.y + 9f, 34f, 32f), "x"))
                _newsDismissed = true;
        }

        private void DrawNewMods()
        {
            int n = Link.NewMods.Count;
            GUILayout.Label($"<b>New on railroadermods.com</b>  <color=#999999>{n} mod{S(n)} posted since the last check · {Link.SiteModCount} on the site now</color>", _wrap);
            foreach (NewMod m in Link.NewMods.Take(4))
            {
                GUILayout.BeginHorizontal();
                string tag = string.IsNullOrEmpty(m.Tagline) ? "" : $"  <color=#999999>{Esc(FirstLines(m.Tagline, 90))}</color>";
                GUILayout.Label($"<b>{Esc(m.Title)}</b>{tag}", _wrap);
                if (!string.IsNullOrEmpty(m.Slug) && GUILayout.Button("Open page", GUILayout.Width(140)))
                    Application.OpenURL(SiteModPage + m.Slug);
                GUILayout.EndHorizontal();
            }
            if (n > 4 && GUILayout.Button($"See all {n} on railroadermods.com"))
                Application.OpenURL(SiteHome);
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
                case LinkMode.SiteOnly:
                    text = "Switchyard Link: Switchyard isn't running · your mods match railroadermods.com";
                    break;
                default:
                    text = "Switchyard Link: couldn't reach Switchyard or railroadermods.com";
                    break;
            }
            var rect = new Rect(w - 900f, h - BottomMargin, 880f, 50f);
            GUI.Box(rect, "");
            GUI.Label(new Rect(rect.x + 14f, rect.y + 12f, rect.width - 28f, 30f), text + "   (Ctrl+Shift+U)", _wrap);
        }

        private void DrawWindow(int id)
        {
            GUILayout.Space(4);
            if (Link.NewMods.Count > 0)
            {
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
                case LinkMode.SiteOnly:
                    DrawSiteOnly();
                    break;
                default:
                    GUILayout.Label("Couldn't reach Switchyard on this computer or railroadermods.com.", _wrap);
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
                _open = false;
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
            GUI.enabled = !Link.Busy && Link.QueuedCount > 0;
            if (GUILayout.Button("Cancel queued updates"))
                Link.Queue(null, false);
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            if (Link.QueuedCount > 0)
            {
                GUILayout.Label($"{Link.QueuedCount} update{S(Link.QueuedCount)} will install when you quit Railroader.", _wrap);
                if (GUILayout.Button("Quit Railroader now and update"))
                    Application.Quit();
            }
        }

        private void DrawSiteOnly()
        {
            if (Link.Updates.Count == 0)
            {
                GUILayout.Label("Switchyard isn't running. Your mods from railroadermods.com are up to date.", _wrap);
            }
            else
            {
                GUILayout.Label("Switchyard isn't running, so these can't be updated from here. " +
                                "Start Switchyard (it will be noticed automatically) or download them from railroadermods.com.", _wrap);
                _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(300));
                foreach (UpdateItem u in Link.Updates)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"<b>{Esc(u.Name)}</b>  {Esc(u.Installed)} → {Esc(u.Latest)}", _wrap);
                    if (!string.IsNullOrEmpty(u.Slug) && GUILayout.Button("Open page", GUILayout.Width(140)))
                        Application.OpenURL(SiteModPage + u.Slug);
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();
            }
            if (GUILayout.Button("Get Switchyard (free mod manager)"))
                Application.OpenURL(SwitchyardDownload);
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
