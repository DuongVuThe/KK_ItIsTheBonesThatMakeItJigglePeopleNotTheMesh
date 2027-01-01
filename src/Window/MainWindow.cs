// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace ItIsTheBonesThatMakeItJigglePeopleNotTheMesh
{
    /// <summary>
    /// The one window, with a tab each for Jiggle, Squish and Rhythm. This is the frame: title, place and size, the small
    /// button it folds to, tabs, and the line at the bottom. What a tab shows is its own business (see Tab).
    /// </summary>
    internal class MainWindow : MonoBehaviour
    {
        private const int WindowId = 0x4A535257;
        internal const float MinWide = 560f, MinHigh = 540f;
        private const float Grip = 22f, ChipSize = 38f;

        internal static MainWindow Instance;
        internal static ConfigEntry<string> Place;

        public static bool Visible;
        /// <summary>Something is being typed into the window: Studio's keys have to wait.</summary>
        public static bool Typing { get; private set; }

        private Rect _rect = new Rect(160f, 60f, 620f, 700f), _chip;
        private bool _placed, _small, _chipMoved, _chipPulled, _sizing, _leave, _shut;
        private Vector2 _chipFrom, _chipMouse, _sizeMouse;
        private Rect _sizeFrom;
        private string _saved;
        private int _tab, _next = -1;
        private Tab[] _tabs;
        private string[] _titles;

        internal static void Create(params Tab[] tabs)
        {
            if (Instance != null) return;
            var go = new GameObject("BonesWindow");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<MainWindow>();
            Instance._tabs = tabs;
            Instance._titles = tabs.Select(t => t.Title).ToArray();
            foreach (var t in tabs) t.Window = Instance;
        }

        /// <summary>Whether this tab is on the screen now.</summary>
        internal static bool Shows(Tab tab) => Visible && Instance != null && !Instance._small && Instance._tabs[Instance._tab] == tab;

        internal float Wide => _rect.width;
        private Rect Shown => _small ? _chip : _rect;

        private void Update()
        {
            for (int i = 0; i < _tabs.Length; i++)
                if (_tabs[i].Hotkey.Value.IsDown()) Key(i);

            var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            bool over = Visible && Shown.Contains(mouse);
            if (!over && Input.GetMouseButtonDown(0)) _leave = true;
            if (!Visible || _small) Typing = false;
            CameraGuard.SetSuspended(over || _sizing);
            if (Visible) WindowBlocker.Cover(Shown); else WindowBlocker.Hide();
        }

        /// <summary>A tab's hotkey: opens the window there, goes there, or closes it when it is there already.</summary>
        internal void Key(int tab)
        {
            if (!Visible) { Visible = true; if (_small) Unfold(); _next = tab; }
            else if (_small) { Unfold(); _next = tab; }
            else if ((_next >= 0 ? _next : _tab) == tab) Close();
            else _next = tab;
        }

        private void Close() { Visible = false; Typing = false; _sizing = false; _shut = true; }

        private void OnDisable() { CameraGuard.SetSuspended(false); WindowBlocker.Hide(); Typing = false; }

        private void OnGUI()
        {
            if (!Visible) return;
            Look.Make();
            // the cursor left in a number box would go on swallowing Studio's keys
            if (_shut) { _shut = false; _leave = true; }
            if (!_placed) FromSettings();
            if (_leave) { _leave = false; _tabs[_tab].ForgetTyping(); }
            if (_small) { FitChip(); GUI.Window(WindowId + 1, _chip, Bright(DrawChip, ref _chipDraw), GUIContent.none, GUIStyle.none); return; }
            _rect = GUI.Window(WindowId, _rect, Bright(Draw, ref _draw), BonesPlugin.Title);
            Fit();
        }

        private GUI.WindowFunction _draw, _chipDraw;

        /// <summary>
        /// KK draws plugin windows without the step from linear light to screen colours, so grey comes out nearly black
        /// and buttons can't be told from the background. Switched on for our own window only.
        /// </summary>
        private static GUI.WindowFunction Bright(GUI.WindowFunction draw, ref GUI.WindowFunction kept)
        {
            if (kept != null) return kept;
#if KKS
            return kept = draw;
#else
            return kept = id =>
            {
                bool was = GL.sRGBWrite;
                GL.sRGBWrite = true;
                try { draw(id); }
                finally { GL.sRGBWrite = was; }
            };
#endif
        }

        private void Draw(int id)
        {
            GUI.DrawTexture(new Rect(2f, 18f, _rect.width - 4f, _rect.height - 20f), Look.Back);
            if (Event.current.type == EventType.Layout && _next >= 0) { int to = _next; _next = -1; if (to != _tab) { _tabs[_tab].Left(); _tab = to; } }
            if (Event.current.type == EventType.Repaint) Typing = GUIUtility.keyboardControl != 0 && Tab.IsBox(GUI.GetNameOfFocusedControl());
            var tab = _tabs[_tab];
            Corner();
            if (GUI.Button(new Rect(_rect.width - 46f, 1f, 22f, 16f), "-")) Fold();
            if (GUI.Button(new Rect(_rect.width - 22f, 1f, 20f, 16f), "x")) Close();

            tab.Begin();
            int to2 = GUILayout.Toolbar(_tab, _titles, GUILayout.Height(26f));
            if (to2 != _tab) _next = to2;
            tab.Draw();
            GUILayout.BeginHorizontal();
            tab.Foot();
            GUILayout.Space(Grip);
            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0f, 0f, _rect.width - 48f, 18f));
        }

        // --- size and place ---

        private void FromSettings()
        {
            _placed = true;
            var x = (Place.Value ?? "").Split(',');
            var v = new float[4];
            bool ok = x.Length == 4;
            for (int i = 0; i < 4 && ok; i++) ok = float.TryParse(x[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) && !float.IsNaN(v[i]) && !float.IsInfinity(v[i]);
            if (ok) _rect = new Rect(v[0], v[1], v[2], v[3]);
            else _rect.height = Mathf.Min(_rect.height, Screen.height - 80f);
            Clamp();
            _saved = Placed();
        }

        private string Placed() => string.Join(",", new[] { _rect.x, _rect.y, _rect.width, _rect.height }.Select(f => Mathf.Round(f).ToString(CultureInfo.InvariantCulture)).ToArray());

        private void Clamp()
        {
            _rect.width = Mathf.Clamp(_rect.width, MinWide, Mathf.Max(MinWide, Screen.width));
            _rect.height = Mathf.Clamp(_rect.height, MinHigh, Mathf.Max(MinHigh, Screen.height));
            // the title stays within reach
            _rect.x = Mathf.Clamp(_rect.x, 80f - _rect.width, Screen.width - 80f);
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - 30f));
        }

        private Rect _last;
        private void Fit()
        {
            Clamp();
            if (_rect == _last || Input.GetMouseButton(0) || Event.current.type != EventType.Repaint) return;
            _last = _rect;
            string now = Placed();
            if (now != _saved) { _saved = now; Place.Value = now; }
        }

        private void Corner()
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            var grip = new Rect(_rect.width - Grip, _rect.height - Grip, Grip, Grip);
            if (e.type == EventType.Repaint)
            {
                GUI.color = _sizing || grip.Contains(e.mousePosition) ? Color.white : new Color(0.7f, 0.7f, 0.7f);
                for (int i = 0; i < 3; i++) for (int k = 0; k <= i; k++) GUI.DrawTexture(new Rect(_rect.width - 7f - 5f * k, _rect.height - 17f + 5f * i, 3f, 3f), Look.Line);
                GUI.color = Color.white;
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && grip.Contains(e.mousePosition))
            {
                GUIUtility.hotControl = id; _sizing = true; _sizeFrom = _rect; _sizeMouse = GUIUtility.GUIToScreenPoint(e.mousePosition); e.Use();
            }
            else if (_sizing && e.type == EventType.MouseDrag && GUIUtility.hotControl == id) { Resize(GUIUtility.GUIToScreenPoint(e.mousePosition) - _sizeMouse); e.Use(); }
            else if (_sizing && (e.rawType == EventType.MouseUp || !Input.GetMouseButton(0) && e.type == EventType.Layout)) { _sizing = false; if (GUIUtility.hotControl == id) GUIUtility.hotControl = 0; }
        }

        private void Resize(Vector2 by) { _rect.width = Mathf.Max(MinWide, _sizeFrom.width + by.x); _rect.height = Mathf.Max(MinHigh, _sizeFrom.height + by.y); }

        /// <summary>The window goes, a small button stays where its minimize button was.</summary>
        internal void Fold()
        {
            _leave = true; GUIUtility.hotControl = 0; _small = true; _chipMoved = false;
            _chip = new Rect(_rect.xMax - 50f, _rect.y, ChipSize, ChipSize); FitChip();
        }

        /// <summary>The window again: where it was, or, if the button was moved, so that its minimize button is there.</summary>
        internal void Unfold()
        {
            _small = false;
            if (!_chipMoved) return;
            _rect.x = Mathf.Clamp(_chip.x + 50f - _rect.width, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_chip.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
        }

        private void FitChip() { _chip.x = Mathf.Clamp(_chip.x, 0f, Screen.width - ChipSize); _chip.y = Mathf.Clamp(_chip.y, 0f, Screen.height - ChipSize); }

        /// <summary>Clicked it opens the window; pulled by more than a few pixels it moves.</summary>
        private void DrawChip(int id)
        {
            var e = Event.current;
            var all = new Rect(0f, 0f, ChipSize, ChipSize);
            int me = GUIUtility.GetControlID(FocusType.Passive);
            var at = GUIUtility.GUIToScreenPoint(e.mousePosition);
            switch (e.type)
            {
                case EventType.Repaint:
                    GUI.color = all.Contains(e.mousePosition) || GUIUtility.hotControl == me ? Look.Green : new Color(0.55f, 0.55f, 0.55f);
                    GUI.DrawTexture(all, Look.Line);
                    GUI.color = Color.white;
                    GUI.DrawTexture(new Rect(2f, 2f, ChipSize - 4f, ChipSize - 4f), Look.Back);
                    Look.Small.Draw(all, "Jiggle", false, false, false, false);
                    break;
                case EventType.MouseDown:
                    if (e.button == 0) { GUIUtility.hotControl = me; _chipPulled = false; _chipFrom = _chip.position; _chipMouse = at; }
                    e.Use(); break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != me) break;
                    if ((at - _chipMouse).sqrMagnitude > 16f) _chipPulled = true;
                    if (_chipPulled) { _chip.position = _chipFrom + at - _chipMouse; _chipMoved = true; FitChip(); }
                    e.Use(); break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != me) break;
                    GUIUtility.hotControl = 0;
                    if (!_chipPulled) Unfold();
                    e.Use(); break;
                case EventType.ScrollWheel: e.Use(); break;
            }
        }
    }

    /// <summary>The window's styles and colours.</summary>
    internal static class Look
    {
        public static GUIStyle Head, Dim, Good, Warn, Small, Name, Number;
        public static Texture2D Back, Line;
        public static readonly Color Green = new Color(0.35f, 0.85f, 0.45f), Amber = new Color(0.95f, 0.65f, 0.25f), Dark = new Color(0.08f, 0.08f, 0.08f);

        public static void Make()
        {
            if (Head != null && Back != null) return;
            Head = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = false };
            Dim = Coloured(0.72f, 0.72f, 0.72f);
            Good = Coloured(0.5f, 0.9f, 0.5f);
            Warn = Coloured(1f, 0.75f, 0.3f);
            Small = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11, wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset(0, 0, 0, 0) };
            Name = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset(0, 0, 0, 0) };
            Number = new GUIStyle(Name) { alignment = TextAnchor.MiddleRight, fontSize = 11 };
            Back = Plain(new Color(0.16f, 0.16f, 0.16f, 0.96f));
            Line = Plain(Color.white);
        }

        private static GUIStyle Coloured(float r, float g, float b)
        {
            var s = new GUIStyle(GUI.skin.label);
            s.normal.textColor = new Color(r, g, b);
            return s;
        }

        private static Texture2D Plain(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }
    }
}
