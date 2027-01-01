// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Globalization;
using BakeShared;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// One slap, as a Timeline key holds it. The key's time is the moment the hand lands.
    ///
    /// Its own type and not a Vector3, so nothing that looks for movements in Timeline takes the row for one.
    /// </summary>
    internal struct Slap
    {
        /// <summary>Degrees around her: 0 straight from behind, 90 from her outer side, -90 from between the cheeks.</summary>
        public float Around;
        /// <summary>Degrees: 90 swung straight up from below, -90 straight down from above.</summary>
        public float Up;
        public float Strength;

        public Slap(float around, float up, float strength) { Around = around; Up = up; Strength = strength; }

        /// <summary>Where the hand is going, in her hips' space. <paramref name="outward"/> is +1 or -1 along x, away from the other cheek.</summary>
        public Vector3 Way(float outward)
        {
            float a = Around * Mathf.Deg2Rad, u = Up * Mathf.Deg2Rad;
            return new Vector3(-outward * Mathf.Sin(a) * Mathf.Cos(u), Mathf.Sin(u), Mathf.Cos(a) * Mathf.Cos(u));
        }
    }

    /// <summary>
    /// What slaps do to one character: the struck cheek jumps along the hand's way, flattens against it and wobbles; the
    /// other cheek, the thigh and the waist feel some of it.
    ///
    /// A layer of its own beside hits and the old drives. Like a hit it is a formula of the time since the key, so a
    /// moment of the timeline looks the same played, scrubbed or exported. It only ever moves bones, never the IK:
    /// what a KKPE bake can hold is all there is.
    /// </summary>
    internal class SlapLayer
    {
        public const string LeftId = "slap.L", RightId = "slap.R";

        // --- settings, for all slaps on her ---

        public float Amount = 1f, Speed = 5f, Settle = 0.14f;
        /// <summary>How much everything but the struck cheek moves along.</summary>
        public float Spread = 1f;
        private const float Rise = 0.03f;
        private HitShape Shape => new HitShape { Rise = Rise, Speed = Speed, Bounce = 1f, Settle = Settle };

        // --- the hand in the window: what Test, Add key and Timeline's own new keys use ---

        public Slap Hand = new Slap(30f, 15f, 1f);
        public bool HandRight;

        /// <summary>What one bone does for a slap on the left cheek; '*' stands for the struck side, '/' for the other.</summary>
        private class Part
        {
            public string Bone;
            public float Share, Delay, Push, Turn, Squash;
        }

        // The three butt bones hang on each other, so the cheek's 29 mm and 22 degrees are spread over them.
        private static readonly Part[] Table =
        {
            new Part { Bone = "cf_d_siri01_*", Share = 1f, Delay = 0f, Push = 14f, Turn = 10f, Squash = 14f },
            new Part { Bone = "cf_s_siri_*", Share = 1f, Delay = 0.012f, Push = 9f, Turn = 7f, Squash = 16f },
            new Part { Bone = "cf_j_siri_*_01", Share = 1f, Delay = 0.025f, Push = 6f, Turn = 5f, Squash = 10f },
            new Part { Bone = "cf_d_siri01_/", Share = 0.22f, Delay = 0.03f, Push = 14f, Turn = 10f, Squash = 14f },
            new Part { Bone = "cf_s_siri_/", Share = 0.22f, Delay = 0.042f, Push = 9f, Turn = 7f, Squash = 16f },
            new Part { Bone = "cf_j_siri_/_01", Share = 0.22f, Delay = 0.055f, Push = 6f, Turn = 5f, Squash = 10f },
            new Part { Bone = "cf_s_thigh01_*", Share = 0.3f, Delay = 0.03f, Push = 16f, Turn = 0f, Squash = 18f },
            new Part { Bone = "cf_d_thigh02_*", Share = 0.2f, Delay = 0.06f, Push = 14f, Turn = 0f, Squash = 16f },
            new Part { Bone = "cf_s_waist02", Share = 0.2f, Delay = 0.04f, Push = 14f, Turn = 0f, Squash = 10f },
            new Part { Bone = "cf_s_waist01", Share = 0.14f, Delay = 0.07f, Push = 14f, Turn = 0f, Squash = 10f },
        };

        private struct Link { public JiggleRig.Target Target; public Part Part; public bool Struck; }

        private readonly JiggleRig _rig;
        /// <summary>What each part of the table is on her, for a slap on the left and on the right.</summary>
        private readonly List<Link>[] _links = { new List<Link>(), new List<Link>() };
        private readonly float[] _outward = { -1f, 1f };

        public SlapLayer(JiggleRig rig) => _rig = rig;

        public void Build()
        {
            for (int side = 0; side < 2; side++)
            {
                _links[side].Clear();
                foreach (var p in Table)
                {
                    string bone = p.Bone.Replace('*', side == 0 ? 'L' : 'R').Replace('/', side == 0 ? 'R' : 'L');
                    var target = _rig.TargetByBone(bone);
                    if (target != null) _links[side].Add(new Link { Target = target, Part = p, Struck = p.Share == 1f });
                }
            }
            // Which way is outward is read off the body rather than assumed.
            var l = _rig.TargetByBone("cf_d_siri01_L")?.Bone;
            var r = _rig.TargetByBone("cf_d_siri01_R")?.Bone;
            if (l == null || r == null || _rig.Driver == null) return;
            float x = Vector3.Dot(l.position - r.position, _rig.Driver.right);
            _outward[0] = x < 0f ? -1f : 1f;
            _outward[1] = -_outward[0];
        }

        // --- the keys ---

        private readonly Timeline.Interpolable[] _rows = new Timeline.Interpolable[2];
        private float _nextLook;

        private void Look()
        {
            if (Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.25f;
            _rows[0] = _rows[1] = null;
            if (!TimelineAccess.Installed) return;
            var oci = TimelineAccess.OciFor(_rig.Character);
            if (oci == null) return;
            foreach (var row in Timeline.Timeline.GetAllInterpolables(false))
            {
                if (row == null || row.oci != oci || row.owner != JiggleInterpolables.Owner) continue;
                if (row.id == LeftId) _rows[0] = row;
                else if (row.id == RightId) _rows[1] = row;
            }
        }

        /// <summary>A key was just written by the window: seen at once.</summary>
        public void Forget() => _nextLook = 0f;

        public int Count(int side) => _rows[side] != null && _rows[side].enabled ? _rows[side].keyframes.Count : 0;

        // --- a slap now, with nothing playing ---

        private struct TestSlap { public float At; public Slap Slap; public bool Right; }
        private readonly List<TestSlap> _tests = new List<TestSlap>();
        public void Test() => _tests.Add(new TestSlap { At = Time.time, Slap = Hand, Right = HandRight });

        /// <summary>The bones slaps move with the keys there are now.</summary>
        public void AddBones(List<Transform> list)
        {
            if (Amount == 0f) return;
            for (int side = 0; side < 2; side++)
            {
                bool on = Count(side) > 0;
                foreach (var t in _tests) on |= t.Right == (side == 1);
                if (!on) continue;
                foreach (var l in _links[side])
                    if (l.Target.Bone != null && (l.Struck || Spread != 0f) && !list.Contains(l.Target.Bone)) list.Add(l.Target.Bone);
            }
        }

        // --- what they do at this moment ---

        private struct Felt { public float Age, Power; public Vector3 Way; }
        private readonly List<Felt>[] _felt = { new List<Felt>(), new List<Felt>() };

        /// <summary>Works out the slaps' share of every target. Nothing here remembers the frame before.</summary>
        public void Work(float amount)
        {
            Look();
            foreach (var t in _rig.Targets) { t.SlapOffset = t.SlapScale = Vector3.zero; t.SlapTurn = Quaternion.identity; t.SlapPush = Vector3.zero; t.SlapMuch = t.SlapMm = t.SlapDegrees = t.SlapSquash = 0f; }
            for (int i = _tests.Count - 1; i >= 0; i--) if (Time.time - _tests[i].At > 6f) _tests.RemoveAt(i);
            amount *= Amount;
            if (amount == 0f || _rig.Driver == null || _tests.Count == 0 && Count(0) + Count(1) == 0) return;

            var shape = Shape;
            var hips = _rig.Driver.rotation;
            // The longest any part lags behind the contact.
            float life = shape.Life + 0.1f;
            bool any = false;
            for (int side = 0; side < 2; side++)
            {
                _felt[side].Clear();
                Gather(side, life);
                if (_felt[side].Count == 0) continue;
                any = true;
                _felt[side].Sort((a, b) => a.Age.CompareTo(b.Age));
                foreach (var link in _links[side])
                {
                    float share = link.Struck ? 1f : link.Part.Share * Spread;
                    if (share == 0f || link.Target.Bone == null) continue;
                    Feel(link, _felt[side], share, shape);
                }
            }
            if (!any) return;

            foreach (var t in _rig.Targets)
            {
                float size = t.SlapPush.magnitude;
                if (t.Bone == null || size < 1e-5f) continue;
                var way = t.SlapPush / size * Mathf.Sign(t.SlapMuch);
                float much = Mathf.Sign(t.SlapMuch) * size * amount;
                var parent = t.Bone.parent;
                t.SlapOffset = parent.InverseTransformDirection(way) * (t.SlapMm * 0.001f * much);

                if (t.SlapDegrees != 0f)
                {
                    // A slap from the side swings the cheek around, one from below tips it up; one straight on does neither.
                    var turn = parent.InverseTransformDirection(Vector3.Cross(hips * Lever, way)) * (t.SlapDegrees * much);
                    float degrees = turn.magnitude;
                    if (degrees > 1e-3f)
                    {
                        var own = t.Bone.localRotation;
                        t.SlapTurn = Quaternion.Inverse(own) * Quaternion.AngleAxis(degrees, turn / degrees) * own;
                    }
                }
                t.SlapScale = JiggleRig.Flatter(t.Bone, way, t.SlapSquash * 0.01f * much);
            }
        }

        private static readonly Vector3 Lever = new Vector3(0f, 0f, -1f);

        /// <summary>The slaps still felt on one cheek, newest first after sorting.</summary>
        private void Gather(int side, float life)
        {
            var hips = _rig.Driver.rotation;
            foreach (var t in _tests)
                if (t.Right == (side == 1)) _felt[side].Add(new Felt { Age = Time.time - t.At, Power = t.Slap.Strength, Way = hips * t.Slap.Way(_outward[side]) });
            if (Count(side) == 0) return;

            float now = TimelineClock.PlaybackTime, duration = TimelineAccess.Duration;
            bool wraps = duration > 0f && Loops;
            foreach (var kv in _rows[side].keyframes)
            {
                if (!(kv.Value.value is Slap s) || s.Strength == 0f) continue;
                float age = now - kv.Key;
                if (wraps)
                {
                    if (kv.Key >= duration) continue;
                    for (age = Mathf.Repeat(age, duration); age < life; age += duration) _felt[side].Add(new Felt { Age = age, Power = s.Strength, Way = hips * s.Way(_outward[side]) });
                }
                else if (age >= 0f && age < life) _felt[side].Add(new Felt { Age = age, Power = s.Strength, Way = hips * s.Way(_outward[side]) });
            }
        }

        /// <summary>Timeline plays round and round, so a slap near the end rings on past it, unless what hits her says it's no loop.</summary>
        private bool Loops
        {
            get
            {
                bool any = false;
                foreach (var s in _rig.Sources)
                {
                    if (!_rig.Hitting || !s.On || s.Hits.Count == 0) continue;
                    if (s.Loops) return true;
                    any = true;
                }
                return !any;
            }
        }

        /// <summary>
        /// A new slap takes over from the last while it rises instead of adding to it, or a quick row of them would
        /// build up without end. One that is only felt in passing takes over as little as it moves.
        /// </summary>
        private static void Feel(Link link, List<Felt> felt, float share, HitShape shape)
        {
            var t = link.Target;
            float left = 1f;
            foreach (var f in felt)
            {
                float age = f.Age - link.Part.Delay, r = shape.At(age) * f.Power * share * left;
                t.SlapPush += f.Way * r;
                t.SlapMuch += r;
                left *= 1f - shape.Rising(Mathf.Max(0f, age)) * Mathf.Min(1f, share);
                if (left <= 0f) break;
            }
            t.SlapMm = link.Part.Push;
            t.SlapDegrees = link.Part.Turn;
            t.SlapSquash = link.Part.Squash;
        }

        // --- slaps in a KKPE bake ---

        /// <summary>The slaps as they were when the bake on her cheeks was made; null with no bake.</summary>
        public string InBake;
        public bool Baked { get; private set; }
        /// <summary>The bake no longer plays the keys as they are.</summary>
        public bool Changed => Baked && InBake != null && InBake != Print();

        private int _serial = BodyBake.Serial;

        /// <summary>A few times a second.</summary>
        public void WatchBake()
        {
            bool was = Baked;
            Baked = false;
            foreach (var l in _links[0]) Baked |= l.Struck && BakeHub.IsBaked(l.Target.Bone);
            foreach (var l in _links[1]) Baked |= l.Struck && BakeHub.IsBaked(l.Target.Bone);
            if (BakeHub.Busy) return;
            if (_serial != BodyBake.Serial)
            {
                // Baked over an earlier bake: the slaps are in it as they are now.
                _serial = BodyBake.Serial;
                for (int side = 0; side < 2; side++)
                    foreach (var l in _links[side]) if (l.Struck && BodyBake.LastBones.Contains(l.Target.Bone)) InBake = null;
            }
            if (!Baked) InBake = null;
            else if (InBake == null) InBake = Print();
        }

        /// <summary>Rounded, because a saved scene brings a key's time back with a digit less.</summary>
        private string Print()
        {
            var c = CultureInfo.InvariantCulture;
            string N(float x) => (Mathf.Round(x * 1000f) / 1000f).ToString("0.###", c);
            int hash = 17, n = 0;
            void Add(string s) { unchecked { foreach (char ch in s) hash = hash * 31 + ch; hash = hash * 31 + 7; } }
            for (int side = 0; side < 2; side++)
            {
                if (Count(side) == 0) continue;
                Add("side" + side);
                foreach (var kv in _rows[side].keyframes)
                    if (kv.Value.value is Slap s) { Add(N(kv.Key)); Add(N(s.Around)); Add(N(s.Up)); Add(N(s.Strength)); n++; }
            }
            if (n > 0) { Add(N(Amount)); Add(N(Speed)); Add(N(Settle)); Add(N(Spread)); }
            return n + "." + hash.ToString(c);
        }

        public void CopyFrom(SlapLayer o)
        {
            Amount = o.Amount; Speed = o.Speed; Settle = o.Settle; Spread = o.Spread;
            Hand = o.Hand; HandRight = o.HandRight; InBake = o.InBake;
        }
    }
}
