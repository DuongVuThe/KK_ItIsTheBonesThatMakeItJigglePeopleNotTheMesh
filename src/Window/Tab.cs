// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using LiveUI;
using UnityEngine;

namespace ItIsTheBonesThatMakeItJigglePeopleNotTheMesh
{
    /// <summary>What the bake page works with; both bakes have the same settings.</summary>
    internal interface IBake
    {
        bool Running { get; }
        string Status { get; }
        float Progress { get; }
        float Accuracy { get; set; }
        bool SettlePass { get; set; }
        bool IncludeOther { get; set; }
        bool ToKkpe { get; set; }
        void Cancel();
    }

    /// <summary>
    /// What the three tabs have in common: pages, sliders with a number box, the list of body parts, presets, the bake
    /// page, and the line at the bottom that explains whatever the mouse is on.
    ///
    /// Nothing the scene does while it plays may move a control: live texts go through LiveRow, and what comes and goes
    /// does so only on a click.
    /// </summary>
    internal abstract class Tab
    {
        private const string Box = "jsq_";
        protected const float Line = 24f;

        internal MainWindow Window;
        public abstract string Title { get; }
        public abstract ConfigEntry<KeyboardShortcut> Hotkey { get; }

        /// <summary>Everything between the tabs and the bottom line.</summary>
        public abstract void Draw();

        /// <summary>The character picked last, in Jiggle or Squish: the other tab then shows the same one.</summary>
        protected static ChaControl Picked;

        // --- widths: two settings side by side, whatever the window's size ---

        /// <summary>Inside a list, beside its scroll bar.</summary>
        protected float Room => Window.Wide - 46f;
        protected float Half => Mathf.Floor((Room - 8f - _inset) / 2f);
        /// <summary>What a box around the rows takes away.</summary>
        protected float _inset;

        // --- the frame ---

        internal void Begin()
        {
            if (Event.current.type == EventType.Layout && _pending != null)
            {
                var work = _pending;
                _pending = null;
                try { work(); }
                catch (Exception e) { BonesPlugin.Log.LogError(GetType().Name + " action failed: " + e); }
            }
            if (Event.current.type == EventType.Repaint) _hint = "";
        }

        /// <summary>
        /// The explanation of what the mouse is on, or what the last click did. The button just pressed is still under
        /// the mouse, so the message goes before its explanation until the mouse moves on.
        /// </summary>
        internal void Foot()
        {
            if (Event.current.type == EventType.Repaint && _said.Length > 0)
            {
                if (_saidOver == null) _saidOver = _hint;
                else if (_hint != _saidOver) _saidOver = "";
            }
            bool said = _said.Length > 0 && (_hint.Length == 0 || _hint == _saidOver);
            LiveRow.Text(said ? _said : _hint, said && _bad ? Look.Warn : said ? Look.Good : Look.Dim, 2);
        }

        /// <summary>Another tab was chosen.</summary>
        internal virtual void Left() { Say(""); ForgetTyping(); _sure = null; }

        private string _hint = "", _said = "", _saidOver;
        private bool _bad;

        protected void Say(string text, bool bad = false) { _said = text ?? ""; _bad = bad; _saidOver = null; }

        /// <summary>Explains the control just drawn while the mouse is on it.</summary>
        protected void Hint(string text)
        {
            if (text != null && Event.current.type == EventType.Repaint) Hint(GUILayoutUtility.GetLastRect(), text);
        }

        protected void Hint(Rect of, string text)
        {
            if (Event.current.type == EventType.Repaint && Inside && of.Contains(Event.current.mousePosition)) _hint = text;
        }

        /// <summary>
        /// Work that changes which controls exist, held until the next layout pass. IMGUI walks the same code twice a
        /// frame and both passes must agree on the number of controls, or the window comes out empty.
        /// </summary>
        protected Action _pending;

        // --- pages, and the list that scrolls ---

        private readonly Vector2[] _scrolls = new Vector2[8];
        private Rect _listAt;
        private int _list = -1;

        /// <summary>The mouse is where the list shows, not on a control that is scrolled out of it.</summary>
        private bool Inside => _list < 0 || new Rect(_scrolls[_list].x, _scrolls[_list].y, _listAt.width, _listAt.height).Contains(Event.current.mousePosition);

        protected void Pages(int page, string[] names, Action<int> go)
        {
            GUILayout.Space(2f);
            int to = GUILayout.Toolbar(page, names);
            GUILayout.Space(2f);
            if (to != page) _pending = () => { go(to); Say(""); _sure = null; ForgetTyping(); };
        }

        /// <summary>The part of a page that scrolls and takes all the height there is.</summary>
        protected void BeginList(int page)
        {
            _list = page;
            _scrolls[page] = GUILayout.BeginScrollView(_scrolls[page], GUILayout.ExpandHeight(true));
        }

        protected void EndList()
        {
            GUILayout.EndScrollView();
            _list = -1;
            if (Event.current.type == EventType.Repaint) _listAt = GUILayoutUtility.GetLastRect();
        }

        protected static void Head(string text) { GUILayout.Space(4f); GUILayout.Label(text, Look.Head); }

        // --- the characters or pairs at the top ---

        private Vector2 _peopleScroll;

        /// <summary>Up to four lines; more scroll. A null switch leaves it out.</summary>
        protected void People<T>(IList<T> all, T chosen, Func<T, string> name, Func<T, bool> on, Action<T, bool> turn, Action<T> pick) where T : class
        {
            const int most = 4;
            bool scrolled = all.Count > most;
            float high = Mathf.Max(1, all.Count) * Line;
            if (scrolled) _peopleScroll = GUILayout.BeginScrollView(_peopleScroll, GUILayout.Height(most * Line + 4f));
            var r = GUILayoutUtility.GetRect(60f, 10000f, high, high, GUILayout.ExpandWidth(true));
            for (int i = 0; i < all.Count; i++)
            {
                var one = all[i];
                float y = r.y + i * Line, x = r.x;
                if (turn != null)
                {
                    bool was = on(one), now = GUI.Toggle(new Rect(x, y + 2f, 18f, Line - 4f), was, "");
                    Hint(new Rect(x, y, 18f, Line), "On or off for this character.");
                    if (now != was) turn(one, now);
                    x += 22f;
                }
                if (GUI.Toggle(new Rect(x, y + 1f, r.xMax - x, Line - 3f), one == chosen, name(one), GUI.skin.button) && one != chosen)
                    _pending = () => { pick(one); Say(""); ForgetTyping(); };
            }
            if (scrolled) GUILayout.EndScrollView();
        }

        // --- controls ---

        private readonly Dictionary<string, string> _edits = new Dictionary<string, string>();

        /// <summary>
        /// A slider and its number. The slider is the recommended range; the box takes any number, and the slider then
        /// rests at its end without pulling the value back.
        /// </summary>
        protected float Row(string id, string label, float value, float min, float max, string hint = null, string format = "0.00", bool whole = false)
        {
            GUILayout.BeginHorizontal(GUILayout.Width(whole ? Room : Half));
            GUILayout.Label(label, Look.Name, GUILayout.Width(76f), GUILayout.Height(21f));
            // level with the text: the skin draws a slider at the top of its place
            var bar = GUILayoutUtility.GetRect(30f, 10000f, 21f, 21f, GUILayout.ExpandWidth(true));
            bar = new Rect(bar.x + 4f, bar.y + 9f, bar.width - 8f, 12f);
            float shown = Mathf.Clamp(value, min, max), moved = GUI.HorizontalSlider(bar, shown, min, max);
            if (moved != shown) { value = moved; _edits.Remove(id); if (GUI.GetNameOfFocusedControl() == Box + id) GUIUtility.keyboardControl = 0; }
            value = Number(id, value, format);
            GUILayout.EndHorizontal();
            Hint(hint);
            return value;
        }

        /// <summary>
        /// While it has the cursor the box keeps what is typed, so a number can be entered digit by digit without the
        /// display changing underneath.
        /// </summary>
        private float Number(string id, float value, string format)
        {
            string name = Box + id;
            GUI.SetNextControlName(name);
            bool focused = GUI.GetNameOfFocusedControl() == name;
            string plain = value.ToString(format, CultureInfo.InvariantCulture), shown = focused && _edits.TryGetValue(id, out string buffer) ? buffer : plain;
            string typed = GUILayout.TextField(shown, GUILayout.Width(52f));
            if (!focused) { _edits.Remove(id); return value; }
            _edits[id] = typed;
            // Untouched, the rounded number on show must not replace the exact one behind it.
            if (typed == plain) return value;
            return float.TryParse(typed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && !float.IsNaN(parsed) && !float.IsInfinity(parsed) ? parsed : value;
        }

        /// <summary>A box for a name.</summary>
        protected string Words(string id, string text, int longest)
        {
            GUI.SetNextControlName(Box + id);
            return GUILayout.TextField(text ?? "", longest, GUILayout.MinWidth(120f), GUILayout.MaxWidth(320f));
        }

        internal static bool IsBox(string focused) => !string.IsNullOrEmpty(focused) && focused.StartsWith(Box, StringComparison.Ordinal);

        /// <summary>The numbers changed from elsewhere (a preset, a selected key): a box being typed in shows the new one.</summary>
        internal void ForgetTyping() { _edits.Clear(); GUIUtility.keyboardControl = 0; GUI.FocusControl(null); }

        /// <summary>One of several to choose from; true when it was just picked.</summary>
        protected bool Pick(bool active, string label, string hint = null, params GUILayoutOption[] options)
        {
            bool now = GUILayout.Toggle(active, label, GUI.skin.button, options);
            Hint(hint);
            return now && !active;
        }

        // --- presets, the same in every tab ---

        private string _sure;
        private string _presetName = "";

        /// <param name="load">Put it on.</param>
        /// <param name="problem">Why a name can't be used, or null.</param>
        /// <param name="what">What a preset holds, for the line at the bottom.</param>
        protected void Presets(IEnumerable<string> builtIn, IList<string> own, Action<string> load, Action<string> delete, Func<string, string> problem, Func<string, bool> save, string what)
        {
            GUILayout.BeginHorizontal();
            foreach (var name in builtIn)
            {
                string one = name;
                if (GUILayout.Button(one)) _pending = () => Loaded(one, load);
                Hint("Built in. It replaces these settings.");
            }
            GUILayout.EndHorizontal();

            const int across = 3;
            float wide = Mathf.Floor((Room - 4f) / across);
            int rows = (own.Count + across - 1) / across;
            if (rows > 0)
            {
                var all = GUILayoutUtility.GetRect(Room, rows * Line, GUILayout.ExpandWidth(false));
                for (int i = 0; i < own.Count; i++)
                {
                    string one = own[i];
                    var r = new Rect(all.x + 4f + i % across * wide, all.y + i / across * Line, wide - 4f, Line - 3f);
                    bool sure = _sure == one;
                    float x = sure ? 62f : 24f;
                    var use = new Rect(r.x, r.y, r.width - x - 2f, r.height);
                    if (GUI.Button(use, one)) _pending = () => Loaded(one, load);
                    Hint(use, "Your own. It replaces these settings.");
                    var away = new Rect(r.xMax - x, r.y, x, r.height);
                    if (GUI.Button(away, sure ? "Delete?" : "x"))
                    {
                        if (sure) _pending = () => { _sure = null; delete(one); Say("Deleted '" + one + "'."); };
                        else _sure = one;
                    }
                    Hint(away, sure ? "Once more deletes '" + one + "'." : "Deletes '" + one + "' from your presets.");
                }
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Save as", Look.Name, GUILayout.Width(56f), GUILayout.Height(21f));
            _presetName = Words("preset", _presetName, 60);
            string bad = problem(_presetName), trimmed = (_presetName ?? "").Trim();
            bool there = false;
            foreach (var o in own) if (string.Equals(o, trimmed, StringComparison.OrdinalIgnoreCase)) there = true;
            GUI.enabled = bad == null;
            if (GUILayout.Button(there ? "Overwrite" : "Save", GUILayout.Width(86f)))
                _pending = () =>
                {
                    bool ok = save(trimmed);
                    ForgetTyping();
                    Say(ok ? "Saved '" + trimmed + "'." : "Could not write the presets file, see the log.", !ok);
                };
            GUI.enabled = true;
            Hint(bad == null || trimmed.Length == 0 ? what : bad);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void Loaded(string name, Action<string> load)
        {
            _sure = null;
            Say("Loaded '" + name + "'.");
            load(name);
            ForgetTyping();
        }

        /// <summary>After a loaded preset, its name stands ready to be overwritten.</summary>
        protected void PresetNamed(string name) => _presetName = name;

        // --- body parts ---

        /// <summary>One body part in the list.</summary>
        protected class PartLine
        {
            public string Name;
            public Transform Bone;
            public PartLine Twin;
            public Func<bool> On;
            public Action<bool> Turn;
            /// <summary>The value its bar stands for.</summary>
            public Func<float> Main;
            public Action<float> Set;
            /// <summary>The text at its end, and whether that is something happening now.</summary>
            public Func<string> Live;
            public Func<bool> Lively;
            /// <summary>All of this part's settings to its twin.</summary>
            public Action Mirror;
            internal int Column, Row;
        }

        protected PartLine _part;
        private readonly List<PartLine> _lines = new List<PartLine>();
        private int _partRows;
        private object _linesOf;
        private int _linesAs;

        /// <summary>The lines are made once for a character and mode, not every frame.</summary>
        protected void Lines(object of, int mode, Func<IEnumerable<PartLine>> make)
        {
            if (Event.current.type != EventType.Layout || ReferenceEquals(_linesOf, of) && _linesAs == mode) return;
            string was = _part?.Name;
            _linesOf = of; _linesAs = mode;
            _lines.Clear();
            _lines.AddRange(make());
            _partRows = 0;
            foreach (var l in _lines)
            {
                if (l.Twin == null) foreach (var o in _lines) if (o != l && o.Bone.name == Other(l.Bone.name)) { l.Twin = o; o.Twin = l; break; }
                // the left one comes first in the tables; its twin goes beside it
                if (l.Twin != null && l.Twin.Column == 0 && l.Twin.Row > 0) { l.Column = 1; l.Row = l.Twin.Row; }
                else l.Row = ++_partRows;
            }
            _part = _lines.Find(l => l.Name == was) ?? (_lines.Count > 0 ? _lines[0] : null);
        }

        private static string Other(string bone) => bone.Contains("_L") ? bone.Replace("_L", "_R") : bone.Contains("_R") ? bone.Replace("_R", "_L") : null;

        /// <summary>All on, all off, mirror.</summary>
        protected void PartButtons(ConfigEntry<bool> mirror)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("All on", GUILayout.Width(70f))) foreach (var l in _lines) l.Turn(true);
            if (GUILayout.Button("All off", GUILayout.Width(70f))) foreach (var l in _lines) l.Turn(false);
            bool now = GUILayout.Toggle(mirror.Value, " Mirror left/right", GUILayout.Width(140f));
            if (now != mirror.Value) mirror.Value = now;
            Hint("What you change on one side, the other side gets too.");
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        /// <summary>The name over the chosen part's settings.</summary>
        protected void PartHead() => LiveRow.Text(_part != null ? _part.Name : "", Look.Head);

        /// <summary>Left and right side by side: a switch, the name, a bar to drag, what it does now.</summary>
        protected void PartList(int page, float full, string barHint, ConfigEntry<bool> mirror)
        {
            GUILayout.Space(6f);
            BeginList(page);
            const float line = 21f;
            float high = Mathf.Max(1, _partRows) * line, half = Mathf.Floor(Room / 2f);
            var all = GUILayoutUtility.GetRect(Room, high, GUILayout.ExpandWidth(false));
            var e = Event.current;
            bool inside = Inside;
            float top = _scrolls[page].y, foot = top + _listAt.height;
            foreach (var l in _lines)
            {
                var r = new Rect(all.x + l.Column * half, all.y + (l.Row - 1) * line, half - 10f, line);
                var name = new Rect(r.x + 20f, r.y, 90f, line);
                var live = new Rect(r.xMax - 50f, r.y, 50f, line);
                var bar = new Rect(name.xMax + 4f, r.y + 4f, Mathf.Max(10f, live.x - name.xMax - 8f), line - 8f);

                bool on = l.On(), now = GUI.Toggle(new Rect(r.x, r.y + 1f, 18f, line - 2f), on, "");
                if (now != on) { l.Turn(now); if (mirror.Value && l.Twin != null) l.Mirror(); }
                if (GUI.Button(name, GUIContent.none, GUIStyle.none) && l != _part) { var one = l; _pending = () => { _part = one; ForgetTyping(); }; }
                Hint(name, "Click to see all settings of this part.");
                Drag(l, bar, full, inside, mirror);
                Hint(bar, barHint);

                if (e.type != EventType.Repaint || r.yMax < top || r.y > foot) continue;
                float v = l.Main();
                if (l == _part) { GUI.color = new Color(1f, 1f, 1f, 0.09f); GUI.DrawTexture(new Rect(r.x + 18f, r.y, r.width - 18f, line - 1f), Look.Line); }
                GUI.color = on ? Color.white : new Color(1f, 1f, 1f, 0.45f);
                Look.Name.Draw(name, l.Name, false, false, l == _part, false);
                GUI.color = Look.Dark;
                GUI.DrawTexture(bar, Look.Line);
                // below zero it goes the other way: another colour, the same length
                GUI.color = !on ? new Color(0.4f, 0.4f, 0.4f) : v < 0f ? Look.Amber : Look.Green;
                GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(Mathf.Abs(v) / full), bar.height), Look.Line);
                GUI.color = on && l.Lively() ? new Color(0.5f, 0.9f, 0.5f) : new Color(0.72f, 0.72f, 0.72f);
                Look.Number.Draw(live, on ? l.Live() : "", false, false, false, false);
                GUI.color = Color.white;
            }
            EndList();
        }

        private void Drag(PartLine l, Rect bar, float full, bool inside, ConfigEntry<bool> mirror)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button != 0 || !inside || !bar.Contains(e.mousePosition)) return;
                    GUIUtility.hotControl = id;
                    if (l != _part) _pending = () => _part = l;
                    break;
                case EventType.MouseDrag: if (GUIUtility.hotControl != id) return; break;
                case EventType.MouseUp: if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); } return;
                default: return;
            }
            ForgetTyping();
            l.Set(Mathf.Clamp01((e.mousePosition.x - bar.x) / bar.width) * full * (l.Main() < 0f ? -1f : 1f));
            if (mirror.Value && l.Twin != null) l.Mirror();
            e.Use();
        }

        // --- the bake page ---

        /// <param name="state">What is baked now.</param>
        /// <param name="own">The tab's name, for its own curves.</param>
        protected void BakeRows(IBake bake, string state, bool any, string own, string other, string ownHint, string kkpeHint,
                                int characters, Action<bool> begin, Action<bool> clear)
        {
            LiveRow.Text(state, any ? Look.Good : Look.Dim);

            Head("Write to");
            GUILayout.BeginHorizontal();
            bool ready = BakeShared.KkpeBridge.Installed;
            GUI.enabled = ready;
            if (Pick(bake.ToKkpe, ready ? "KKPE bones" : "KKPE (not installed)", kkpeHint, GUILayout.Width(150f)) && ready) _pending = () => bake.ToKkpe = true;
            GUI.enabled = true;
            if (Pick(!bake.ToKkpe, own + " curves", ownHint, GUILayout.Width(150f))) _pending = () => bake.ToKkpe = false;
            GUILayout.Space(10f);
            GUI.enabled = bake.ToKkpe;
            bake.IncludeOther = GUILayout.Toggle(bake.IncludeOther, " With " + other, GUILayout.Width(110f));
            GUI.enabled = true;
            Hint("Takes what " + other + " does on this character into the same bake. KKPE bones only.");
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            bake.Accuracy = Mathf.Max(0.01f, Row("bac", "Accuracy", bake.Accuracy, 0.1f, 2f, "The most any frame may be off, in mm. Higher = fewer keyframes."));
            GUILayout.Space(10f);
            bake.SettlePass = GUILayout.Toggle(bake.SettlePass, " Settle first", GUILayout.Width(110f));
            Hint("Plays it through once before recording, so a loop starts with the motion its end left behind.");
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            var tall = GUILayout.Height(32f);
            if (bake.Running)
            {
                if (GUILayout.Button("Cancel", GUILayout.Width(120f), tall)) bake.Cancel();
                GUILayout.Space(8f);
                LiveRow.Cell((bake.Progress * 100f).ToString("0") + " %", Look.Good, 50f);
            }
            else
            {
                if (GUILayout.Button("Bake", GUILayout.Width(120f), tall)) _pending = () => begin(false);
                Hint("Plays the timeline through and writes what this character's body does as keys.");
                if (characters > 1)
                {
                    if (GUILayout.Button("Bake all (" + characters + ")", GUILayout.Width(110f), tall)) _pending = () => begin(true);
                    Hint("The same for every character in the list.");
                }
                if (GUILayout.Button("Clear", GUILayout.Width(80f), tall)) _pending = () => clear(false);
                Hint("Takes the bake off again. The live motion and any KKPE edit you made by hand come back.");
                if (characters > 1)
                {
                    if (GUILayout.Button("Clear all", GUILayout.Width(80f), tall)) _pending = () => clear(true);
                    Hint("The same for every character in the list.");
                }
                GUILayout.FlexibleSpace();
            }
            GUILayout.EndHorizontal();
            LiveRow.Text(bake.Status, bake.Running ? Look.Good : Look.Dim, 2);
        }

        /// <summary>KKPE keys in a scene from before bakes were remembered: only the user knows what they are.</summary>
        protected void Undecided(int parts, Action oldBake, Action mine)
        {
            GUILayout.Label(parts + " part(s) already have KKPE keys, and this older scene doesn't say what they are:", Look.Warn);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("An old bake (replace it)")) _pending = oldBake;
            if (GUILayout.Button("Keys I made (keep them)")) _pending = mine;
            GUILayout.EndHorizontal();
        }
    }
}
