// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using KKAPI.Studio;
using BakeShared;
using ItIsTheBonesThatMakeItJigglePeopleNotTheMesh;
using LiveUI;
using UnityEngine;

namespace Jiggle
{
    /// <summary>Pick the character who gets hit, then what hits her and how she takes it.</summary>
    internal class JiggleTab : ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.Tab
    {
        private enum Page { Hits, Drive, Slaps, Feel, Parts, Bake }
        private static readonly Page[] New = { Page.Hits, Page.Slaps, Page.Feel, Page.Parts, Page.Bake }, Older = { Page.Drive, Page.Slaps, Page.Parts, Page.Bake };
        private static readonly string[] NewNames = New.Select(p => p.ToString()).ToArray(), OlderNames = Older.Select(p => p.ToString()).ToArray();

        internal static JiggleTab Instance;
        public override string Title => "Jiggle";
        public override ConfigEntry<KeyboardShortcut> Hotkey => JigglePlugin.WindowHotkey;

        private JiggleRig _selected;
        private ChaControl _seen;
        private Page _page = Page.Hits;
        private bool _masterShown;
        private HitSource _sourceOpen;
        private Vector2 _refScroll;

        internal static JiggleTab Create() => Instance ?? (Instance = new JiggleTab());

        public override void Draw()
        {
            var runner = JiggleRunner.Instance;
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
                GUILayout.Label("Jiggle is what a hit does to a body: a thrust, a slap, a bump.", Look.Dim);
                GUILayout.Label("1. Select the character who gets hit in Studio's list and press Add selected.\n2. On the page Hits, choose what hits her. The nearest man's hips are followed from the start.\n3. Play the timeline, and change how she takes it on the page Feel.", Look.Dim);
                GUILayout.FlexibleSpace();
                return;
            }

            if (_selected.Old) DrawModes(_selected);
            bool hitting = _selected.Hitting;
            var pages = hitting ? New : Older;
            int at = System.Array.IndexOf(pages, _page);
            if (at < 0) { at = 0; if (Event.current.type == EventType.Layout) _page = pages[0]; }
            Pages(at, hitting ? NewNames : OlderNames, i => _page = pages[i]);

            var page = pages[at];
            if (page == Page.Parts) { DrawParts(_selected); return; }
            BeginList((int)page);
            switch (page)
            {
                case Page.Hits: DrawSources(_selected); break;
                case Page.Drive: DrawDrive(_selected); break;
                case Page.Slaps: DrawSlaps(_selected); break;
                case Page.Feel: DrawFeel(_selected); break;
                case Page.Bake: DrawBake(_selected, runner); break;
            }
            EndList();
        }

        // --- characters ---

        private void DrawCharacters(JiggleRunner runner)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Characters", Look.Head);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Add selected", GUILayout.Width(110f))) _pending = () => AddSelected(runner);
            Hint("Select the character who gets hit in Studio first. The nearest man's hips are followed from the start.");
            GUI.enabled = _selected != null;
            if (GUILayout.Button("Remove", GUILayout.Width(70f))) { var gone = _selected; _pending = () => runner.Remove(gone); }
            Hint("Takes the picked character off this list. Keys in Timeline stay.");
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            // Two settings older scenes may bring along; there is nothing to see of them otherwise.
            if (!runner.Enabled && GUILayout.Button("Jiggle is off for this whole scene. Turn it on")) _pending = () => runner.Enabled = true;
            if (Event.current.type == EventType.Layout) _masterShown = runner.Rigs.Count > 0 && (runner.MasterScale != 1f || _masterShown);

            People(runner.Rigs, _selected, r => r.Name, r => r.Enabled, (r, on) => r.Enabled = on, r => { _selected = r; Picked = r.Character; });
            if (_masterShown)
                runner.MasterScale = Row("master", "All of them", runner.MasterScale, 0f, 3f, "This scene was saved with an amount for everyone. 1 = as each is set.", whole: true);
            if (_selected != null)
                _selected.Scale = Row("charScale", "Amount", _selected.Scale, 0f, 3f, "Everything on this character, slaps too. Can be keyed in Timeline as 'Jiggle: amount'.", whole: true);
        }

        private void AddSelected(JiggleRunner runner)
        {
            if (!StudioAPI.InsideStudio) return;

            foreach (var oci in StudioAPI.GetSelectedCharacters())
            {
                var rig = runner.Add(oci.charInfo);
                if (rig != null) { _selected = rig; Picked = rig.Character; }
            }
        }

        // --- hits ---

        private void DrawSources(JiggleRig rig)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Follow", Look.Name, GUILayout.Width(46f), GUILayout.Height(21f));
            if (GUILayout.Button("Nearest man")) _pending = () => { bool found = JiggleRunner.FollowNearest(rig); Say(found ? "" : "There is nobody else in the scene.", true); };
            Hint("Follows his hips however they are moved. The first lap finds the hits, from the second on every lap is the same.");
            if (GUILayout.Button("Selected object")) _pending = () => AddObjects(rig);
            Hint("Follows whatever is selected in Studio.");
            if (GUILayout.Button("Timeline row")) _pending = () => AddRow(rig);
            Hint("Reads the hits from the position row (or key) selected in Timeline.");
            GUI.enabled = rig.Sources.Count > 0;
            if (GUILayout.Button("Test hit", GUILayout.Width(80f))) foreach (var s in rig.Sources) if (s.On) s.Test(rig);
            GUI.enabled = true;
            Hint("Hits her once now, without playing.");
            GUILayout.EndHorizontal();
            if (rig.Sources.Count == 0) GUILayout.Label("Nothing hits her yet. Choose above what to follow.", Look.Dim);

            for (int i = 0; i < rig.Sources.Count; i++) DrawSource(rig, rig.Sources[i], "src" + i);
        }

        private void DrawSource(JiggleRig rig, HitSource s, string id)
        {
            bool more = _sourceOpen == s;
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(Room));
            _inset = 18f;
            GUILayout.BeginHorizontal();
            s.On = GUILayout.Toggle(s.On, "", GUILayout.Width(18f));
            LiveRow.Cell((s.IsRow ? "Row: " : "") + s.Label, Look.Head, 210f);
            LiveRow.Cell(s.SinceHit() < 0.15f ? "\u25CF" : "\u25CB", Look.Good, 16f);
            LiveRow.Text(s.Note, s.Hits.Count > 0 ? Look.Good : Look.Dim);
            if (GUILayout.Button("Remove", GUILayout.Width(66f))) _pending = () => rig.Sources.Remove(s);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            foreach (HitSource.Area area in new[] { HitSource.Area.Pelvis, HitSource.Area.Mouth })
                if (Pick(s.Where == area, area == HitSource.Area.Pelvis ? "Pelvis" : "Mouth", "Where it hits her.", GUILayout.Width(60f))) { s.Where = area; s.Edited(); }
            s.Strength = Row(id + "s", "Strength", s.Strength, 0f, 2f, "Of the hits from this one.");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(more ? "Less" : "More", GUILayout.Width(48f))) _pending = () => _sourceOpen = more ? null : s;
            GUILayout.EndHorizontal();

            if (more)
            {
                GUILayout.BeginHorizontal();
                s.Offset = Row(id + "o", "Timing s", s.Offset, -0.15f, 0.15f, "Seconds later (or earlier) than the contact found.", "0.000");
                s.BySpeed = Row(id + "b", "By speed", s.BySpeed, 0f, 1f, "How much harder faster thrusts hit.");
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                float ignore = Row(id + "i", "Skip small", s.Ignore, 0f, 0.9f, "Thrusts shorter than this share of the ones around them don't count.");
                if (ignore != s.Ignore) { s.Ignore = ignore; s.Edited(); }
                bool flip = GUILayout.Toggle(s.Flip, " Other end", GUILayout.Width(84f)), own = s.HerOwn;
                Hint("The hit is at the far end of the movement.");
                if (s.IsRow) { own = GUILayout.Toggle(s.HerOwn, " Moves her", GUILayout.Width(84f)); Hint("The row moves her, not him: the push goes the other way."); }
                if (flip != s.Flip || own != s.HerOwn) { s.Flip = flip; s.HerOwn = own; s.Edited(); }
                GUILayout.EndHorizontal();
            }
            _inset = 0f;
            GUILayout.EndVertical();
        }

        private void AddObjects(JiggleRig rig)
        {
            int n = 0;
            foreach (var oci in StudioAPI.GetSelectedObjects())
            {
                if ((oci as Studio.OCIChar)?.charInfo == rig.Character) continue;
                rig.Sources.Add(HitSource.FromObject(oci));
                n++;
            }
            Say(n > 0 ? "" : "Select the man, or the item that hits her, in Studio's list first.", true);
        }

        private void AddRow(JiggleRig rig)
        {
            var sel = TimelineAccess.GetSelection();
            var row = sel.Interpolable;
            if (row == null || row.keyframes.Count < 2 || !(row.keyframes.Values[0].value is Vector3))
            { Say("Select a position row in Timeline (or one of its keys) first.", true); return; }
            rig.Sources.Add(HitSource.FromRow(row, rig));
            Say("");
        }

        // --- slaps ---

        private struct Angle { public string Name, Hint; public float Around, Up; }
        private static readonly Angle[] Angles =
        {
            new Angle { Name = "Behind", Around = 0f, Up = 0f, Hint = "Flat on, from straight behind." },
            new Angle { Name = "Side", Around = 75f, Up = 0f, Hint = "From her outer side, across." },
            new Angle { Name = "From below", Around = 0f, Up = 60f, Hint = "Swung upward: lifts the cheek." },
            new Angle { Name = "From above", Around = 0f, Up = -60f, Hint = "Swung downward." },
            new Angle { Name = "Glancing up", Around = 45f, Up = 35f, Hint = "From the side and upward." },
        };

        private Timeline.Keyframe _slapKey;
        private List<KeyValuePair<float, Timeline.Keyframe>> _slapKeys = new List<KeyValuePair<float, Timeline.Keyframe>>();

        private void DrawSlaps(JiggleRig rig)
        {
            var slaps = rig.Slaps;
            var oci = TimelineAccess.OciFor(rig.Character);
            if (Event.current.type == EventType.Layout)
            {
                _slapKeys = TimelineAccess.SelectedSlaps(oci);
                var first = _slapKeys.Count > 0 ? _slapKeys[0].Value : null;
                // A key just selected in Timeline shows itself here.
                if (first != _slapKey && first != null)
                {
                    slaps.Hand = (Slap)first.value;
                    slaps.HandRight = first.parent.id == SlapLayer.RightId;
                    ForgetTyping();
                }
                _slapKey = first;
            }

            GUILayout.BeginHorizontal();
            if (Pick(!slaps.HandRight, "Left cheek")) slaps.HandRight = false;
            if (Pick(slaps.HandRight, "Right cheek")) slaps.HandRight = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            foreach (var a in Angles)
                if (Pick(Mathf.Abs(slaps.Hand.Around - a.Around) < 0.5f && Mathf.Abs(slaps.Hand.Up - a.Up) < 0.5f, a.Name, a.Hint)) { slaps.Hand.Around = a.Around; slaps.Hand.Up = a.Up; ForgetTyping(); }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            slaps.Hand.Around = Row("slA", "Around \u00b0", slaps.Hand.Around, -90f, 90f, "Where the hand comes from: 0 straight behind, 90 her outer side, -90 from between the cheeks.", "0");
            slaps.Hand.Up = Row("slU", "Upward \u00b0", slaps.Hand.Up, -90f, 90f, "90 swung straight up, 0 level, -90 straight down.", "0");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            slaps.Hand.Strength = Row("slS", "Strength", slaps.Hand.Strength, 0f, 2f, "Of this one slap.");
            if (GUILayout.Button("Test", GUILayout.Width(50f))) slaps.Test();
            Hint("Slaps her now, without a key.");
            GUI.enabled = TimelineAccess.Installed;
            if (GUILayout.Button("Add key", GUILayout.Width(66f)))
                _pending = () =>
                {
                    bool ok = TimelineAccess.AddSlap(TimelineAccess.OciFor(rig.Character), slaps.HandRight, slaps.Hand, out string why);
                    slaps.Forget();
                    Say(ok ? "Key written." : "No key was made: " + why, !ok);
                };
            Hint("Writes this slap at the playhead. The hand lands exactly at the key.");
            GUI.enabled = _slapKeys.Count > 0;
            if (GUILayout.Button("Change key", GUILayout.Width(84f)))
                foreach (var kv in _slapKeys) kv.Value.value = slaps.Hand;
            GUI.enabled = true;
            Hint("Puts these settings into the slap keys selected in Timeline.");
            GUILayout.EndHorizontal();

            Head("All her slaps");
            GUILayout.BeginHorizontal();
            slaps.Amount = Row("slM", "Amount", slaps.Amount, 0f, 2f);
            slaps.Spread = Row("slP", "Spread", slaps.Spread, 0f, 2f, "How much the other cheek, the thigh and the waist move along.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            slaps.Speed = Mathf.Max(0.1f, Row("slW", "Wobble", slaps.Speed, 2f, 8f, "Swings a second.", "0.0"));
            slaps.Settle = Row("slE", "Settle", slaps.Settle, 0.05f, 0.6f, "How soon the wobble dies.");
            GUILayout.EndHorizontal();

            int n = slaps.Count(0) + slaps.Count(1);
            bool bad = slaps.Changed;
            LiveRow.Text(slaps.Changed ? "Changed since the KKPE bake. Bake again to see it."
                : slaps.Count(0) + " left, " + slaps.Count(1) + " right" + (n > 0 && slaps.Baked ? ". KKPE plays them from the bake." : ""), bad ? Look.Warn : n > 0 ? Look.Good : Look.Dim);
        }

        // --- how she takes it ---

        private void DrawFeel(JiggleRig rig)
        {
            Head("Presets");
            Presets(JigglePresets.BuiltIn.Keys, JigglePresets.Names(), name => JigglePresets.Load(name, rig), JigglePresets.Delete, JigglePresets.Problem, name => JigglePresets.Save(name, rig),
                "Saves everything on this page, Parts and All her slaps under that name, for any scene.");

            Head("How she takes a hit");
            GUILayout.BeginHorizontal();
            rig.HitStrength = Row("hs", "Strength", rig.HitStrength, 0f, 2f, "All thrusts. Can be keyed in Timeline as 'Jiggle: hit strength'.");
            bool rhythm = Rhythm.RhythmRunner.Drives(rig.Character);
            GUI.enabled = !rhythm;
            rig.Rock = Row("hr", "Body rock", rig.Rock, 0f, 2f, rhythm ? "Off, because Rhythm already moves her body." : "Moves her hips, thighs and shoulders through her IK. Can be keyed. Not part of a KKPE bake.");
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            rig.Flesh = Row("hf", "Flesh", rig.Flesh, 0f, 2f, "The parts listed on the page Parts.");
            rig.Wave = Row("hw", "Wave", rig.Wave, 0f, 2f, "How far behind each other the parts go. 0 moves them together.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            rig.Rise = Row("hu", "Rise s", rig.Rise, 0.03f, 0.2f, "Seconds from the contact to the furthest point.", "0.000");
            rig.HitSpeed = Row("hz", "Wobble", rig.HitSpeed, 1f, 6f, "Swings a second.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            rig.Bounce = Row("hb", "Bounce", rig.Bounce, 0f, 1f, "0 comes back without swinging past.");
            rig.Settle = Row("hd", "Settle", rig.Settle, 0.05f, 0.6f, "How soon the wobble dies.");
            GUILayout.EndHorizontal();
        }

        private void DrawParts(JiggleRig rig)
        {
            if (rig.Hitting) Lines(rig, 1, () => rig.Targets.Where(t => t.Hit != null && t.Bone != null).Select(t => HitLine(rig, t)));
            else Lines(rig, 2, () => rig.Targets.Where(t => t.Bone != null).Select(t => OlderLine(rig, t)));
            PartButtons(JigglePlugin.MirrorValues);
            PartHead();
            var target = _part != null ? rig.TargetByBone(_part.Bone != null ? _part.Bone.name : "") : null;
            if (target != null && rig.Hitting && target.Hit != null) HitPanel(rig, target.Hit);
            else if (target != null && !rig.Hitting) OlderPanel(rig, target);
            if (rig.Hitting) PartList((int)Page.Parts, 40f, "How far it goes with the hit, in mm. Drag to change. Orange: it stays behind the hit instead.", JigglePlugin.MirrorValues);
            else PartList((int)Page.Parts, 2f, "Amount. Drag to change.", JigglePlugin.MirrorValues);
        }

        private static PartLine HitLine(JiggleRig rig, JiggleRig.Target t) => new PartLine
        {
            Name = t.Hit.Part, Bone = t.Bone,
            On = () => t.Hit.On, Turn = on => t.Hit.On = on,
            Main = () => t.Hit.Push, Set = v => t.Hit.Push = v,
            Live = () => t.Baked ? "baked" : t.Hit.Push.ToString("0") + " mm", Lively = () => false,
            Mirror = () => MirrorHit(rig, t.Hit),
        };

        private static PartLine OlderLine(JiggleRig rig, JiggleRig.Target t) => new PartLine
        {
            Name = t.Part, Bone = t.Bone,
            On = () => t.Enabled, Turn = on => t.Enabled = on,
            Main = () => t.Gain, Set = v => t.Gain = v,
            Live = () => t.Baked ? "baked" : t.Gain.ToString("0.00"), Lively = () => false,
            Mirror = () => MirrorFrom(rig, t),
        };

        private void HitPanel(JiggleRig rig, HitPart h)
        {
            var was = h.Copy();
            GUILayout.BeginHorizontal();
            h.Push = Row("pp", "Push mm", h.Push, 0f, 40f, "How far it goes with the hit. Below 0 it stays behind instead.", "0.0");
            h.Lift = Row("pl", "Lift", h.Lift, -1f, 1f, "Toward her head, as a share of the push.");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            h.Tilt = Row("pt", "Tilt \u00b0", h.Tilt, -30f, 30f, "Tips the part with the hit.", "0.0");
            h.Splay = Row("py", "Turn \u00b0", h.Splay, -30f, 30f, "Twists it about its own length, mirrored left and right.", "0.0");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            h.Squash = Row("pq", "Flatten %", h.Squash, 0f, 40f, "Flatter along the hit, wider across it.", "0");
            h.Delay = Row("pd", "Delay s", h.Delay, 0f, 0.3f, "Behind the contact, at Wave 1.", "0.000");
            GUILayout.EndHorizontal();
            if (JigglePlugin.MirrorValues.Value && (h.Push != was.Push || h.Lift != was.Lift || h.Tilt != was.Tilt || h.Splay != was.Splay || h.Squash != was.Squash || h.Delay != was.Delay)) MirrorHit(rig, h);
        }

        private static void MirrorHit(JiggleRig rig, HitPart h)
        {
            string other = h.Bone.Contains("_L") ? h.Bone.Replace("_L", "_R") : h.Bone.Replace("_R", "_L");
            var o = other != h.Bone ? rig.TargetByBone(other)?.Hit : null;
            if (o == null) return;
            o.On = h.On; o.Push = h.Push; o.Lift = h.Lift; o.Tilt = h.Tilt; o.Splay = h.Splay; o.Squash = h.Squash; o.Delay = h.Delay;
        }

        // --- bake ---

        private void DrawBake(JiggleRig rig, JiggleRunner runner)
        {
            var bake = JiggleBake.Instance;
            if (bake == null || !TimelineAccess.Installed)
            {
                GUILayout.Label("Timeline is not installed, so there is nothing to bake into.", Look.Warn);
                return;
            }

            if (rig.Undecided.Count > 0)
                Undecided(rig.Undecided.Count, () => { foreach (var b in rig.Undecided) BakeHub.Mark(b, ""); rig.Legacy = false; }, () => rig.Legacy = false);
            else if (rig.Legacy)
            {
                // KKPE takes and drops bones while the Timeline plays, so the row stays for every scene it can happen in.
                int held = rig.HeldCount;
                if (LiveRow.Text(held > 0 ? "KKPE still holds " + held + " of these bones without any keys." : "KKPE holds none of these bones.",
                        held > 0 ? Look.Warn : Look.Dim, 1, "Release", 80f, held > 0))
                    _pending = () => JiggleBake.Instance.ReleaseKkpe(rig);
            }

            int driven = rig.DrivenCount;
            BakeRows(bake, rig.BakedCount + " part(s) baked to KKPE" + (rig.Hitting ? "" : ", " + driven + " on Jiggle curves"), rig.BakedCount + driven > 0,
                "Jiggle", "Squish", "The plugin's own curves, for the old drives only. Hits and slaps play the same every time without a bake.",
                "The finished bones, slaps included; plays without this plugin. Body rock, neck and head stay live: for playing it without the plugin set Body rock to 0 first.",
                runner.Rigs.Count,
                all => bake.Begin(all ? runner.Rigs.ToList() : new List<JiggleRig> { rig }),
                all => bake.ClearBaked(all ? runner.Rigs.ToList() : new List<JiggleRig> { rig }));
        }

        // --- the drives from before hits, for the scenes made with them ---

        private void DrawModes(JiggleRig rig)
        {
            var drive = rig.Drive;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Old drive", Look.Name, GUILayout.Width(66f), GUILayout.Height(21f));
            foreach (var mode in new[] { JiggleDrive.Mode.Motion, JiggleDrive.Mode.Impact, JiggleDrive.Mode.Both, JiggleDrive.Mode.Hits })
            {
                string label = mode == JiggleDrive.Mode.Hits ? "Switch to Hits" : mode == JiggleDrive.Mode.Motion ? "Own motion" : mode == JiggleDrive.Mode.Impact ? "Contacts" : "Both";
                if (Pick(drive.DriveMode == mode, label, mode == JiggleDrive.Mode.Hits ? "The new way. Saved like that, this scene no longer shows the old drives."
                        : "This scene was made with one of the older drives. New characters don't get them."))
                    _pending = () =>
                    {
                        drive.DriveMode = mode;
                        if (mode == JiggleDrive.Mode.Hits && rig.Sources.Count == 0) JiggleRunner.FollowNearest(rig);
                    };
            }
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// Where the energy comes from: the driver's motion, or contacts read out of a curve.
        /// </summary>
        private void DrawDrive(JiggleRig rig)
        {
            var drive = rig.Drive;

            GUILayout.BeginHorizontal();
            rig.Smoothing = Row("smooth", "Smoothing", rig.Smoothing, 0f, 0.2f, "Too little reads as twitching: keyed motion changes speed abruptly at every key.", "0.000");
            rig.FollowMotion = Row("follow", "By speed", rig.FollowMotion, 0f, 1f, "Slow movement gives a softer answer than fast. 0 = both the same.");
            GUILayout.EndHorizontal();

            if (drive.DriveMode == JiggleDrive.Mode.Motion) return;

            GUILayout.BeginHorizontal();
            GUILayout.Label("Reference", GUILayout.Width(72));
            GUILayout.Label(string.IsNullOrEmpty(drive.ReferenceLabel)
                ? "none chosen" : drive.ReferenceLabel,
                string.IsNullOrEmpty(drive.ReferenceLabel) ? Look.Warn : Look.Good);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Use Timeline selection", GUILayout.Width(170)))
                UseTimelineSelection(drive);
            GUILayout.EndHorizontal();

            if (!TimelineAccess.Installed)
            {
                GUILayout.Label("    Timeline is not installed.", Look.Warn);
                return;
            }

            // Position curves with enough keyframes to have a stroke in them.
            var usable = TimelineAccess.ListInterpolables()
                .Where(i => i.IsVector && i.KeyframeCount >= 2).ToList();

            if (usable.Count > 0)
            {
                _refScroll = GUILayout.BeginScrollView(_refScroll, GUILayout.Height(70));
                foreach (var i in usable)
                {
                    int key = i.Interpolable.GetHashCode();
                    bool sel = key == drive.ReferenceKey;
                    bool now = GUILayout.Toggle(sel, $"  {i.Label}   ({i.KeyframeCount} kf)");
                    if (now && !sel)
                    {
                        var picked = i.Interpolable;
                        _pending = () => drive.SetReference(picked);
                    }
                }
                GUILayout.EndScrollView();
            }

            // Apex chosen from the curve's own keyframes, never typed: keyframe times carry many
            // decimals and rounding one moves the contact off the beat.
            var chosen = usable.FirstOrDefault(i => i.Interpolable.GetHashCode() == drive.ReferenceKey);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Impact key", GUILayout.Width(72));
            if (chosen != null)
            {
                var times = chosen.Interpolable.keyframes.Keys.ToList();
                int idx = times.FindIndex(t => Mathf.Abs(t - drive.ApexTime) < 0.0001f);
                if (idx < 0) idx = 0;

                if (GUILayout.Button("<", GUILayout.Width(26)) && idx > 0)
                    drive.ApexTime = times[idx - 1];
                GUILayout.Label($"{drive.ApexTime:0.####}s  ({idx + 1}/{times.Count})",
                    GUILayout.Width(130));
                if (GUILayout.Button(">", GUILayout.Width(26)) && idx < times.Count - 1)
                    drive.ApexTime = times[idx + 1];
            }
            else GUILayout.Label("pick a reference first", Look.Dim);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            drive.MinPushIn = Row("pushIn", "Push in", drive.MinPushIn, 0.1f, 1f, "How much of the stroke has to go in to count as a contact.");
            drive.MinPullOut = Row("pullOut", "Pull out", drive.MinPullOut, 0f, 0.9f, "How far it has to come back before the next one counts.");
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            drive.ImpulseStrength = Row("impulse", "Strength", drive.ImpulseStrength, 0f, 4f);
            drive.Offset = Row("dOffset", "Timing s", drive.Offset, -0.3f, 0.3f, null, "0.000");
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Find impacts", GUILayout.Width(110))) drive.Detect();
            if (GUILayout.Button("Reacquire", GUILayout.Width(90)))
            {
                if (drive.Reacquire(out string why))
                    JigglePlugin.Log.LogInfo(
                        $"Jiggle drive reacquired '{drive.ReferenceLabel}' " +
                        $"({drive.Contacts.Count} impacts).");
                else
                    drive.Note = "Could not reacquire: " + why;
            }
            LiveRow.Text(
                drive.Contacts.Count > 0
                    ? $"  {drive.Contacts.Count} impacts · {rig.ImpactCount} fired"
                    : "  " + drive.Note,
                drive.Contacts.Count > 0 ? Look.Good : Look.Dim);
            GUILayout.EndHorizontal();
        }

        private void UseTimelineSelection(JiggleDrive drive)
        {
            var sel = TimelineAccess.GetSelection();
            if (sel.Interpolable == null) return;

            bool isVector = sel.Interpolable.keyframes != null &&
                            sel.Interpolable.keyframes.Count > 1 &&
                            sel.Interpolable.keyframes.Values.First()?.value is Vector3;
            if (!isVector) return;

            drive.SetReference(sel.Interpolable);
            if (sel.Time.HasValue) drive.ApexTime = sel.Time.Value;

            drive.Detect();
        }

        /// <summary>
        /// Applies a part's values to its opposite number.
        ///
        /// Paired by the bone's _L / _R suffix rather than by the display name: the names have
        /// their own conventions - "Thigh L 2", "Shoulder L 2" - whereas every paired bone in the
        /// table ends in _L or _R without exception, so the suffix is the one thing that can be
        /// relied on. Parts with no suffix, like the waist or the head, simply have no partner.
        /// </summary>
        private static void MirrorFrom(JiggleRig rig, JiggleRig.Target source)
        {
            var name = source.Bone != null ? source.Bone.name : null;
            if (string.IsNullOrEmpty(name)) return;

            string partnerName;
            if (name.EndsWith("_L")) partnerName = name.Substring(0, name.Length - 2) + "_R";
            else if (name.EndsWith("_R")) partnerName = name.Substring(0, name.Length - 2) + "_L";
            else return;

            foreach (var other in rig.Targets)
            {
                if (other == source || other.Bone == null || other.Bone.name != partnerName) continue;

                other.Enabled = source.Enabled;
                other.Gain = source.Gain;
                other.Frequency = source.Frequency;
                other.Damping = source.Damping;
                other.Squash = source.Squash;
                other.Twist = source.Twist;
                return;
            }
        }

        private void OlderPanel(JiggleRig rig, JiggleRig.Target t)
        {
            float gain = t.Gain, wobble = t.Frequency, settle = t.Damping, squash = t.Squash, lean = t.Twist;
            GUILayout.BeginHorizontal();
            t.Gain = Row("pg", "Amount", t.Gain, 0f, 2f);
            t.Frequency = Row("pf", "Wobble", t.Frequency, 0.5f, 12f, "Swings a second. Below the thrusts' own rate it just moves with the body, far above it buzzes.", "0.0");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            t.Damping = Row("pd", "Settle", t.Damping, 0.05f, 1f, "How soon the wobble dies.");
            t.Squash = Row("ps", "Squash", t.Squash, 0f, 1f, "How much it changes shape.");
            GUILayout.EndHorizontal();
            t.Twist = Row("pt", "Lean", t.Twist, 0f, 1f, "Tilts into the motion.");
            if (JigglePlugin.MirrorValues.Value && (gain != t.Gain || wobble != t.Frequency || settle != t.Damping || squash != t.Squash || lean != t.Twist)) MirrorFrom(rig, t);
        }
    }
}
