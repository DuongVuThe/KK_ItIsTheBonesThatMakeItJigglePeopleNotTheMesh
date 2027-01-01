// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BakeShared;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// Drives every rig, at the last possible moment in the frame.
    ///
    /// After every LateUpdate (see DrawPass), not in one of its own. Node constraints, hand-authored
    /// bone curves and the IK solve all write there, and whichever of them runs last wins - so a
    /// jiggle applied among them is silently overwritten on some frames and not others.
    ///
    /// The simulation itself runs on a fixed step from Timeline's clock when Timeline is playing,
    /// so a recording reproduces what was approved in the viewport - video export renders off wall
    /// clock, which we measured while building the audio recorder.
    /// </summary>
    internal class JiggleRunner : MonoBehaviour
    {
        internal static JiggleRunner Instance;

        internal readonly List<JiggleRig> Rigs = new List<JiggleRig>();

        public bool Enabled = true;

        /// <summary>Scales every rig at once, for dialling the whole effect in or out.</summary>
        public float MasterScale = 1f;

        /// <summary>Largest step the springs may take. Smaller is fine, larger is not.</summary>
        private const float FixedStep = 1f / 60f;
        private float _lastTimelineTime = -1f;
        private Step _step;

        internal static void Create()
        {
            if (Instance != null) return;
            var go = new GameObject("JiggleRunner");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<JiggleRunner>();
        }

        private void OnEnable()
        {
            DrawPass.Add(_step ?? (_step = new Step { Runner = this }));
        }

        private void OnDisable()
        {
            if (_step != null) DrawPass.Remove(_step);
            foreach (var rig in Rigs) { rig.Unapply(); rig.Release(); }
        }

        /// <summary>
        /// On while the cameras draw and off again right after, so nothing at the end of the frame or in the next one
        /// takes our offsets for the body's own pose (KKABMX kept them for good after a character change).
        /// </summary>
        private class Step : DrawPass.Step
        {
            public JiggleRunner Runner;
            public override int Order => 20;
            public override void NewFrame() => Runner.NewFrame();
            public override void On() { foreach (var rig in Runner.Rigs) rig.Apply(); }
            public override void Off() { foreach (var rig in Runner.Rigs) rig.Unapply(); }
        }

        private void NewFrame()
        {
            if (Rigs.Count == 0) return;
            // Not gated on Enabled: baked curves play whether the solver runs or not.
            Advance();
            foreach (var rig in Rigs)
            {
                rig.ResolveDriven(MasterScale);
                if (rig.Hitting) rig.Hits(MasterScale, Enabled);
                rig.Slaps.Work(Enabled && rig.Enabled ? MasterScale * rig.Scale : 0f);
                rig.EnsureSkins();
            }
        }

        /// <summary>
        /// Studio is about to put another character on this one: the rig comes off its bones now and is built again
        /// on the new body a few frames later with the same settings.
        /// </summary>
        internal void BeforeChange(ChaControl character)
        {
            var rig = Rigs.FirstOrDefault(r => r.Character == character);
            if (rig == null) return;
            var names = rig.BoneNames();
            Remove(rig);
            StartCoroutine(AfterChange(character, rig, names));
        }

        private System.Collections.IEnumerator AfterChange(ChaControl character, JiggleRig old, List<string> names)
        {
            for (int i = 0; i < 3; i++) yield return null;
            if (character == null || Rigs.Any(r => r.Character == character)) yield break;
            var rig = Add(character);
            if (rig != null) rig.CopySettings(old, names);
        }

        private void Advance()
        {
            float delta = StepDelta();
            if (delta <= 0f) return;

            // Impacts are checked against playback time, not the fixed step, so they land on the
            // frame the animation actually reaches them rather than being quantised to the solver.
            if (Enabled && TimelineClock.IsPlaying)
            {
                float playback = TimelineClock.PlaybackTime;
                foreach (var rig in Rigs)
                {
                    if (rig.Drive.DriveMode == JiggleDrive.Mode.Motion || rig.Hitting) continue;
                    if (rig.Drive.Crossed(playback, out int hits)) rig.Impulse(hits);
                }
            }

            // Every frame's time is spent, in steps no larger than FixedStep.
            //
            // The old accumulator did neither. It clamped to four steps, so any frame longer than
            // 66ms silently threw time away and the springs fell behind the animation - and below
            // 60fps of capture that is every single frame. Above 60fps it had the opposite fault:
            // most frames accumulated less than one step, so the springs held their value for two
            // or three frames at a time and the motion came out visibly stepped. Both read as
            // skipping, and which one you get depends on the export's capture rate, which is why
            // it seemed to happen only sometimes.
            //
            // Deriving the substep from delta alone also keeps an export reproducible: the same
            // Timeline delta always produces the same integration, whatever the machine was doing.
            delta = Mathf.Min(delta, 0.25f);
            int steps = Mathf.Clamp(Mathf.CeilToInt(delta / FixedStep), 1, 16);
            float step = delta / steps;

            for (int i = 0; i < steps; i++)
                foreach (var rig in Rigs) rig.Step(step, MasterScale, Enabled);
        }

        private float StepDelta()
        {
            if (TimelineClock.IsPlaying)
            {
                float now = TimelineClock.PlaybackTime;
                float previous = _lastTimelineTime;
                _lastTimelineTime = now;

                // First frame of playback: the wall clock was driving until now, so one more
                // frame of it keeps the motion measured across the hand-over.
                if (previous < 0f) return Time.deltaTime;

                // Looped or scrubbed backwards. Deliberately NOT a reset: resetting zeroes every
                // spring, so at the seam of a looping animation the jiggle collapsed and rebuilt
                // over the following second - which is the skip seen when exporting a loop. A loop
                // wrap spends the frame it really played (see TimelineClock.Elapsed), so the
                // springs carry straight across; only a scrub backwards spends nothing.
                float delta = TimelineClock.Elapsed(previous, now);
                return delta < 0f ? 0f : delta;
            }

            _lastTimelineTime = -1f;
            return Time.deltaTime;
        }

        public void ResetAll()
        {
            foreach (var rig in Rigs) rig.Reset();
        }

        public JiggleRig Add(ChaControl character)
        {
            if (character == null) return null;

            var existing = Rigs.FirstOrDefault(r => r.Character == character);
            if (existing != null) return existing;

            var rig = JiggleRig.Build(character);
            if (rig == null || !rig.Valid)
            {
                JigglePlugin.Log.LogWarning(
                    $"Could not build a jiggle rig for '{(character != null ? character.name : "?")}' — " +
                    (rig != null && rig.Driver == null
                        ? "no " + JiggleBones.DriverBone + " bone found."
                        : "no known jiggle bones found."));
                return null;
            }

            Rigs.Add(rig);
            FollowNearest(rig);
            JigglePlugin.Log.LogInfo(
                $"Jiggle rig for '{rig.Name}': {rig.Targets.Count} bone(s), driver " +
                JiggleBones.DriverBone + ".");
            return rig;
        }

        /// <summary>Adds the hips of the nearest other character as something that hits this one.</summary>
        public static bool FollowNearest(JiggleRig rig)
        {
            var other = HitSource.NearestCharacter(rig.Character, out _);
            if (other == null) return false;
            var source = HitSource.FromObject(other);
            if (!rig.Sources.Exists(s => !s.IsRow && s.ObjectKey == source.ObjectKey && s.Bone == source.Bone)) rig.Sources.Add(source);
            return true;
        }

        public void Remove(JiggleRig rig)
        {
            if (rig == null) return;
            rig.Unapply();
            rig.Release();
            Rigs.Remove(rig);
        }

        public void RemoveAll()
        {
            foreach (var rig in Rigs.ToList()) { rig.Unapply(); rig.Release(); }
            Rigs.Clear();
        }

        private float _kkpeCheckedAt = -99f;

        private void Update()
        {
            foreach (var rig in Rigs) rig.Unapply();
            for (int i = Rigs.Count - 1; i >= 0; i--)
                if (Rigs[i].Character == null) { Rigs[i].Release(); Rigs.RemoveAt(i); }

            // Often enough for anyone, and it keeps the reflection off the frame budget.
            if (Time.unscaledTime - _kkpeCheckedAt < 0.25f) return;
            _kkpeCheckedAt = Time.unscaledTime;
            foreach (var rig in Rigs)
            {
                var oci = TimelineAccess.OciFor(rig.Character);
                rig.FollowIk(oci as Studio.OCIChar);
                rig.MarkKkpeHeld(oci);
                rig.Slaps.WatchBake();
                if (rig.Legacy) rig.Undecided = BakeHub.Undecided(oci, rig.Targets.Select(t => t.Bone));
                else rig.Undecided.Clear();
            }
        }
    }
}
