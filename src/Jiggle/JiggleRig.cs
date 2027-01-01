// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BakeShared;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// One character's jiggle: a driver bone, and the bones that answer to it.
    /// </summary>
    internal class JiggleRig
    {
        internal class Target
        {
            public Transform Bone;
            public string Part;
            public bool Enabled;

            public float Gain;          // position response
            public float Squash;        // scale response, volume preserving
            public float Twist;         // rotation response
            public float Frequency;
            public float Damping;

            /// <summary>Scale may only shrink. Set for the eyes; see SquashFor.</summary>
            public bool Contract;

            /// <summary>
            /// Displacement of this part from where the body says it should be, in bone space.
            ///
            /// This is the jiggle itself: a mass pushed off its rest position by the body moving
            /// out from under it, then springing back and overshooting.
            /// </summary>
            public Vector3 Spring;
            public Vector3 SpringVelocity;

            /// <summary>Applied offset, in the bone's own local space.</summary>
            public Vector3 Offset;

            /// <summary>
            /// What we added last frame, so it can be taken back off before reading the pose.
            ///
            /// Without this the offset compounds: a bone nothing else writes to would keep our
            /// value, we would read that as the new rest position, and the jiggle would walk away
            /// from the body over a few seconds.
            /// </summary>
            public Vector3 Applied;
            public Vector3 AppliedScale;
            public Quaternion AppliedRotation = Quaternion.identity;

            /// <summary>
            /// Set while KKPE owns this bone, in which case we do not touch it at all.
            ///
            /// KKPE assigns an owned bone outright in LateUpdate, every frame, so our offset is
            /// gone before anything is drawn. There is no arrangement of the two that works: the
            /// offset either survives, which fights the curve KKPE is playing, or it does not,
            /// which is what a KKPE bake is FOR. Standing down is the honest answer, and it is
            /// also the only correct one - the alternative tried here, undoing our contribution
            /// only when the bone still appeared to hold it, compounds instead. Anything that
            /// integrates the bone rather than assigning it - the breast physics, a dynamic bone,
            /// any smoothing - runs in LateUpdate, which is BEFORE our pass, so it reads a bone
            /// that still carries last frame's offset and folds it into its own state. Skipping
            /// the undo then leaves that offset in, and the bone walks away a little further every
            /// frame. Removing our own contribution unconditionally is the invariant that keeps
            /// this bounded, and it is not negotiable.
            ///
            /// Refreshed on a timer by the runner rather than read per frame; see MarkKkpeHeld.
            /// </summary>
            public bool HeldByKkpe;

            /// <summary>
            /// The frame a Timeline curve last wrote this part's Spring.
            ///
            /// A stamp rather than a flag, so nothing has to clear it: playback stopping or the
            /// keyframes being deleted simply stops refreshing it, and the part is back under the
            /// simulation on the next frame with no state left behind.
            /// </summary>
            public int DrivenFrame = -1;

            /// <summary>
            /// Set while the solver is off and no curve is driving this part.
            ///
            /// Needed because squash and twist are derived from Spring rather than from Offset, so
            /// zeroing the offset is not enough to make a disabled rig do nothing - the scale and
            /// rotation channels would carry on from the last spring value. This is what keeps
            /// "off" meaning exactly what it meant before baking existed.
            /// </summary>
            public bool Silent;

            /// <summary>In a KKPE bake, which already holds this part's motion: nothing is added on top.</summary>
            public bool Baked;

            /// <summary>What it does when hit; null for a part hits leave alone.</summary>
            public HitPart Hit;
            public Vector3 HitScale;
            public Quaternion HitTurn = Quaternion.identity;

            /// <summary>What slaps add on top (SlapLayer.Work), and what it was worked out from.</summary>
            public Vector3 SlapOffset, SlapScale, SlapPush;
            public Quaternion SlapTurn = Quaternion.identity;
            public float SlapMuch, SlapMm, SlapDegrees, SlapSquash;
        }

        public ChaControl Character;
        public Transform Driver;

        /// <summary>Per-character amount, so Timeline can drive one character without the other.</summary>
        public float Scale = 1f;
        public bool Enabled = true;

        public readonly JiggleDrive Drive = new JiggleDrive();

        // --- hits ---

        public readonly List<HitSource> Sources = new List<HitSource>();
        public bool Hitting => Drive.DriveMode == JiggleDrive.Mode.Hits;

        /// <summary>Slaps keyed in Timeline. They work whatever the drive is.</summary>
        public readonly SlapLayer Slaps;
        public JiggleRig() { Slaps = new SlapLayer(this); }

        /// <summary>From a scene made with one of the older drives: the window still offers them.</summary>
        public bool Old;

        /// <summary>Everything a hit does, and apart from each other the flesh and the whole body.</summary>
        public float HitStrength = 1f, Flesh = 1f, Rock = 1f;
        /// <summary>How far behind each other the parts go. 0 moves them together.</summary>
        public float Wave = 1f;
        public float Rise = 0.075f, HitSpeed = 3f, Bounce = 1f, Settle = 0.16f;
        public HitShape Shape => new HitShape { Rise = Rise, Speed = HitSpeed, Bounce = Bounce, Settle = Settle };

        /// <summary>From a scene saved before bakes were remembered; see BakeHub.Undecided.</summary>
        public bool Legacy;
        public List<Transform> Undecided = new List<Transform>();

        private BodyRock _rock;
        private readonly SkinHook _skin = new SkinHook();
        private readonly List<Transform> _moved = new List<Transform>(), _slapped = new List<Transform>();
        private Transform _mouth;
        private Vector3 _hipsNudge, _hipsApplied;
        private float _master = 1f;

        /// <summary>Her hips as posed, without anything added this frame.</summary>
        public Quaternion HipsRotation { get; private set; } = Quaternion.identity;
        /// <summary>How far the body rock has her hips moved now.</summary>
        public Vector3 RockNow { get; private set; }
        /// <summary>Not while Rhythm moves the same handles: she would be rocked twice.</summary>
        public bool Rocking => Hitting && Enabled && _master > 0f && Rock != 0f && Sources.Count > 0 && !Rhythm.RhythmRunner.Drives(Character);

        public Transform Anchor(HitSource.Area area) => area == HitSource.Area.Mouth ? _mouth : _waist;
        private Transform _waist;

        private bool Active(Target t) => Hitting ? t.Hit != null && t.Hit.On : t.Enabled;

        /// <summary>Counted so the window can show that impacts are actually landing.</summary>
        public int ImpactCount { get; private set; }
        public float LastImpactAt { get; private set; } = -99f;
        public readonly List<Target> Targets = new List<Target>();

        /// <summary>
        /// Converts acceleration into displacement at a sensible size.
        ///
        /// Chosen so a typical stroke - a few centimetres at a bit over 1Hz - moves a part with
        /// Gain 0.2 by roughly a centimetre. Without it the numbers in the table would be
        /// meaningless on their own.
        /// </summary>
        private const float DriveScale = 20f;

        /// <summary>Displacement to scale change. Sized so Squash 0.3 gives a clearly visible pulse.</summary>
        private const float SquashScale = 12f;

        /// <summary>Displacement to degrees.</summary>
        private const float TwistScale = 400f;

        /// <summary>
        /// Impulse strength to spring velocity. Sized so strength 1 gives a kick comparable to a
        /// brisk stroke in Motion mode, so the two drives are interchangeable without retuning
        /// every part.
        /// </summary>
        private const float ImpulseScale = 3.0f;

        private Vector3 _lastDriverPosition;
        private Vector3 _lastDriverVelocity;
        private Vector3 _smoothVelocity;
        private bool _primed;

        /// <summary>
        /// Time constant for smoothing the drive, in seconds.
        ///
        /// Around a twentieth of a second: long enough to absorb the per-keyframe spikes, short
        /// enough that a genuine stroke still arrives on time.
        /// </summary>
        public float Smoothing = 0.05f;
        /// <summary>
        /// How far the response scales itself to how fast the body is actually moving, 0 to 1.
        ///
        /// At 0 the drive is limited by fixed numbers, which is what made a slow shot twitch: a
        /// keyframe boundary steps the velocity over a single frame, so the acceleration spike is
        /// the same size whether the body is crawling or sprinting, and the springs get an
        /// identical kick either way. Amplitude scales with the animation; sharpness did not.
        ///
        /// At 1 both the smoothing window and the acceleration ceiling follow the driver's own
        /// speed. Barely moving means a long window and a low ceiling, so the spike is spread out
        /// and clipped and what is left is a slow settle. Moving quickly restores the short window
        /// and the high ceiling, and the jiggle snaps as before. The point is that it adapts within
        /// a single shot, which no slider setting can do.
        /// </summary>
        public float FollowMotion = 1f;

        /// <summary>Driver speed, in m/s, above which the body counts as moving briskly.</summary>
        private const float PaceReference = 0.5f;

        /// <summary>How much longer the smoothing window gets when the body is nearly still.</summary>
        private const float SlowSmoothing = 5f;

        /// <summary>Acceleration allowed per unit of speed, and the floor below it.</summary>
        private const float CeilingPerSpeed = 30f;
        private const float CeilingFloor = 3f;

        /// <summary>Driver acceleration, world space, from the last step.</summary>
        public Vector3 Acceleration { get; private set; }

        /// <summary>Driver speed, for showing that the rig is actually seeing motion.</summary>
        public float Speed { get; private set; }

        /// <summary>The largest offset currently applied, so an invisible result is diagnosable.</summary>
        public float LargestOffset
        {
            get
            {
                float most = 0f;
                foreach (var t in Targets)
                    if (Active(t)) most = Mathf.Max(most, t.Offset.magnitude);
                return most;
            }
        }

        public string Name => Character == null ? "(gone)" : Character.fileParam != null && !string.IsNullOrEmpty(Character.fileParam.fullname) ? Character.fileParam.fullname : Character.name;

        public static JiggleRig Build(ChaControl character)
        {
            if (character == null) return null;

            var rig = new JiggleRig { Character = character };
            var bones = new Dictionary<string, Transform>();

            foreach (var t in character.GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(t.name)) bones[t.name] = t;

            bones.TryGetValue(JiggleBones.DriverBone, out var driver);
            rig.Driver = driver;
            bones.TryGetValue("cf_j_waist02", out rig._waist);
            bones.TryGetValue("cf_j_head", out rig._mouth);
            rig._rock = new BodyRock(rig);

            foreach (var preset in JiggleBones.Table)
            {
                if (!bones.TryGetValue(preset.Bone, out var bone) || bone == null) continue;

                rig.Targets.Add(new Target
                {
                    Bone = bone,
                    Part = preset.Part,
                    Enabled = preset.DefaultOn,
                    Gain = preset.Gain,
                    Squash = preset.Squash,
                    Twist = preset.Twist,
                    Frequency = preset.Frequency,
                    Damping = preset.Damping,
                    Contract = preset.Contract,
                    Hit = HitPart.For(preset.Bone)?.Copy(),
                });
            }

            rig.Slaps.Build();
            return rig;
        }

        public bool Valid => Character != null && Driver != null && Targets.Count > 0;

        /// <summary>
        /// Takes our own contribution back off, so the pose underneath can be read cleanly.
        ///
        /// Called before the spring is advanced. Everything else in the frame - the animation, the
        /// IK solve, node constraints, hand-authored bone curves - has already written by then, and
        /// whatever they wrote is the rest position this jiggle hangs off.
        /// </summary>
        public void Unapply()
        {
            _on = false;
            if (_hipsApplied != Vector3.zero)
            {
                if (Driver != null) Driver.localPosition -= _hipsApplied;
                _hipsApplied = Vector3.zero;
            }
            foreach (var target in Targets)
            {
                if (target.Bone == null) continue;

                // Reversed order, so each channel is undone against the same state it was applied
                // to. Rotation especially: quaternions do not commute, and undoing it after a
                // later write would leave a residue that accumulates every frame.
                if (target.AppliedRotation != Quaternion.identity)
                {
                    target.Bone.localRotation *= Quaternion.Inverse(target.AppliedRotation);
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

        public void Step(float dt, float masterScale, bool simulate)
        {
            if (!Valid || dt <= 0f || Hitting) return;
            if (!simulate || !Enabled)
            {
                // Off stops the SOLVER, not playback. A part a baked curve is driving keeps its
                // spring and is resolved separately; everything else goes quiet exactly as it did
                // before baking existed.
                foreach (var t in Targets)
                {
                    if (t.DrivenFrame == Time.frameCount) { t.Silent = false; continue; }
                    t.Offset = Vector3.zero;
                    t.Silent = true;
                }
                return;
            }

            foreach (var t in Targets) t.Silent = false;

            var position = Driver.position;
            if (!_primed)
            {
                _lastDriverPosition = position;
                _lastDriverVelocity = Vector3.zero;
                _smoothVelocity = Vector3.zero;
                Acceleration = Vector3.zero;
                foreach (var target in Targets)
                {
                    target.Spring = Vector3.zero;      // displacement, so rest is zero
                    target.SpringVelocity = Vector3.zero;
                }
                _primed = true;
                return;
            }

            var rawVelocity = (position - _lastDriverPosition) / dt;
            _lastDriverPosition = position;

            // Smoothed before differentiating, and again after.
            //
            // Keyframes interpolate linearly, so velocity is piecewise CONSTANT and acceleration
            // is a train of spikes - one at every keyframe boundary. Feeding that straight into
            // the springs makes the body twitch at each key rather than wobble, which reads as a
            // spasm rather than as flesh. Two light low-passes turn the spike train back into the
            // smooth push the animation actually represents.
            // How brisk the body was last frame. Taken from the previous value on purpose:
            // this frame's speed is not known until the velocity has been smoothed, and the
            // smoothing is what we are choosing here.
            float pace = Mathf.Clamp01(Speed / PaceReference);

            // Slow motion gets a longer window, so a keyframe spike is spread out rather than
            // handed to the springs intact.
            float stretch = Mathf.Lerp(1f, SlowSmoothing, FollowMotion * (1f - pace));
            float tau = Smoothing * stretch;

            float a = dt / Mathf.Max(1e-4f, tau + dt);
            _smoothVelocity = Vector3.Lerp(_smoothVelocity, rawVelocity, a);

            var rawAcceleration = (_smoothVelocity - _lastDriverVelocity) / dt;
            _lastDriverVelocity = _smoothVelocity;

            Acceleration = Vector3.Lerp(Acceleration, rawAcceleration, a);

            // A ceiling as well, and it moves with the body.
            //
            // The fixed 60 is still the limit when following is off, and still catches the case it
            // was added for - a teleport, a scene load or a scrub producing one enormous frame.
            // With following on it drops to a multiple of the current speed instead, because a
            // body moving at a centimetre a second cannot physically be accelerating hard, and any
            // reading that says otherwise is the interpolation lying rather than motion worth
            // answering. The floor keeps a genuine standing start from being flattened to nothing.
            float paced = Mathf.Max(CeilingFloor, Speed * CeilingPerSpeed);
            float ceiling = Mathf.Lerp(60f, paced, FollowMotion);
            if (Acceleration.sqrMagnitude > ceiling * ceiling)
                Acceleration = Acceleration.normalized * ceiling;

            Speed = _smoothVelocity.magnitude;

            bool motion = Drive.DriveMode != JiggleDrive.Mode.Impact;

            foreach (var target in Targets)
            {
                if (!target.Enabled || target.Bone == null) continue;

                // A part whose curve is being interpolated this frame is not simulated at all: the
                // keyframe IS the spring. Integrating on top would have the solver pulling against
                // the curve every frame and winning between keyframes, which is the usual way a
                // bake ends up looking like neither the take nor the simulation.
                if (target.DrivenFrame == Time.frameCount)
                {
                    target.SpringVelocity = Vector3.zero;
                    continue;
                }

                float omega = 2f * Mathf.PI * Mathf.Max(0.05f, target.Frequency);
                float k = omega * omega;
                float c = 2f * target.Damping * omega;

                // Driven by the body's ACCELERATION, not by chasing its position.
                //
                // Chasing produces a smooth copy of the driver: at a steady rhythm the spring
                // settles into the same waveform, moves with the body, and reads as no jiggle at
                // all - visible only when a pause finally lets the transient show. Flesh does not
                // work that way. It is a mass held in place, and the body accelerating out from
                // under it displaces it; every turnaround at the end of a stroke is an impulse
                // that sets it ringing at its OWN frequency, which is what the eye reads as
                // jiggle. That ring only exists if the natural frequency sits well above the
                // thrust rate - tuning it to match, which the measured phase lag first suggested,
                // is precisely the case that produces nothing.
                var parent = target.Bone.parent != null ? target.Bone.parent : target.Bone;
                var drive = parent.InverseTransformDirection(Acceleration);

                var force = motion ? drive * (target.Gain * DriveScale) : Vector3.zero;
                target.SpringVelocity += (force - target.Spring * k -
                                          target.SpringVelocity * c) * dt;
                target.Spring += target.SpringVelocity * dt;

                target.Offset = target.Spring * (masterScale * Scale);

                // Bounded, so a teleport or a scrub cannot throw a bone across the room.
                const float limit = 0.12f;
                if (target.Offset.sqrMagnitude > limit * limit)
                    target.Offset = target.Offset.normalized * limit;
                if (target.Spring.sqrMagnitude > limit * limit)
                {
                    target.Spring = target.Spring.normalized * limit;
                    target.SpringVelocity = Vector3.zero;
                }
            }
        }

        /// <summary>The offsets are on the bones now; Apply again would add them twice.</summary>
        private bool _on;

        public void Apply()
        {
            if (_on) return;
            _on = true;
            if (Hitting && _hipsNudge != Vector3.zero && Driver != null && !BakeHub.IsBaked(Driver))
            {
                _hipsApplied = _hipsNudge;
                Driver.localPosition += _hipsApplied;
            }
            foreach (var target in Targets)
            {
                if (target.Bone == null) continue;
                // A baked bone already holds all this. One KKPE holds in a scene from before bakes were remembered
                // is left alone as it always was there, until the user says what it is.
                if (target.Baked || target.HeldByKkpe) continue;
                bool own = Active(target) && (Hitting || !target.Silent);

                target.Applied = (own ? target.Offset : Vector3.zero) + target.SlapOffset;
                if (target.Applied != Vector3.zero) target.Bone.localPosition += target.Applied;

                target.AppliedScale = (!own ? Vector3.zero : Hitting ? target.HitScale : SquashFor(target)) + target.SlapScale;
                if (target.AppliedScale != Vector3.zero) target.Bone.localScale += target.AppliedScale;

                // Multiplied on the right, because Squish multiplies on the left: each can then take its own turn
                // off again whatever the other did in between.
                target.AppliedRotation = !own ? Quaternion.identity : Hitting ? target.HitTurn : TwistFor(target);
                if (target.SlapTurn != Quaternion.identity) target.AppliedRotation *= target.SlapTurn;
                if (target.AppliedRotation != Quaternion.identity) target.Bone.localRotation *= target.AppliedRotation;
            }
        }

        /// <summary>
        /// Works out what every hit does to every part at this moment. Nothing here remembers the frame before, so
        /// the answer is the same however the timeline got here.
        /// </summary>
        public void Hits(float master, bool on)
        {
            _master = on ? master : 0f;
            _hipsNudge = Vector3.zero;
            HipsRotation = Driver != null ? Driver.rotation : Quaternion.identity;
            foreach (var t in Targets) { t.Offset = Vector3.zero; t.HitScale = Vector3.zero; t.HitTurn = Quaternion.identity; }
            if (!Valid || !Enabled || !on) { RockNow = Vector3.zero; return; }

            // What the IK did to her this frame, from the same hits it used: before Watch may change them.
            RockNow = _rock.ByIk ? _rock.At(0) : Vector3.zero;
            foreach (var s in Sources) s.Watch(this);
            if (Rocking && !_rock.ByIk && Driver.parent != null) _hipsNudge = Driver.parent.InverseTransformVector(_rock.At(0));

            float amount = master * Scale * HitStrength * Flesh;
            if (amount == 0f) return;
            var up = HipsRotation * Vector3.up;
            foreach (var t in Targets)
            {
                if (t.Bone == null || !Active(t)) continue;
                var h = t.Hit;
                Felt(h.Delay, 1f, h.MouthDelay, h.MouthShare, out var push, out float much);
                float size = push.magnitude;
                if (size < 1e-5f) continue;
                push *= amount;
                much *= amount;

                var parent = t.Bone.parent;
                t.Offset = parent.InverseTransformDirection(push + up * (h.Lift * much)) * (h.Push * 0.001f);

                var way = push / (size * amount) * Mathf.Sign(much);
                var turn = parent.InverseTransformDirection(Vector3.Cross(HipsRotation * h.Lever.normalized, way + up * h.Lift)) * (h.Tilt * much);
                turn.y += h.Splay * much * (t.Bone.name.Contains("_R") ? -1f : 1f);
                float degrees = turn.magnitude;
                if (degrees > 1e-3f)
                {
                    var own = t.Bone.localRotation;
                    t.HitTurn = Quaternion.Inverse(own) * Quaternion.AngleAxis(degrees, turn / degrees) * own;
                }

                if (h.Squash != 0f)
                {
                    t.HitScale = Flatter(t.Bone, way, h.Squash * 0.01f * much);
                }
            }
        }

        /// <summary>What to add to a bone's scale to flatten it by <paramref name="m"/> along a direction.</summary>
        internal static Vector3 Flatter(Transform bone, Vector3 way, float m)
        {
            var n = bone.InverseTransformDirection(way);
            var scale = bone.localScale;
            return new Vector3(Along(n.x, m) * scale.x, Along(n.y, m) * scale.y, Along(n.z, m) * scale.z);
        }

        /// <summary>Flatter along the hit, half as much wider across it. Far from zero, which would fold the part away.</summary>
        private static float Along(float n, float m) => Mathf.Clamp(0.5f * m - 1.5f * m * n * n, -0.6f, 0.6f);

        /// <summary>All sources together at one part: the push (length 1 for one ordinary hit) and its signed size.</summary>
        private void Felt(float delay, float share, float mouthDelay, float mouthShare, out Vector3 push, out float much)
        {
            push = Vector3.zero;
            much = 0f;
            foreach (var s in Sources)
            {
                bool mouth = s.Where == HitSource.Area.Mouth;
                float part = mouth ? mouthShare : share;
                if (part == 0f) continue;
                var p = Vector3.zero;
                float m = 0f;
                s.Push(this, (mouth ? mouthDelay : delay) * Wave, ref p, ref m);
                push += p * part;
                much += m * part;
            }
            // Two men at once push harder than one, but not without end.
            float size = Mathf.Abs(much), top = 1.5f * Mathf.Max(1f, mouthShare);
            if (size > top) { float k = (top + top * (float)System.Math.Tanh((size - top) / top)) / size; push *= k; much *= k; }
        }

        public Vector3 RockAt(float reach, float delay, float mouthReach, float mouthDelay)
        {
            if (!Rocking) return Vector3.zero;
            Felt(delay, reach, mouthDelay, mouthReach, out var push, out _);
            return push * (_master * Scale * HitStrength * Rock);
        }

        /// <summary>The bones this rig moves with its settings now, baked or not.</summary>
        public List<Transform> MovedBones()
        {
            var list = Targets.Where(t => t.Bone != null && Active(t)).Select(t => t.Bone).ToList();
            if (Rocking && !_rock.ByIk) list.Add(Driver);
            if (Enabled) Slaps.AddBones(list);
            return list;
        }

        /// <summary>Every frame: which parts a bake holds, and the renderers that have to follow the rest.</summary>
        public void EnsureSkins()
        {
            _moved.Clear();
            foreach (var t in Targets)
            {
                t.Baked = BakeHub.IsBaked(t.Bone);
                if (t.Bone != null && !t.Baked && Active(t)) _moved.Add(t.Bone);
            }
            if (Rocking && !_rock.ByIk) _moved.Add(Driver);
            if (Enabled)
            {
                _slapped.Clear();
                Slaps.AddBones(_slapped);
                foreach (var b in _slapped) if (!BakeHub.IsBaked(b) && !_moved.Contains(b)) _moved.Add(b);
            }
            _skin.Tick(Character, _moved);
        }

        public void FollowIk(Studio.OCIChar oci) => _rock.Follow(oci);

        public void Release()
        {
            _skin.Release();
            _rock.Release();
        }

        public int BakedCount => Targets.Count(t => t.Baked);
        public List<string> BoneNames() => Targets.Select(t => t.Bone != null ? t.Bone.name : null).ToList();

        /// <summary>Another rig's settings (a character changed in Studio: the rig is built again on the new body).</summary>
        public void CopySettings(JiggleRig from, List<string> names)
        {
            Enabled = from.Enabled; Scale = from.Scale; Smoothing = from.Smoothing; FollowMotion = from.FollowMotion; Legacy = from.Legacy;
            HitStrength = from.HitStrength; Flesh = from.Flesh; Rock = from.Rock; Wave = from.Wave;
            Rise = from.Rise; HitSpeed = from.HitSpeed; Bounce = from.Bounce; Settle = from.Settle;
            Drive.CopyFrom(from.Drive);
            Old = from.Old;
            Slaps.CopyFrom(from.Slaps);
            Sources.Clear();
            foreach (var s in from.Sources) Sources.Add(s.Copy());
            foreach (var t in Targets)
            {
                int k = t.Bone != null ? names.IndexOf(t.Bone.name) : -1;
                if (k < 0) continue;
                var o = from.Targets[k];
                t.Enabled = o.Enabled; t.Gain = o.Gain; t.Squash = o.Squash; t.Twist = o.Twist; t.Frequency = o.Frequency; t.Damping = o.Damping;
                t.Hit = o.Hit?.Copy();
            }
        }

        /// <summary>
        /// Refreshes which of this rig's bones KKPE has taken over.
        ///
        /// Polled rather than hooked because KKPE takes a bone the moment anything writes one
        /// through it - a Timeline curve, its own UI, our bake - and offers no notification. It is
        /// a reflected field read plus a dictionary lookup per bone, which is why the runner calls
        /// this a few times a second rather than every frame.
        /// </summary>
        public void MarkKkpeHeld(Studio.ObjectCtrlInfo oci)
        {
            bool checkable = Legacy && oci != null && KkpeBridge.CanRelease;
            foreach (var target in Targets)
            {
                if (target.Bone == null) { target.HeldByKkpe = false; continue; }
                target.HeldByKkpe = checkable && !BakeHub.IsBaked(target.Bone) && KkpeBridge.Holds(oci, target.Bone);
            }
        }

        /// <summary>How many parts KKPE is holding, as of the last refresh.</summary>
        public int HeldCount
        {
            get
            {
                int n = 0;
                foreach (var t in Targets) if (t.HeldByKkpe) n++;
                return n;
            }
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

        /// <summary>
        /// Turns a keyframed spring into an offset, for every part a curve is driving this frame.
        ///
        /// Deliberately not left to Step. Step only runs when the clock has advanced, and scrubbing
        /// a paused timeline advances nothing while still interpolating every curve - so a bake
        /// reviewed by dragging the playhead would have sat frozen on whatever offset the last
        /// played frame happened to leave behind.
        /// </summary>
        public void ResolveDriven(float masterScale)
        {
            if (!Valid || Hitting) return;

            foreach (var target in Targets)
            {
                if (!target.Enabled || target.Bone == null) continue;
                if (target.DrivenFrame != Time.frameCount) continue;

                target.Silent = false;
                target.SpringVelocity = Vector3.zero;

                var offset = target.Spring * (masterScale * Scale);

                const float limit = 0.12f;
                if (offset.sqrMagnitude > limit * limit)
                    offset = offset.normalized * limit;

                target.Offset = offset;
            }
        }

        /// <summary>
        /// Squash along the direction of travel, bulging across it.
        ///
        /// This is the channel that actually reads as flesh. Measured against the reference
        /// scenes, scale is animated over ranges of 0.3 to 0.9 where position moves by 0.03 to
        /// 0.4 - so for a belly or a cheek, squash and stretch carries most of the effect and
        /// translation alone looks stiff no matter how it is tuned.
        ///
        /// Volume is roughly preserved: what is lost along the motion axis is given back across
        /// it, which is what stops a squashing part from simply appearing to shrink.
        /// </summary>
        private static Vector3 SquashFor(Target target)
        {
            if (target.Squash <= 0f) return Vector3.zero;

            float magnitude = target.Spring.magnitude;
            if (magnitude < 1e-5f) return Vector3.zero;

            float m = magnitude * target.Squash * SquashScale;

            // Contract-only parts shrink uniformly and never grow.
            //
            // The volume-preserving form below gives back across the motion what it takes along
            // it, which is right for flesh and wrong for an eye: an eye that bulges outward on a
            // hard movement reads as a glitch the moment it happens, however small. Here the
            // magnitude alone drives a uniform inward scale, so the only thing the channel can
            // ever do is tighten.
            if (target.Contract)
            {
                float shrink = Mathf.Clamp(m, 0f, 0.35f);
                return new Vector3(-shrink, -shrink, -shrink);
            }

            var n = target.Spring / magnitude;

            var delta = new Vector3(
                Weight(n.x, m), Weight(n.y, m), Weight(n.z, m));

            // Clamped well short of zero: a bone scaled to nothing collapses its whole subtree,
            // and a negative scale turns it inside out.
            delta.x = Mathf.Clamp(delta.x, -0.6f, 0.6f);
            delta.y = Mathf.Clamp(delta.y, -0.6f, 0.6f);
            delta.z = Mathf.Clamp(delta.z, -0.6f, 0.6f);
            return delta;
        }

        private static float Weight(float component, float m)
        {
            float along = Mathf.Abs(component);
            return -m * along + 0.5f * m * (1f - along);
        }

        /// <summary>A small lean into the motion, off by default - the scenes barely use it.</summary>
        private static Quaternion TwistFor(Target target)
        {
            if (target.Twist <= 0f) return Quaternion.identity;

            var d = target.Spring;
            if (d.sqrMagnitude < 1e-10f) return Quaternion.identity;

            var euler = new Vector3(d.z, 0f, -d.x) * (target.Twist * TwistScale);
            return Quaternion.Euler(euler);
        }

        /// <summary>
        /// Kicks every spring, as a contact would.
        ///
        /// Applied to velocity rather than position, because that is what an impact is: the body
        /// is struck and the flesh is set moving, then springs back on its own. Setting position
        /// directly would teleport it and lose the overshoot that makes the effect read.
        /// </summary>
        public void Impulse(int times)
        {
            if (times <= 0 || Driver == null) return;

            // Along the direction the body was travelling. Falls back to world down when the
            // driver is nearly still, which is exactly the case where the impulse matters most -
            // a contact at the end of a stroke, where velocity has just been cancelled.
            var direction = _lastDriverVelocity.sqrMagnitude > 1e-6f
                ? _lastDriverVelocity.normalized
                : Vector3.down;

            float strength = Drive.ImpulseStrength * ImpulseScale * times;

            foreach (var target in Targets)
            {
                if (!target.Enabled || target.Bone == null) continue;

                var parent = target.Bone.parent != null ? target.Bone.parent : target.Bone;
                var local = parent.InverseTransformDirection(direction);
                target.SpringVelocity += local * (strength * target.Gain);
            }

            ImpactCount += times;
            LastImpactAt = Time.realtimeSinceStartup;
        }

        public void Reset()
        {
            Drive.Rewind();
            Unapply();
            _primed = false;
            foreach (var target in Targets)
            {
                target.Offset = Vector3.zero;
                target.SpringVelocity = Vector3.zero;
            }
        }
    }
}
