// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BakeShared;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// Drives every rig, with the same timing discipline the other plugins arrived at the hard way.
    ///
    /// Offsets go on after everything else has written the pose and come off once the cameras have
    /// drawn (see DrawPass). After, because node constraints, the IK solve and every other plugin
    /// write during LateUpdate, and whichever runs last wins; off, so that everything else reads the
    /// clean animated pose and cannot be dragged into a feedback loop by what this plugin did.
    ///
    /// One thing differs from the jiggle plugin, and it matters here: sag is a POSE, not a
    /// transient. The simulation is stepped even when Timeline is not playing, because a character
    /// standing still should still hang under her own weight - and if the sim only ran during
    /// playback, scrubbing to a frame would show an un-sagged body that then settled while you
    /// watched.
    /// </summary>
    internal class SquishRunner : MonoBehaviour
    {
        internal static SquishRunner Instance;

        internal readonly List<SquishRig> Rigs = new List<SquishRig>();

        public bool Enabled = true;

        /// <summary>
        /// Largest step the settle may take. Smaller is fine, larger is not.
        ///
        /// Halved from a 60Hz step when the masters arrived: Freq x can push a part to 8Hz, and a
        /// semi-implicit spring integrated at omega*dt near 1 grows instead of settling. At 120Hz
        /// the worst case sits comfortably inside stability, and the extra pass costs nothing
        /// measurable for a few dozen bones.
        /// </summary>
        private const float MaxStep = 1f / 120f;

        private float _lastTimelineTime = -1f;
        private Step _step;
        private float _nextLook;

        internal static void Create()
        {
            if (Instance != null) return;
            var go = new GameObject("SquishRunner");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<SquishRunner>();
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
        /// Removes last frame's offsets before anything else can see them.
        ///
        /// Not housekeeping. Leaving them on through LateUpdate is what let an earlier plugin feed
        /// its own output back into its input, and the same trap is here: the sag moves the bone,
        /// a constraint reads the bone, and next frame the sag is measured against a pose it
        /// created itself.
        /// </summary>
        private void Update()
        {
            foreach (var rig in Rigs) rig.Unapply();

            for (int i = Rigs.Count - 1; i >= 0; i--)
                if (Rigs[i].Character == null) { Rigs[i].Release(); Rigs.RemoveAt(i); }

            if (Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.5f;
            foreach (var rig in Rigs)
                if (rig.Legacy) rig.Undecided = BakeHub.Undecided(SquishTimelineAccess.OciFor(rig.Character), rig.MovedBones());
                else rig.Undecided.Clear();
        }

        /// <summary>For tests: the offsets stay on from the first camera's culling to the next Update.</summary>
        internal static bool OnUntilUpdate;

        /// <summary>
        /// On while the cameras draw (see DrawPass), off again as soon as they have. Left on until the next Update,
        /// everything that reads bones at the end of the frame took the sag for the body's own pose: after a character
        /// change in Studio (KKABMX takes its baseline then) the new body kept the old sag, 40-70 mm on the
        /// breasts, and kept it after Squish was taken off.
        /// </summary>
        private class Step : DrawPass.Step
        {
            public SquishRunner Runner;
            public override int Order => 30;
            public override void NewFrame() => Runner.NewFrame();
            public override void On() { foreach (var rig in Runner.Rigs) rig.Apply(); }
            public override void Off() { if (!OnUntilUpdate) foreach (var rig in Runner.Rigs) rig.Unapply(); }
        }

        private void NewFrame()
        {
            if (Rigs.Count == 0) return;
            foreach (var rig in Rigs) rig.Unapply();

            // Not gated on Enabled. Baked curves are applied whether the simulation is running or
            // not, so switching the plugin off leaves the recorded take playing rather than
            // silently discarding it.
            Advance();
            foreach (var rig in Rigs) rig.ResolveDriven();
        }

        /// <summary>
        /// Studio is about to put another character on this one (OCIChar.ChangeChara): the rig comes off its bones now
        /// and is built again on the new body a few frames later with the same settings.
        /// </summary>
        internal void BeforeChange(ChaControl character)
        {
            var rig = Rigs.FirstOrDefault(r => r.Character == character);
            if (rig == null) return;
            var names = rig.BoneNames();
            rig.Unapply();
            rig.Release();
            Rigs.Remove(rig);
            StartCoroutine(AfterChange(character, rig, names));
        }

        private System.Collections.IEnumerator AfterChange(ChaControl character, SquishRig old, List<string> names)
        {
            for (int i = 0; i < 3; i++) yield return null;
            if (character == null || Rigs.Any(r => r.Character == character)) yield break;
            var rig = Add(character);
            if (rig == null) yield break;
            rig.CopySettings(old, names);
            SquishPlugin.Log.LogInfo("Squish rig built again for '" + rig.Name + "' after a character change.");
        }

                private void Advance()
        {
            float delta = StepDelta();
            if (delta <= 0f) return;

            // Every frame's time is spent, in steps no larger than MaxStep. An accumulator that
            // clamped instead would silently drop time below 60fps and hold the settle still
            // above it.
            delta = Mathf.Min(delta, 0.25f);

            // Measured once with the whole frame's delta, before any substepping. A bone moves
            // once per frame; sampling it n times inside the loop reads one real step and n-1
            // stationary ones.
            foreach (var rig in Rigs) rig.Measure(delta, Enabled);

            int steps = Mathf.Clamp(Mathf.CeilToInt(delta / MaxStep), 1, 24);
            float step = delta / steps;

            for (int i = 0; i < steps; i++)
                foreach (var rig in Rigs) rig.Step(step, Enabled);
        }

        /// <summary>
        /// Timeline's clock while it plays, wall clock otherwise.
        ///
        /// Following Timeline during playback is what makes an export reproduce what was approved
        /// in the viewport, since a video export renders off wall clock at whatever rate the
        /// machine manages.
        /// </summary>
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

                // A loop wrap spends the frame it really played (see TimelineClock.Elapsed) and
                // is deliberately not a reset: the pose on both sides of a loop is the same, so
                // the sag carries straight across. Only a scrub backwards spends nothing.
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

        public SquishRig Add(ChaControl character)
        {
            if (character == null) return null;

            var existing = Rigs.FirstOrDefault(r => r.Character == character);
            if (existing != null) return existing;

            var rig = SquishRig.Build(character);
            if (rig == null || !rig.Valid)
            {
                SquishPlugin.Log.LogWarning(
                    "Could not build a squish rig for '" +
                    (character != null ? character.name : "?") + "' - no known bones found.");
                return null;
            }

            Rigs.Add(rig);
            SquishPlugin.Log.LogInfo(
                "Squish rig for '" + rig.Name + "': " + rig.Targets.Count + " part(s), " +
                rig.Targets.FindAll(t => t.Enabled).Count + " on by default.");
            return rig;
        }

        public void Remove(SquishRig rig)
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
    }
}
