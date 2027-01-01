// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BakeShared;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// One character's soft parts, hanging under gravity.
    ///
    /// The whole model is one line of physics: flesh does not feel gravity, it feels gravity MINUS
    /// the acceleration of whatever is carrying it.
    ///
    ///     effective = gravity - bodyAcceleration
    ///
    /// Everything else falls out of that, which is why it is worth stating plainly. Standing still,
    /// the acceleration term is zero and every part settles into a steady sag whose direction
    /// depends only on how the character is oriented - lie her down and the sag turns with her,
    /// which is the thing that reads as weight and which a purely reactive wobble can never do.
    /// Move the body and the acceleration term deflects that sag, which is the wobble, arriving as
    /// a consequence rather than as a second system bolted on. Drop the body and the two cancel
    /// exactly, and the flesh floats - correctly, and without a line of code that knows what
    /// falling is.
    ///
    /// The sag is followed with a critically damped approach rather than a spring. A spring would
    /// overshoot and ring, which is the jiggle plugin's job and a different look; a mass settling
    /// into its own weight should arrive and stop. The two plugins are meant to run together, one
    /// supplying the pose and the other the ring.
    /// </summary>
    internal class SquishRig
    {
        internal class Target
        {
            public Transform Bone;
            public string Part;

            public bool Enabled;
            public float Weight;
            public float Spread;
            public float Frequency;
            public float Damping;

            /// <summary>How far this part tilts as it wobbles. Zero means it never rotates.</summary>
            public float Lean;

            /// <summary>Scale may only shrink. Set from the table for the eyes; see SpreadFor.</summary>
            public bool Contract;

            /// <summary>Multiplies the rig's Movement bar for this part alone.</summary>
            public float Sensitivity;

            /// <summary>Neighbours whose sag this part rides on. See SquishBones.Preset.Follow.</summary>
            public Target[] Anchors;

            /// <summary>Ceiling on this part's own sag, metres; 0 for the rig's. See Limit.</summary>
            public float Slack;

            /// <summary>Where the sag currently is, in the bone's parent space.</summary>
            public Vector3 Sag;

            /// <summary>
            /// Where the sag WANTS to be - the steady hang, in the same parent space.
            ///
            /// Stored rather than left as a local inside Step because the rotation channel is
            /// measured against it: Sag alone is non-zero at rest, so leaning by Sag would tilt
            /// every driven bone permanently. Sag minus this is zero when the part has settled and
            /// non-zero exactly while it is still moving, which is what rotation should answer.
            ///
            /// Refreshed once a frame in Measure rather than in Step, because Step does not run at
            /// all for a part a Timeline curve is driving - and a baked part leaning against a
            /// rest point from several seconds ago is a slow, baffling drift rather than an
            /// obvious bug.
            /// </summary>
            public Vector3 Want;

            /// <summary>The spring's velocity. What makes it overshoot rather than slide.</summary>
            public Vector3 SagVelocity;

            // Each part measures its OWN motion. A single driver bone was the original design and
            // it cannot express what actually happens: an arm swinging sideways and a leg dropping
            // vertically are different accelerations in different directions, and reading both off
            // the hips gives every part the same drive vector scaled by a weight. Tracked here, the
            // arm answers the arm and the leg answers the leg.
            public Vector3 LastPosition;
            public Vector3 SmoothVelocity;
            public Vector3 Acceleration;
            public bool Primed;

            // A short history of the motion drive, so it can be read back from a moment ago.
            // A ring rather than a filter: see SampleDelayed.
            public Vector3[] DriveValue;
            public float[] DriveTime;
            public int DriveHead;
            public int DriveCount;
            public float DriveClock;

            /// <summary>The drive actually used this frame, after the delay.</summary>
            public Vector3 Drive;

            /// <summary>
            /// The frame a Timeline curve last wrote this part's Sag.
            ///
            /// A stamp rather than a flag, so nothing has to clear it: playback stopping or the
            /// keyframes being deleted simply stops refreshing it, and the part is back under the
            /// simulation on the next frame with no state left behind.
            /// </summary>
            public int DrivenFrame = -1;

            /// <summary>This part's own pull, in g. Shown in the window.</summary>
            public float Pull;

            /// <summary>In a KKPE bake, which already holds this part's sag: nothing is added on top.</summary>
            public bool Baked;

            public Vector3 Offset;
            public Vector3 Applied;
            public Vector3 AppliedScale;
            public Quaternion AppliedRotation = Quaternion.identity;
        }

        public ChaControl Character { get; private set; }

        /// <summary>
        /// The settings of another rig on this one, by bone name for the parts (a character changed in Studio: the rig is
        /// built again on the new body with what the user had set, nothing clamped).
        /// </summary>
        public void CopySettings(SquishRig from, List<string> fromNames)
        {
            Enabled = from.Enabled; Amount = from.Amount; Motion = from.Motion; GravityScale = from.GravityScale;
            Trail = from.Trail; Delay = from.Delay; FrequencyScale = from.FrequencyScale; DampingScale = from.DampingScale;
            MaxSag = from.MaxSag; Bounce = from.Bounce; Legacy = from.Legacy;
            foreach (var t in Targets)
            {
                if (t.Bone == null) continue;
                int k = fromNames.IndexOf(t.Bone.name);
                if (k < 0 || k >= from.Targets.Count) continue;
                var o = from.Targets[k];
                t.Enabled = o.Enabled; t.Weight = o.Weight; t.Spread = o.Spread; t.Frequency = o.Frequency; t.Damping = o.Damping;
                t.Lean = o.Lean; t.Contract = o.Contract; t.Sensitivity = o.Sensitivity; t.Slack = o.Slack;
            }
        }
        public string Name { get; private set; }

        public readonly List<Target> Targets = new List<Target>();

        public bool Enabled = true;

        /// <summary>From a scene saved before bakes were remembered; see BakeHub.Undecided.</summary>
        public bool Legacy;
        public List<Transform> Undecided = new List<Transform>();

        /// <summary>Scales every part at once.</summary>
        public float Amount = 1f;

        /// <summary>
        /// How much the body's own acceleration counts against gravity, 0 to 1.
        ///
        /// At 1 this is the honest physics above. Below that the flesh behaves as though it were
        /// more firmly attached than it is, which is occasionally what a shot wants: the standing
        /// sag stays and the movement stops adding to it.
        /// </summary>
        public float Motion = 1f;

        /// <summary>Gravity's strength relative to Unity's, so a scene can exaggerate it.</summary>
        public float GravityScale = 1f;

        /// <summary>
        /// How much the flesh drags behind the bone while it travels, 0 to 1.
        ///
        /// Acceleration alone cannot answer slow movement, and that is a property of the physics
        /// rather than of the tuning: move a part gently and there is almost no inertial force to
        /// find, so an acceleration-driven model correctly reports nothing and correctly looks
        /// dead. What actually reads as softness at walking speed is not inertia but LAG - the
        /// flesh trailing the bone the whole time it is moving, and catching up when it stops.
        ///
        /// That is viscous drag, and it is proportional to velocity rather than to its derivative,
        /// so it is present at any speed however gentle. Folded into the same effective-gravity
        /// vector as everything else, which keeps one expression driving the spring: gravity, plus
        /// what the movement is doing, whether that movement is a jolt or a slow slide.
        /// </summary>
        public float Trail = 0.6f;

        /// <summary>Drag at full Trail, in 1/s. One metre per second reads as this many m/s².</summary>
        private const float TrailRate = 20f;

        /// <summary>
        /// How long the flesh keeps believing the old direction, in seconds.
        ///
        /// Drag on its own answers velocity the instant it changes, so when the bone reverses the
        /// equilibrium reverses with it and the flesh merely gets tugged the other way. Real soft
        /// tissue is still travelling the old way when that happens, and only turns once the body
        /// has already committed - which is where the wobble comes from, not from the drag itself.
        ///
        /// Read back from a ring buffer rather than produced by another low-pass filter, and the
        /// difference matters: a filter delays a signal by attenuating it, so buying enough lag to
        /// see costs most of the amplitude that made it visible. A ring gives pure phase - the
        /// drive from N milliseconds ago at full strength - so the delay and the strength stay
        /// independent knobs instead of fighting each other.
        /// </summary>
        public float Delay = 0.1f;

        /// <summary>Frames of drive kept. Roughly 1.5s at 60fps, which bounds Delay.</summary>
        private const int History = 96;

        /// <summary>
        /// Masters over the per-part table.
        ///
        /// The table is a set of RELATIONSHIPS - a breast is looser than a forearm, a belly slower
        /// than a cheek - and those are worth keeping while the overall character changes. Scaling
        /// the whole column keeps every part in proportion to every other, which is the difference
        /// between making a body softer and making it inconsistent.
        /// </summary>
        public float FrequencyScale = 1f;

        /// <summary>Scales every part's damping. Below 1 is looser and rings longer.</summary>
        public float DampingScale = 1f;

        /// <summary>Above this the integrator stops being stable at plausible frame rates.</summary>
        private const float MaxFrequency = 8f;

        /// <summary>Ceiling per part, in metres. Approached smoothly, never clipped.</summary>
        public float MaxSag = 0.07f;

        /// <summary>
        /// How springy the settle is, 0 to 1.
        ///
        /// At 0 every part is critically damped: it arrives at its hang and stops, which is the
        /// pose with no wobble at all. At 1 each part uses its own damping ratio from the table
        /// and overshoots, which is what reads as flesh being thrown around when the body moves.
        /// </summary>
        public float Bounce = 0.9f;

        // --- live, for the window ---
        public Vector3 Effective;
        public float Tilt;
        public float Speed;

        public bool Valid => Targets.Count > 0;


        /// <summary>Number of renderers forced to re-skin. For the diagnostics.</summary>
        public int SkinCount => _skin.Count;

        public static SquishRig Build(ChaControl character)
        {
            if (character == null) return null;

            var rig = new SquishRig
            {
                Character = character,
                Name = character.fileParam != null && !string.IsNullOrEmpty(character.fileParam.fullname)
                    ? character.fileParam.fullname
                    : character.name,
            };

            var bones = new Dictionary<string, Transform>();
            foreach (var t in character.GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(t.name)) bones[t.name] = t;

            foreach (var preset in SquishBones.Table)
            {
                if (!bones.TryGetValue(preset.Bone, out var bone) || bone == null) continue;

                rig.Targets.Add(new Target
                {
                    Bone = bone,
                    Part = preset.Part,
                    Enabled = preset.DefaultOn,
                    Weight = preset.Weight,
                    Spread = preset.Spread,
                    Frequency = preset.Frequency,
                    Damping = preset.Damping,
                    Sensitivity = preset.Sensitivity,
                    Lean = preset.Lean,
                    Contract = preset.Contract,
                    Slack = preset.Slack,
                });
            }

            // Anchors second, once every target exists. A neighbour whose bone is missing on
            // this body is simply left out rather than failing the follower.
            foreach (var preset in SquishBones.Table)
            {
                if (preset.Follow == null || preset.Follow.Length == 0) continue;
                var follower = rig.Targets.Find(t => t.Bone != null && t.Bone.name == preset.Bone);
                if (follower == null) continue;

                var anchors = new List<Target>();
                foreach (var name in preset.Follow)
                {
                    var anchor = rig.Targets.Find(t => t.Bone != null && t.Bone.name == name);
                    if (anchor != null && anchor != follower) anchors.Add(anchor);
                }
                if (anchors.Count > 0) follower.Anchors = anchors.ToArray();
            }

            return rig;
        }

        private readonly SkinHook _skin = new SkinHook();
        private readonly List<Transform> _moved = new List<Transform>();

        /// <summary>
        /// The bones this rig moves now. A follower moves whenever one of its anchors is on, even when it is
        /// switched off itself.
        /// </summary>
        public List<Transform> MovedBones()
        {
            var list = new List<Transform>();
            foreach (var t in Targets)
                if (t.Bone != null && (t.Enabled || AnyAnchorOn(t))) list.Add(t.Bone);
            return list;
        }

        /// <summary>Lets go of the renderers, when the rig goes away.</summary>
        public void Release() => _skin.Release();

        /// <summary>
        /// Checked every frame rather than signalled: a part can be switched on from the window, a scene load or
        /// the mirroring, and a hook that depends on each of those calling it is one that gets missed.
        /// </summary>
        private void EnsureSkins()
        {
            _moved.Clear();
            foreach (var t in Targets)
            {
                t.Baked = BakeHub.IsBaked(t.Bone);
                if (t.Bone != null && !t.Baked && (t.Enabled || AnyAnchorOn(t))) _moved.Add(t.Bone);
            }
            _skin.Tick(Character, _moved);
        }

        /// <summary>One part by bone name, for the Timeline curves.</summary>
        public Target TargetByBone(string bone)
        {
            foreach (var t in Targets)
                if (t.Bone != null && t.Bone.name == bone) return t;
            return null;
        }

        /// <summary>How many parts are being driven by a baked curve right now.</summary>
        public int DrivenCount
        {
            get
            {
                int n = 0;
                foreach (var t in Targets)
                    if (t.Enabled && t.DrivenFrame == Time.frameCount) n++;
                return n;
            }
        }

        /// <summary>How many parts a KKPE bake plays.</summary>
        public int BakedCount => Targets.Count(t => t.Baked);

        /// <summary>Largest sag currently applied, in millimetres. For the window.</summary>
        public float LargestMm
        {
            get
            {
                float most = 0f;
                foreach (var t in Targets)
                    if (t.Enabled) most = Mathf.Max(most, t.Offset.magnitude);
                return most * 1000f;
            }
        }

        public void Step(float dt, bool simulate)
        {
            if (!Valid || dt <= 0f) return;
            if (!simulate || !Enabled)
            {
                // Switched off means stop SIMULATING, not stop playing back. A part being
                // driven by a baked curve keeps its sag and is resolved below, which is what makes
                // a bake worth having: the take survives turning the solver off, and turning it
                // off is how you check the bake is real rather than the live sim wearing its
                // clothes.
                foreach (var t in Targets)
                {
                    if (t.DrivenFrame == Time.frameCount) continue;

                    t.Offset = Vector3.zero;
                    t.Sag = Vector3.zero;
                    t.Want = Vector3.zero;
                    t.SagVelocity = Vector3.zero;
                    t.Primed = false;
                    t.DriveCount = 0;
                    t.DriveHead = 0;
                    t.DriveClock = 0f;
                    t.Drive = Vector3.zero;
                }
                return;
            }

            // Physics.gravity rather than a constant, so a scene that has changed it - or a
            // plugin that has - is respected rather than argued with.
            var gravity = Physics.gravity * GravityScale;

            float widest = 0f;

            foreach (var target in Targets)
            {
                if (!target.Enabled || target.Bone == null) { target.Offset = Vector3.zero; continue; }

                // A part whose curve is being interpolated this frame is not simulated at all: the
                // keyframe IS the sag. Integrating on top of it would have the spring pulling
                // against the curve every frame and winning between keyframes, which is the usual
                // way a bake ends up looking like neither the take nor the simulation.
                if (target.DrivenFrame == Time.frameCount)
                {
                    target.SagVelocity = Vector3.zero;
                    target.Offset = Saturate(target.Sag, Limit(target));
                    continue;
                }

                // Gravity minus what THIS part is doing, not what the hips are doing, and
                // scaled by how much this part is meant to care - Movement sets the level for the
                // whole body, Sensitivity says a breast answers it harder than a forearm.
                //
                // Built and delayed in Measure, once for the frame.
                var effective = gravity - target.Drive * (Motion * target.Sensitivity);
                target.Pull = effective.magnitude / 9.81f;

                var direction = effective.sqrMagnitude > 1e-8f ? effective.normalized : Vector3.zero;
                float strength = effective.magnitude / 9.81f;

                float tilt = direction == Vector3.zero ? 0f : Vector3.Angle(Vector3.down, direction);
                if (tilt > widest) { widest = tilt; Effective = effective; }

                // The sag is worked out in the bone's parent space, which is what makes it turn
                // with the character for free: the same world-down becomes a different local
                // direction once she is lying down, and no code has to notice that she is.
                var parent = target.Bone.parent != null ? target.Bone.parent : target.Bone;
                var local = parent.InverseTransformDirection(direction);

                var want = local * (target.Weight * strength * Amount);

                // A spring toward that equilibrium, not a lag toward it.
                //
                // This is the whole difference between a body that hangs and one that also
                // jiggles. An exponential approach is a low-pass: it can only ever slide to the
                // new rest position, so a part thrown sideways drifts across and arrives, and the
                // faster the movement the more of it the filter removes - which is exactly
                // backwards. A second order system settles into the same equilibrium but carries
                // velocity through it, so movement produces overshoot and a ring while a still
                // character still hangs. One system, both behaviours; the same integrator the
                // jiggle plugin uses, differing only in that its equilibrium is zero and this
                // one's is the sag.
                float omega = 2f * Mathf.PI *
                              Mathf.Clamp(target.Frequency * FrequencyScale, 0.05f, MaxFrequency);
                float zeta = Mathf.Max(0.02f,
                                       Mathf.Lerp(1f, target.Damping * DampingScale, Bounce));
                float k = omega * omega;
                float c = 2f * zeta * omega;

                target.SagVelocity += (k * (want - target.Sag) - c * target.SagVelocity) * dt;
                target.Sag += target.SagVelocity * dt;

                target.Offset = Saturate(target.Sag, Limit(target));
            }

            Tilt = widest;
        }

        /// <summary>
        /// Reads every part's motion, once for the frame.
        ///
        /// This is separate from Step and called separately for a reason that cost a whole test
        /// round: Step is substepped, but a bone's position only changes once per frame. Measuring
        /// inside the substep loop divided one frame of movement by a fraction of a frame on the
        /// first substep and by nothing at all on the rest, so what reached the filter was a spike
        /// train rather than the movement - the exact artefact the smoothing below exists to avoid,
        /// manufactured by the loop that called it. Measure once with the frame's real delta;
        /// substep only the settle, which is the part that actually needs the resolution.
        /// </summary>
        public void Measure(float frameDt, bool simulate)
        {
            if (!Valid || frameDt <= 0f || !simulate || !Enabled) return;

            Speed = 0f;
            foreach (var target in Targets)
            {
                if (!target.Enabled || target.Bone == null) continue;
                if (target.DrivenFrame == Time.frameCount) continue;

                MeasurePart(target, frameDt);
                Speed = Mathf.Max(Speed, target.SmoothVelocity.magnitude);

                // Two terms, because movement arrives in two forms. Acceleration is the jolt: it
                // spikes when the body changes direction and is silent the rest of the time.
                // Velocity is the drag: it is there for every moment the part is travelling, at
                // any speed, which is what makes a slow movement squish instead of gliding along
                // rigidly. A fast move gets both.
                var raw = target.Acceleration + target.SmoothVelocity * (TrailRate * Trail);

                Remember(target, raw, frameDt);
                target.Drive = SampleDelayed(target, Delay);
            }
        }

        /// <summary>Pushes this frame's drive onto the part's history ring.</summary>
        private static void Remember(Target target, Vector3 drive, float dt)
        {
            if (target.DriveValue == null)
            {
                target.DriveValue = new Vector3[History];
                target.DriveTime = new float[History];
                target.DriveHead = 0;
                target.DriveCount = 0;
                target.DriveClock = 0f;
            }

            target.DriveClock += dt;
            target.DriveValue[target.DriveHead] = drive;
            target.DriveTime[target.DriveHead] = target.DriveClock;
            target.DriveHead = (target.DriveHead + 1) % History;
            if (target.DriveCount < History) target.DriveCount++;
        }

        /// <summary>
        /// The drive as it was `lag` seconds ago, interpolated between the two frames that
        /// straddle that moment so the result does not step with the frame rate.
        ///
        /// If the history is shorter than the delay - the first moments after a part is added, or
        /// a delay longer than the ring holds - the oldest sample stands in, which fades the effect
        /// in rather than starting it with a jolt.
        /// </summary>
        private static Vector3 SampleDelayed(Target target, float lag)
        {
            if (target.DriveCount == 0) return Vector3.zero;

            int newest = (target.DriveHead - 1 + History) % History;
            if (lag <= 1e-4f || target.DriveCount == 1) return target.DriveValue[newest];

            float want = target.DriveTime[newest] - lag;

            int newer = newest;
            for (int back = 1; back < target.DriveCount; back++)
            {
                int older = (newest - back + History * 2) % History;
                float when = target.DriveTime[older];
                if (when <= want)
                {
                    float span = target.DriveTime[newer] - when;
                    float k = span > 1e-6f ? (want - when) / span : 0f;
                    return Vector3.Lerp(target.DriveValue[older], target.DriveValue[newer], k);
                }
                newer = older;
            }

            return target.DriveValue[newer];
        }

        /// <summary>
        /// How hard this one part is accelerating, smoothed enough to be usable.
        ///
        /// Read from the bone's own world position, which at this point in the frame is the clean
        /// animated pose: the runner removes last frame's offsets in Update, so nothing measured
        /// here includes what this plugin itself did. Measuring the applied pose instead would
        /// feed the sag back into its own input.
        /// </summary>
        private static void MeasurePart(Target target, float dt)
        {
            var position = target.Bone.position;

            if (!target.Primed)
            {
                target.LastPosition = position;
                target.SmoothVelocity = Vector3.zero;
                target.Acceleration = Vector3.zero;
                target.Primed = true;
                return;
            }

            var velocity = (position - target.LastPosition) / dt;
            target.LastPosition = position;

            // Two light passes, for the reason the jiggle plugin needed them: keyframes
            // interpolate linearly, so velocity steps at every key and raw acceleration is a train
            // of spikes rather than a push.
            const float smoothing = 0.06f;
            float a = dt / (smoothing + dt);

            var previous = target.SmoothVelocity;
            target.SmoothVelocity = Vector3.Lerp(target.SmoothVelocity, velocity, a);

            var raw = (target.SmoothVelocity - previous) / dt;
            target.Acceleration = Vector3.Lerp(target.Acceleration, raw, a);

            // Well under gravity: past this the effective vector inverts and the flesh flies
            // upward, which is real physics and never what anyone wants from a scrub or a
            // teleport.
            const float ceiling = 20f;
            if (target.Acceleration.sqrMagnitude > ceiling * ceiling)
                target.Acceleration = target.Acceleration.normalized * ceiling;
        }

        /// <summary>
        /// Turns a keyframed sag into an offset, for every part a curve is driving this frame.
        ///
        /// Deliberately not left to Step. Step only runs when the clock has advanced, and scrubbing
        /// a paused timeline advances nothing while still interpolating every curve - so a bake
        /// reviewed by dragging the playhead would have sat frozen on whatever offset the last
        /// played frame happened to leave behind.
        /// </summary>
        public void ResolveDriven()
        {
            if (!Valid) return;

            EnsureSkins();
            RefreshRest();

            foreach (var target in Targets)
            {
                if (!target.Enabled || target.Bone == null) continue;
                if (target.DrivenFrame != Time.frameCount) continue;

                target.SagVelocity = Vector3.zero;
                target.Offset = Saturate(target.Sag, Limit(target));
            }
        }

        /// <summary>
        /// Works out where each part WANTS to hang, without moving it.
        ///
        /// The same expression Step uses for its equilibrium, lifted out so the rotation channel
        /// can be measured against it. Called from ResolveDriven because that is the one thing the
        /// runner does unconditionally every frame: Step is substepped and skipped entirely when
        /// the clock has not advanced, and skipped per-part for anything a Timeline curve is
        /// driving, so anywhere else this would go stale exactly when a bake is playing.
        /// </summary>
        private void RefreshRest()
        {
            var gravity = Physics.gravity * GravityScale;

            foreach (var target in Targets)
            {
                if (!target.Enabled || target.Bone == null) { target.Want = Vector3.zero; continue; }

                var effective = gravity - target.Drive * (Motion * target.Sensitivity);
                var direction = effective.sqrMagnitude > 1e-8f ? effective.normalized : Vector3.zero;
                float strength = effective.magnitude / 9.81f;

                var parent = target.Bone.parent != null ? target.Bone.parent : target.Bone;
                var local = parent.InverseTransformDirection(direction);

                target.Want = local * (target.Weight * strength * Amount);
            }
        }

        /// <summary>
        /// The sag, held under a ceiling it approaches rather than hits.
        ///
        /// A hard clamp flattens the top of every overshoot into a held pose for a few frames,
        /// which reads as a hitch precisely on the fastest movements. tanh compresses instead, so
        /// the limit is felt as the flesh running out of give.
        /// </summary>
        private static Vector3 Saturate(Vector3 sag, float limit)
        {
            float mag = sag.magnitude;
            if (mag <= 1e-6f) return Vector3.zero;
            return sag * (limit * (float)System.Math.Tanh(mag / limit) / mag);
        }

        /// <summary>This part's own ceiling: its Slack if it has one, never above the rig's.</summary>
        private float Limit(Target target)
            => target.Slack > 0f ? Mathf.Min(target.Slack, MaxSag) : MaxSag;

        private static bool AnyAnchorOn(Target target)
        {
            if (target.Anchors == null) return false;
            foreach (var a in target.Anchors)
                if (a.Enabled && a.Bone != null) return true;
            return false;
        }

        /// <summary>
        /// The neighbours' average sag, in this part's parent space.
        ///
        /// Taken through world space because the neighbours hang off different parents than the
        /// follower does, with their own rotation and scale. Read from each anchor's Offset, never
        /// from its moved transform, so the order Apply visits the parts in does not matter.
        /// </summary>
        private static Vector3 FollowOffset(Target target)
        {
            if (target.Anchors == null || target.Bone == null) return Vector3.zero;

            var sum = Vector3.zero;
            int n = 0;
            foreach (var a in target.Anchors)
            {
                if (!a.Enabled || a.Bone == null) continue;
                var aParent = a.Bone.parent != null ? a.Bone.parent : a.Bone;
                sum += aParent.TransformVector(a.Offset);
                n++;
            }
            if (n == 0) return Vector3.zero;

            var parent = target.Bone.parent != null ? target.Bone.parent : target.Bone;
            return parent.InverseTransformVector(sum / n);
        }

        /// <summary>
        /// Flattening along the sag, spreading across it.
        ///
        /// Volume is roughly preserved: what is lost along the direction of the sag is given back
        /// across it. That is the difference between a part that looks heavy and one that merely
        /// looks smaller, and it is the whole of the blobby read.
        /// </summary>
        private static Vector3 SpreadFor(Target target)
        {
            if (target.Spread <= 0f) return Vector3.zero;

            float magnitude = target.Sag.magnitude;
            if (magnitude < 1e-6f) return Vector3.zero;

            float m = magnitude * target.Spread * SpreadScale;

            // Contract-only parts shrink uniformly and never grow.
            //
            // The volume-preserving form below gives back across the sag what it takes along it,
            // which is exactly right for flesh and exactly wrong for an eye: a pupil that bulges
            // outward reads as a rendering fault the moment it happens, however small, and no
            // amount of tuning makes a bulge acceptable there. Driving a uniform inward scale from
            // the magnitude alone means the only thing this channel can do to an eye is tighten
            // it. Held to a tighter budget than the flesh path as well.
            if (target.Contract)
            {
                float shrink = Mathf.Clamp(m, 0f, 0.35f);
                return new Vector3(-shrink, -shrink, -shrink);
            }

            var n = target.Sag / magnitude;

            var delta = new Vector3(Weight(n.x, m), Weight(n.y, m), Weight(n.z, m));

            delta.x = Mathf.Clamp(delta.x, -0.4f, 0.4f);
            delta.y = Mathf.Clamp(delta.y, -0.4f, 0.4f);
            delta.z = Mathf.Clamp(delta.z, -0.4f, 0.4f);
            return delta;
        }

        /// <summary>Metres of sag that correspond to a full unit of scale.</summary>
        private const float SpreadScale = 14f;

        /// <summary>Squashed along the axis, bulging across it, in proportion.</summary>
        private static float Weight(float component, float m)
        {
            float along = component * component;          // 1 along the sag, 0 across it
            return -m * along + m * 0.5f * (1f - along);
        }

        /// <summary>
        /// A tilt into the wobble, measured from the hang rather than from zero.
        ///
        /// This is the one place the squish plugin cannot copy the jiggle plugin's homework, and
        /// the difference is the whole reason the Want field exists. Jiggle's spring is a pure
        /// transient: it rests at zero, so a rotation built straight from it is identity whenever
        /// the body is still. Squish's equilibrium is the GRAVITY HANG, and Sag is at its largest
        /// precisely when nothing is happening - so the same code here would leave every driven
        /// bone permanently rotated. A head tilted to one side forever, tilted eyes, dropped
        /// shoulders, all of it baked into the rest pose and none of it a bug anyone would think
        /// to look for in a plugin about sagging.
        ///
        /// A rest DEFORMATION is correct and is the point of this plugin; a rest ROTATION is a
        /// change to the pose the user set. So the deviation is what drives it: zero once the part
        /// has settled wherever it settles, and non-zero exactly while it is still travelling.
        ///
        /// Pitch from the deviation's z, roll from its negated x, no yaw - a part leans the way it
        /// is being thrown, and twisting about its own axis is not a thing weight does.
        /// </summary>
        private static Quaternion LeanFor(Target target)
        {
            if (target.Lean <= 0f) return Quaternion.identity;

            var d = target.Sag - target.Want;
            if (d.sqrMagnitude < 1e-10f) return Quaternion.identity;

            var euler = new Vector3(d.z, 0f, -d.x) * (target.Lean * LeanScale);

            // Bounded, for the same reason the sag is saturated. The deviation this reads is not
            // itself clamped - only the offset derived from it is - so a scrub, a teleport or a
            // frame spike can hand it a number no body could have produced, and an unbounded lean
            // turns that into a bone spinning through the character for a frame.
            const float ceiling = 30f;
            float angle = euler.magnitude;
            if (angle > ceiling) euler *= ceiling / angle;

            return Quaternion.Euler(euler);
        }

        /// <summary>
        /// Degrees per metre of deviation.
        ///
        /// Sized against what a deviation actually is rather than against what it could be. A
        /// shoulder hangs about five millimetres and deviates by something similar while it is
        /// moving, so at the table default of 0.15 this lands a few degrees of lean - visible
        /// without being a performance. The first number here was a third of this and produced
        /// well under a degree, which is the same mistake the idle plugin made with its fingers:
        /// correct arithmetic, invisible result, and an honest report that nothing was happening.
        /// </summary>
        private const float LeanScale = 2500f;

        /// <summary>The offsets are on the bones now (Apply ran and no Unapply since): Apply again would add them twice.</summary>
        private bool _on;

        public void Apply()
        {
            if (_on) return;
            _on = true;
            foreach (var target in Targets)
            {
                if (target.Bone == null || target.Baked) continue;

                // A follower rides on its neighbours' sag whether or not it is switched on
                // itself; being on only adds its own (Slack-limited) wobble on top.
                var follow = FollowOffset(target);
                if (!target.Enabled)
                {
                    if (follow != Vector3.zero)
                    {
                        target.Applied = follow;
                        target.Bone.localPosition += target.Applied;
                    }
                    continue;
                }

                // No longer skipped wholesale on a zero offset: a part can be leaning while it
                // happens to sit at its hang, and bailing here would drop the rotation channel on
                // exactly the frames it has something to say.
                var total = target.Offset + follow;
                if (total != Vector3.zero)
                {
                    target.Applied = total;
                    target.Bone.localPosition += target.Applied;
                }

                target.AppliedScale = SpreadFor(target);
                if (target.AppliedScale != Vector3.zero)
                    target.Bone.localScale += target.AppliedScale;

                // PRE-multiplied, and that is interop rather than taste.
                //
                // The jiggle plugin post-multiplies its own twist, and both plugins now drive
                // cf_d_shoulder with rotation on by default - so if this one composed on the same
                // side, each undo would be applied through the other's write and leave a residue
                // that accumulates every frame. On opposite sides both undos are exact: from
                // A*R*B, removing A leaves R*B and removing B leaves A*R.
                //
                // It is also the more honest frame. Sag lives in the bone's parent space, so a
                // rotation built from it belongs on the parent's side of the multiply.
                target.AppliedRotation = LeanFor(target);
                if (target.AppliedRotation != Quaternion.identity)
                    target.Bone.localRotation = target.AppliedRotation * target.Bone.localRotation;
            }
        }

        /// <summary>
        /// Removes what was applied, before anything else in the frame can see it.
        ///
        /// Scale first, then position, undoing them against the same state they were applied to.
        /// </summary>
        /// <summary>Each part's bone name now (taken before a character change, while the bones still exist).</summary>
        public List<string> BoneNames() => Targets.Select(t => t.Bone != null ? t.Bone.name : null).ToList();

        public void Unapply()
        {
            _on = false;
            foreach (var target in Targets)
            {
                if (target.Bone == null) continue;

                // Rotation first, undone on the same side it was applied to. Quaternions do not
                // commute, so an inverse taken after a later write leaves a residue rather than
                // nothing, and a residue on a bone that is fed its own output next frame is how a
                // slow permanent drift starts.
                if (target.AppliedRotation != Quaternion.identity)
                {
                    target.Bone.localRotation =
                        Quaternion.Inverse(target.AppliedRotation) * target.Bone.localRotation;
                    target.AppliedRotation = Quaternion.identity;
                }
                if (target.AppliedScale != Vector3.zero)
                {
                    target.Bone.localScale -= target.AppliedScale;
                    target.AppliedScale = Vector3.zero;
                }
                if (target.Applied != Vector3.zero)
                {
                    target.Bone.localPosition -= target.Applied;
                    target.Applied = Vector3.zero;
                }
            }
        }

        /// <summary>
        /// Every stage of one part, as numbers. Temporary, and deliberately verbose: five rounds
        /// were lost on the mouth plugin to reasoning about a pipeline instead of reading it.
        /// </summary>
                public void Reset()
        {
            Unapply();
            foreach (var t in Targets)
            {
                t.Offset = Vector3.zero;
                t.Sag = Vector3.zero;
                t.Want = Vector3.zero;
                t.SagVelocity = Vector3.zero;
                t.Primed = false;
                t.DriveCount = 0;
                t.DriveHead = 0;
                t.DriveClock = 0f;
                t.Drive = Vector3.zero;
            }
        }
    }
}
