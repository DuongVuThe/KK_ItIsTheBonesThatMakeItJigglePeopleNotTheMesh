// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using KKAPI.Studio;
using BakeShared;
using ItIsTheBonesThatMakeItJigglePeopleNotTheMesh;
using LiveUI;
using UnityEngine;

namespace Squish
{
    /// <summary>Pick the characters, then set how heavy each part is.</summary>
    internal class SquishTab : ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.Tab
    {
        private const int WeightPage = 0, PartsPage = 1, PresetsPage = 2, BakePage = 3;
        private static readonly string[] Names = { "Weight", "Parts", "Presets", "Bake" }, Defaults = { SquishPresets.DefaultsName };

        internal static SquishTab Instance;
        public override string Title => "Squish";
        public override ConfigEntry<KeyboardShortcut> Hotkey => SquishPlugin.WindowHotkey;

        private SquishRig _selected;
        private ChaControl _seen;
        private int _page;
        private bool _presetToAll;

        internal static SquishTab Create() => Instance ?? (Instance = new SquishTab());

        public override void Draw()
        {
            var runner = SquishRunner.Instance;
            if (runner == null) { GUILayout.Label("Not running."); GUILayout.FlexibleSpace(); return; }

            if (Event.current.type == EventType.Layout)
            {
                if (_selected != null ? !runner.Rigs.Contains(_selected) : runner.Rigs.Count > 0) { _selected = runner.Rigs.FirstOrDefault(); ForgetTyping(); }
                if (Picked != _seen)
                {
                    _seen = Picked;
                    var same = runner.Rigs.Find(r => r.Character == Picked);
                    if (same != null && same != _selected) { _selected = same; ForgetTyping(); }
                }
            }
            DrawCharacters(runner);
            if (_selected == null)
            {
                GUILayout.Space(10f);
                GUILayout.Label("Squish gives a body weight: what is soft hangs, trails behind a movement and swings out.", Look.Dim);
                GUILayout.Label("1. Select a character in Studio's list and press Add selected.\n2. Set Amount, or pick a preset.\n3. Pose her, play the timeline, and change single parts on the page Parts.", Look.Dim);
                GUILayout.FlexibleSpace();
                return;
            }

            Pages(_page, Names, i => _page = i);
            if (_page == PartsPage) { DrawParts(_selected); return; }
            BeginList(_page);
            if (_page == WeightPage) DrawWeight(_selected);
            else if (_page == PresetsPage) DrawPresets(_selected, runner);
            else DrawBake(_selected, runner);
            EndList();
        }

        private void DrawCharacters(SquishRunner runner)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Characters", Look.Head);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Add selected", GUILayout.Width(110f))) _pending = () => AddSelected(runner);
            Hint("Adds the characters selected in Studio's list.");
            GUI.enabled = _selected != null;
            if (GUILayout.Button("Remove", GUILayout.Width(70f))) { var gone = _selected; _pending = () => runner.Remove(gone); }
            Hint("Takes the picked character off this list. Keys in Timeline stay.");
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            // An older scene may bring this along; there is nothing to see of it otherwise.
            if (!runner.Enabled && GUILayout.Button("Squish is off for this whole scene. Turn it on")) _pending = () => runner.Enabled = true;

            People(runner.Rigs, _selected, r => r.Name, r => r.Enabled, (r, on) => r.Enabled = on, r => { _selected = r; Picked = r.Character; });
            if (_selected != null)
                _selected.Amount = Row("amt", "Amount", _selected.Amount, 0f, 3f, "Scales every part. Can be keyed in Timeline as 'Squish: amount'.", whole: true);
        }

        // --- presets ---

        private void DrawPresets(SquishRig rig, SquishRunner runner)
        {
            Presets(Defaults, SquishPresets.Names(), name => Load(name, rig, runner), SquishPresets.Delete, SquishPresets.Problem, name => SquishPresets.Save(name, rig),
                "Saves Amount and everything on Weight and Parts under that name, for any scene and character.");
            GUI.enabled = runner.Rigs.Count > 1;
            _presetToAll = GUILayout.Toggle(_presetToAll, " Load onto all characters in the list");
            GUI.enabled = true;
        }

        private void Load(string name, SquishRig rig, SquishRunner runner)
        {
            var targets = _presetToAll && runner.Rigs.Count > 1 ? runner.Rigs.ToList() : new List<SquishRig> { rig };
            int done = 0;
            foreach (var r in targets) if (SquishPresets.Load(name, r)) done++;
            if (done == 0) { Say("'" + name + "' is no longer in the presets file.", true); return; }
            if (name != SquishPresets.DefaultsName) PresetNamed(name);
            Say("Loaded '" + name + "' onto " + (done == 1 ? targets[0].Name : done + " characters") + ".");
        }

        // --- the whole body ---

        private void DrawWeight(SquishRig rig)
        {
            Head("The whole body");
            GUILayout.BeginHorizontal();
            rig.GravityScale = Row("grv", "Gravity", rig.GravityScale, 0f, 3f, "The pull itself. Above 1 the whole body looks heavier and softer.");
            rig.Bounce = Row("bnc", "Bounce", rig.Bounce, 0f, 1f, "0 settles without any wobble, higher swings past its rest.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            rig.Motion = Row("mot", "Movement", rig.Motion, 0f, 3f, "How much her own movement throws the flesh around. 0 leaves only the hang.");
            rig.Trail = Row("trl", "Trail", rig.Trail, 0f, 1f, "How far the flesh drags behind while she moves, slow movements included.");
            GUILayout.EndHorizontal();
            LiveRow.Text("Largest sag now: " + rig.LargestMm.ToString("0.0") + " mm", rig.LargestMm > 0.05f ? Look.Good : Look.Dim);

            Head("Fine tuning");
            GUILayout.BeginHorizontal();
            rig.MaxSag = Mathf.Max(0.0001f, Row("max", "Limit m", rig.MaxSag, 0.005f, 0.15f, "The furthest any part may go, in metres.", "0.000"));
            rig.Delay = Mathf.Max(0f, Row("dly", "Delay s", rig.Delay, 0f, 0.4f, "How long the flesh keeps going the old way after she changes direction.", "0.000"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            rig.FrequencyScale = Mathf.Max(0.01f, Row("fqx", "Speed \u00d7", rig.FrequencyScale, 0.2f, 2f, "The wobble speed of every part. Below 1 is slower and heavier."));
            rig.DampingScale = Mathf.Max(0f, Row("dpx", "Damping \u00d7", rig.DampingScale, 0.15f, 2f, "Below 1 lets every part swing more times before it stops."));
            GUILayout.EndHorizontal();
        }

        // --- bake ---

        private void DrawBake(SquishRig rig, SquishRunner runner)
        {
            var bake = SquishBake.Instance;
            if (bake == null || !SquishTimelineAccess.Installed)
            {
                GUILayout.Label("Timeline is not installed, so there is nothing to bake into.", Look.Warn);
                return;
            }

            if (rig.Undecided.Count > 0)
                Undecided(rig.Undecided.Count, () => { foreach (var b in rig.Undecided) BakeHub.Mark(b, ""); rig.Legacy = false; }, () => rig.Legacy = false);

            int driven = rig.DrivenCount;
            BakeRows(bake, rig.BakedCount + " part(s) baked to KKPE, " + driven + " on Squish curves", driven + rig.BakedCount > 0,
                "Squish", "Jiggle", "The plugin's own curves, one a part. Limit and Spread can still be changed after; the scene needs this plugin to play.",
                "The finished bones; plays without this plugin.",
                runner.Rigs.Count,
                all => bake.Begin(all ? runner.Rigs.ToList() : new List<SquishRig> { rig }),
                all => bake.ClearBaked(all ? runner.Rigs.ToList() : new List<SquishRig> { rig }));
        }

        // --- parts ---

        private void DrawParts(SquishRig rig)
        {
            Lines(rig, 0, () => rig.Targets.Where(t => t.Bone != null).Select(t => PartOf(rig, t)));
            PartButtons(SquishPlugin.MirrorValues);
            PartHead();
            var target = _part != null && _part.Bone != null ? rig.TargetByBone(_part.Bone.name) : null;
            if (target != null) PartPanel(rig, target);
            PartList(PartsPage, 0.06f, "Weight: how far it hangs. Drag to change. The number is how far it is from its rest now.", SquishPlugin.MirrorValues);
        }

        private static PartLine PartOf(SquishRig rig, SquishRig.Target t) => new PartLine
        {
            Name = t.Part, Bone = t.Bone,
            On = () => t.Enabled, Turn = on => t.Enabled = on,
            Main = () => t.Weight, Set = v => t.Weight = v,
            Live = () => (t.Offset.magnitude * 1000f).ToString("0.0") + " mm", Lively = () => t.Offset.magnitude > 0.0005f,
            Mirror = () => MirrorFrom(rig, t),
        };

        private void PartPanel(SquishRig rig, SquishRig.Target t)
        {
            float weight = t.Weight, spread = t.Spread, speed = t.Frequency, damping = t.Damping, movement = t.Sensitivity, lean = t.Lean;
            GUILayout.BeginHorizontal();
            t.Weight = Row("pw", "Weight", t.Weight, 0f, 0.06f, "How far it hangs, in metres.", "0.000");
            t.Spread = Row("ps", "Spread", t.Spread, 0f, 1.5f, "How much of that becomes shape instead of travel. High looks like jelly, low like a firm mass.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            t.Frequency = Mathf.Max(0.01f, Row("pf", "Speed Hz", t.Frequency, 0.3f, 6f, "How quickly it wobbles.", "0.0"));
            t.Damping = Mathf.Max(0f, Row("pd", "Damping", t.Damping, 0.05f, 1f, "How fast the wobble dies away."));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            t.Sensitivity = Row("pm", "Movement", t.Sensitivity, 0f, 3f, "How much her movement does to this part. 0 = only its weight.");
            t.Lean = Row("pr", "Lean", t.Lean, 0f, 1f, "How much it tips with the sag.");
            GUILayout.EndHorizontal();
            if (SquishPlugin.MirrorValues.Value && (weight != t.Weight || spread != t.Spread || speed != t.Frequency || damping != t.Damping || movement != t.Sensitivity || lean != t.Lean)) MirrorFrom(rig, t);
        }

        /// <summary>A part's values to the other side, paired on the bone's _L / _R suffix.</summary>
        private static void MirrorFrom(SquishRig rig, SquishRig.Target source)
        {
            var name = source.Bone != null ? source.Bone.name : null;
            if (string.IsNullOrEmpty(name)) return;

            string partner;
            if (name.EndsWith("_L")) partner = name.Substring(0, name.Length - 2) + "_R";
            else if (name.EndsWith("_R")) partner = name.Substring(0, name.Length - 2) + "_L";
            else return;

            foreach (var other in rig.Targets)
            {
                if (other == source || other.Bone == null || other.Bone.name != partner) continue;
                other.Enabled = source.Enabled;
                other.Weight = source.Weight;
                other.Spread = source.Spread;
                other.Frequency = source.Frequency;
                other.Damping = source.Damping;
                other.Sensitivity = source.Sensitivity;
                other.Lean = source.Lean;
                return;
            }
        }

        private void AddSelected(SquishRunner runner)
        {
            if (!StudioAPI.InsideStudio) return;
            foreach (var oci in StudioAPI.GetSelectedCharacters())
            {
                var rig = runner.Add(oci.charInfo);
                if (rig != null) { _selected = rig; Picked = rig.Character; }
            }
        }
    }
}
