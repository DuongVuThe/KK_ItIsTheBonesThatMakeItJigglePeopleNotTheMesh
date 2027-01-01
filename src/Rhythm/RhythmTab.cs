// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using ItIsTheBonesThatMakeItJigglePeopleNotTheMesh;
using KKAPI.Studio;
using LiveUI;
using Studio;
using UnityEngine;

namespace Rhythm
{
    /// <summary>Pose two characters, pick a movement, a speed and a strength, look at it, write the keys.</summary>
    internal class RhythmTab : ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.Tab
    {
        private const int MovementPage = 0, SectionsPage = 1, FinePage = 2;
        private static readonly string[] Names = { "Movement", "Sections", "Fine tuning" };

        internal static RhythmTab Instance;
        public override string Title => "Rhythm";
        public override ConfigEntry<KeyboardShortcut> Hotkey => RhythmPlugin.WindowHotkey;

        private static readonly string[] Styles_ = { "He thrusts", "She rides", "Both meet", "She grinds", "Nothing" };
        private static readonly string[] StyleHints =
        {
            "The first one leads, the second answers a little later.",
            "The second one leads, the first gives way a little.",
            "Both move toward each other on the beat.",
            "The second one circles or sways without pulling away.",
            "Leaves this stretch of the timeline alone: no keys are written or removed here.",
        };

        private Pair _pair;
        private Section _section;
        private int _page;

        internal static RhythmTab Create() => Instance ?? (Instance = new RhythmTab());

        public override void Draw()
        {
            var runner = RhythmRunner.Instance;
            if (Event.current.type == EventType.Layout)
            {
                if (!runner.Pairs.Contains(_pair)) { _pair = runner.Pairs.FirstOrDefault(); _section = null; }
                if (_pair != null && !_pair.Sections.Contains(_section)) _section = _pair.Sections[0];
                runner.Shown = _section;
            }
            DrawPairs(runner);
            if (_pair == null || _section == null)
            {
                GUILayout.Space(10f);
                GUILayout.Label("Rhythm writes the movement of two characters as normal Timeline keys on hips, waist and shoulders.", Look.Dim);
                GUILayout.Label("1. Pose both at the deepest point, with IK on.\n2. Select both in Studio's list and press Add pair.\n3. Choose a movement, switch on Preview, and write the keys when you like it.", Look.Dim);
                GUILayout.FlexibleSpace();
                return;
            }

            DrawKeys();
            Pages(_page, Names, i => _page = i);
            BeginList(_page);
            if (_page == SectionsPage) DrawSections();
            else
            {
                DrawWhich();
                if (_page == MovementPage) DrawMovement(); else DrawFine();
            }
            EndList();
        }

        /// <summary>Which section the page is about, as soon as there is more than one.</summary>
        private void DrawWhich()
        {
            int n = _pair.Sections.Count, at = _pair.Sections.IndexOf(_section);
            if (n < 2) return;
            GUILayout.BeginHorizontal();
            GUI.enabled = at > 0;
            if (GUILayout.Button("<", GUILayout.Width(30f))) Go(at - 1);
            GUI.enabled = at < n - 1;
            if (GUILayout.Button(">", GUILayout.Width(30f))) Go(at + 1);
            GUI.enabled = true;
            LiveRow.Text("Section " + (at + 1) + " of " + n + ", " + _section.Start.ToString("0.00") + " to " + _pair.End(at).ToString("0.00") + " s", Look.Head);
            GUILayout.EndHorizontal();
        }

        private void Go(int i) { var to = _pair.Sections[i]; _pending = () => { _section = to; ForgetTyping(); }; }

        // --- pairs ---

        private void DrawPairs(RhythmRunner runner)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Pairs", Look.Head);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Add pair", GUILayout.Width(90f))) _pending = () => AddPair(runner);
            Hint("Pose both at the deepest point with IK on, select both in Studio's list, then press this.");
            GUI.enabled = _pair != null;
            if (GUILayout.Button("Swap", GUILayout.Width(60f))) _pending = Swap;
            Hint("Changes who is the first one (who thrusts) and who the second (who rides).");
            if (GUILayout.Button("Remove", GUILayout.Width(70f))) _pending = () => { runner.Pairs.Remove(_pair); _pair = null; if (runner.Pairs.Count == 0) runner.SetPreview(false); };
            Hint("Forgets the pair here. Keys already written stay in Timeline.");
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            People(runner.Pairs, _pair, p => p.Name(0) + "  +  " + p.Name(1), null, null, p => { _pair = p; _section = null; });
        }

        private void AddPair(RhythmRunner runner)
        {
            var two = StudioAPI.GetSelectedObjects().OfType<OCIChar>().Distinct().ToList();
            if (two.Count != 2) { Say("Select exactly two characters first.", true); return; }
            // A man goes first; of two alike, the one selected first.
            if (two[0].charInfo.sex != 0 && two[1].charInfo.sex == 0) two.Reverse();
            if (runner.Pairs.Any(p => p.Who.Contains(two[0]) || p.Who.Contains(two[1]))) { Say("One of them is already in a pair.", true); return; }
            _pair = runner.Add(two[0], two[1]);
            _section = null;
            Say("");
        }

        private void Swap()
        {
            bool had = KeyWriter.Clear(_pair, true);
            var a = _pair.Who[0]; _pair.Who[0] = _pair.Who[1]; _pair.Who[1] = a;
            foreach (var s in _pair.Sections)
            {
                var rest = s.Rest[0]; s.Rest[0] = s.Rest[1]; s.Rest[1] = rest;
                _pair.TakePose(s, RhythmClock.Now);
            }
            if (had) Say("Swapped. The old keys are out: write them again.");
        }

        // --- the section shown ---

        private void DrawMovement()
        {
            var s = _section;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Styles_.Length; i++)
            {
                var style = (Style)i;
                if (Pick(s.Style == style, Styles_[i], StyleHints[i])) _pending = () => s.Style = style;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            s.Speed = Mathf.Max(0.01f, Row("spd", "Speed", s.Speed, 0.3f, 5f, "Strokes a second. Whole strokes are fitted into the section, so the line below can be a little different."));
            s.Strength = Mathf.Max(0f, Row("str", "Strength", s.Strength, 0f, 2f, "Longer, harder strokes and a stronger answer. 0 = stands still."));
            GUILayout.EndHorizontal();

            int n = _pair.Sections.IndexOf(s);
            float period = _pair.Period(n);
            LiveRow.Text(s.Style == Style.None ? "" : _pair.Count(n) + " strokes of " + period.ToString("0.00") + " s, " + (1000f * Stroke.Metres(s, period)).ToString("0") + " mm long", Look.Dim);

            Head("Presets");
            Presets(BuiltIn, Own(), name => Use(name), RhythmPresets.Delete, RhythmPresets.Problem, name => { RhythmPresets.Save(name, _section); return RhythmPresets.Own.ContainsKey(name); },
                "Keeps movement, speed, strength and fine tuning. Pose and direction are not part of it.");
        }

        private static readonly string[] BuiltIn = RhythmPresets.BuiltIn.Select(p => p.Key).ToArray();
        private readonly List<string> _own = new List<string>();

        private List<string> Own()
        {
            if (Event.current.type == EventType.Layout) { _own.Clear(); _own.AddRange(RhythmPresets.Own.Keys); }
            return _own;
        }

        private void Use(string name)
        {
            foreach (var p in RhythmPresets.BuiltIn) if (p.Key == name) { RhythmPresets.Apply(p.Value, _section, true); return; }
            if (RhythmPresets.Own.TryGetValue(name, out string text)) RhythmPresets.Apply(text, _section, true);
        }

        private void DrawSections()
        {
            for (int i = 0; i < _pair.Sections.Count; i++)
            {
                var s = _pair.Sections[i];
                string label = s.Start.ToString("0.00") + " - " + _pair.End(i).ToString("0.00") + " s    " + Styles_[(int)s.Style]
                    + (s.Style == Style.None ? "" : "    " + s.Speed.ToString("0.0#") + " a second, strength " + s.Strength.ToString("0.0#")) + (s.Linked ? "" : "    own pose");
                if (Pick(s == _section, label)) _pending = () => { _section = s; ForgetTyping(); };
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Split at the playhead")) _pending = Split;
            Hint("Cuts the section under Timeline's playhead in two. Each half can then have its own movement.");
            GUI.enabled = _pair.Sections.Count > 1;
            if (GUILayout.Button("Remove section")) _pending = RemoveSection;
            Hint("The section before it takes over its time.");
            GUI.enabled = true;
            if (GUILayout.Button("Take pose")) _pending = () => Pose(false);
            Hint("This section moves around the pose of now, and no longer around the shared one.");
            if (GUILayout.Button("for all")) _pending = () => Pose(true);
            Hint("Every section moves around the pose of now.");
            GUILayout.EndHorizontal();

            int at = _pair.Sections.IndexOf(_section);
            GUILayout.BeginHorizontal();
            GUI.enabled = at > 0;
            float start = Row("sta", "Starts at", _section.Start, 0f, Mathf.Max(0.1f, Pair.Duration), "Seconds in Timeline. The first section always starts at 0.");
            if (at > 0) _section.Start = Mathf.Clamp(start, _pair.Sections[at - 1].Start + 0.1f, Mathf.Max(_pair.Sections[at - 1].Start + 0.1f, _pair.End(at) - 0.1f));
            GUI.enabled = _pair.Sections.Count > 1;
            _section.Blend = Mathf.Max(0f, Row("bln", "Blend s", _section.Blend, 0f, 2f, "How long it takes to come over from the section before. The first one comes over from the last, for the loop. At least a quarter of a stroke, or it would jump."));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void Split()
        {
            float now = RhythmClock.Now;
            int i = _pair.IndexAt(now);
            if (now - _pair.Sections[i].Start < 0.1f || _pair.End(i) - now < 0.1f) { Say("Move Timeline's playhead to where the new section should start.", true); return; }
            var s = _pair.Sections[i].Copy();
            s.Start = now;
            _pair.Sections.Insert(i + 1, s);
            _section = s;
            ForgetTyping();
        }

        private void RemoveSection()
        {
            int i = _pair.Sections.IndexOf(_section);
            _pair.Sections.RemoveAt(i);
            _pair.Sections[0].Start = 0f;
            _section = _pair.Sections[Mathf.Max(0, i - 1)];
            ForgetTyping();
        }

        private void Pose(bool all)
        {
            var take = _section;
            _pair.TakePose(take, RhythmClock.Now);
            take.Linked = all || _pair.Sections.Count == 1;
            if (all)
                foreach (var s in _pair.Sections)
                {
                    if (s == take) continue;
                    for (int w = 0; w < 2; w++) { take.Rest[w].CopyTo(s.Rest[w], 0); take.Axes[w].CopyTo(s.Axes[w], 0); }
                    s.Linked = true;
                }
            Say(_pair.Keys != null ? "Pose taken. Write the keys again to use it." : "Pose taken.");
        }

        private void DrawFine()
        {
            var s = _section;
            GUILayout.BeginHorizontal();
            s.Length = Mathf.Max(0f, Row("len", "Length", s.Length, 20f, 250f, "Millimetres at strength 1 and two strokes a second. Faster strokes get shorter by themselves.", "0"));
            s.Push = Mathf.Clamp(Row("psh", "Push share", s.Push, 0.15f, 0.7f, "How much of a stroke goes in. Lower = pulls back slowly and comes in fast."), 0.02f, 0.95f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            s.Sharp = Row("shp", "Impact", s.Sharp, 0f, 1f, "0 slows down before the contact, 1 arrives at full speed.");
            s.Vary = Row("var", "Variation", s.Vary, 0f, 1f, "Makes strokes differ in length. The same every time it plays.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            s.Waist = Row("wai", "Waist", s.Waist, 0f, 2f, "Of the hips' way. More than 1 tips the pelvis with the stroke.");
            s.Shoulders = Row("sho", "Shoulders", s.Shoulders, 0f, 1f, "Of the hips' way, a little later. 0 leaves the shoulders where they are.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            s.Answer = Row("ans", "Answer", s.Answer, 0f, 1f, "How far the other one is moved by it.");
            s.Delay = Row("del", "Delay", s.Delay, 0.05f, 0.4f, "When the other one is furthest, as a share of a stroke after the contact.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            s.Up = Row("aup", "Angle up", s.Up, -60f, 60f, "Turns the direction of the strokes, in degrees.", "0");
            s.Side = Row("asi", "Angle side", s.Side, -60f, 60f, "Turns the direction of the strokes, in degrees.", "0");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            s.Sway = Mathf.Clamp01(Row("swy", "Grind", s.Sway, 0f, 1f, "Only for She grinds: 0 front and back, 0.5 circles, 1 side to side."));
            GUILayout.Label("Toward", Look.Name, GUILayout.Width(76f), GUILayout.Height(21f));
            if (Pick(!s.Head, "Hips", "Strokes go along the line from his hips to hers.")) _pending = () => s.Head = false;
            if (Pick(s.Head, "Head", "Strokes go along the line from his hips to her head.")) _pending = () => s.Head = true;
            GUILayout.EndHorizontal();
        }

        // --- the keys ---

        /// <summary>Always in view: the preview, the keys, and what stands in their way.</summary>
        private void DrawKeys()
        {
            var runner = RhythmRunner.Instance;
            var tall = GUILayout.Height(32f);
            GUILayout.Space(2f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(runner.Preview, "Preview", GUI.skin.button, GUILayout.Width(90f), tall) != runner.Preview) { bool on = !runner.Preview; _pending = () => runner.SetPreview(on); }
            Hint("Shows the movement over the pose, also while Timeline stands still. Changes nothing in the scene.");
            GUI.enabled = BakeShared.TimelineRows.Installed;
            if (GUILayout.Button(_pair.Keys != null ? "Write the keys again" : "Write the keys", tall)) _pending = Write;
            Hint("Puts normal Timeline keys on hips, waist and shoulders of both, starting and ending pulled back. The scene then plays without this plugin.");
            GUI.enabled = _pair.Keys != null;
            if (GUILayout.Button("Clear", GUILayout.Width(80f), tall)) _pending = () => { KeyWriter.Clear(_pair, true); Say("The keys are out. What was there before is back."); RhythmRunner.Instance.Check(_pair); };
            Hint("Takes these keys out again. Keys that were there before come back.");
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            string others = _pair.Others > 0 ? _pair.Others + " other keys here will be set aside" : "";
            string text = _pair.Problem.Length > 0 ? others.Length > 0 ? _pair.Problem + "\n" + others : _pair.Problem
                : others.Length > 0 ? others
                : _pair.Edited ? "Changed by hand: writing replaces that"
                : runner.Preview ? RhythmClock.Playing ? "The preview follows the timeline" : "The preview shows the chosen section"
                : _pair.Keys != null ? "The keys are in Timeline" : "No keys written yet";
            LiveRow.Text(text, _pair.Problem.Length > 0 || _pair.Others > 0 || _pair.Edited ? Look.Warn : runner.Preview || _pair.Keys != null ? Look.Good : Look.Dim, 2);
        }

        private void Write()
        {
            string text = KeyWriter.Write(_pair);
            RhythmRunner.Instance.Check(_pair);
            Say(text, _pair.Keys == null);
            // Seen as it now plays, not as the preview shows it.
            if (_pair.Keys != null) RhythmRunner.Instance.SetPreview(false);
        }
    }
}
