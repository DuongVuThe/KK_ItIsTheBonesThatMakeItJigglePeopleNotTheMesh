// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BakeShared;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// Something that hits a character: a keyframe row (the man's hips, a folder that carries him), or an object
    /// itself, watched while it moves. Watching is what follows a thrust built from several layered folders, an
    /// animation, or anything else no single row holds.
    /// </summary>
    internal class HitSource
    {
        internal enum Area { Pelvis, Mouth }

        public bool On = true;
        public Area Where = Area.Pelvis;
        public float Strength = 1f;
        /// <summary>Seconds later (or earlier) than the contact found.</summary>
        public float Offset;
        public bool Flip;
        /// <summary>The row moves her, not him: she comes to meet it, so the push is the other way.</summary>
        public bool HerOwn;
        /// <summary>How much a faster thrust hits harder.</summary>
        public float BySpeed = 0.5f;
        public float Ignore = 0.35f;

        /// <summary>A row by what it is, not by Timeline's handle (that changes with every load).</summary>
        public bool IsRow;
        public int ObjectKey = -1;
        public string Owner = "", Id = "", Parameter = "", Label = "";
        /// <summary>The bone to watch when not a row; empty for the object itself.</summary>
        public string Bone = "";

        public readonly List<Hit> Hits = new List<Hit>();
        public bool Loops;
        public string Note = "";

        // --- finding what it points at ---

        private Studio.ObjectCtrlInfo _oci;
        private Timeline.Interpolable _row;
        private Transform _point;
        private float _nextLook;
        private int _print;

        public static HitSource FromRow(Timeline.Interpolable row, JiggleRig rig)
        {
            var s = new HitSource
            {
                IsRow = true, Owner = row.owner ?? "", Id = row.id ?? "", Parameter = ParameterName(row),
                Label = string.IsNullOrEmpty(row.alias) ? row.name : row.alias,
                ObjectKey = JiggleDrive.StudioKeyOf(row.oci),
            };
            s.HerOwn = (row.oci as Studio.OCIChar)?.charInfo == rig.Character;
            return s;
        }

        public static HitSource FromObject(Studio.ObjectCtrlInfo oci)
        {
            var cha = oci as Studio.OCIChar;
            return new HitSource
            {
                ObjectKey = JiggleDrive.StudioKeyOf(oci), Bone = cha != null ? "cf_j_hips" : "",
                Label = cha != null ? cha.charInfo.fileParam.fullname + "'s hips" : oci.treeNodeObject != null ? oci.treeNodeObject.textName : "object",
            };
        }

        /// <summary>Which bone or handle of the object a row moves. Without it every hand and foot of a man is one name.</summary>
        private static string ParameterName(Timeline.Interpolable row)
        {
            var t = Moved(row);
            return t != null ? t.name : "";
        }

        /// <summary>The transform a row moves, or null when it isn't a position.</summary>
        internal static Transform Moved(Timeline.Interpolable row)
        {
            if (row.parameter is Studio.GuideObject guide) return guide.transformTarget;
            return KkpeBridge.BoneOf(row.parameter) ?? row.oci?.guideObject?.transformTarget;
        }

        private void Look()
        {
            if (Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.5f;

            var studio = Singleton<Studio.Studio>.Instance;
            if (studio?.dicObjectCtrl == null || !studio.dicObjectCtrl.TryGetValue(ObjectKey, out var oci)) { _oci = null; _point = null; _row = null; return; }
            if (oci != _oci || !IsRow && _point == null)
            {
                _oci = oci;
                _point = null;
                _row = null;
                var cha = (oci as Studio.OCIChar)?.charInfo;
                if (cha != null && Bone.Length > 0) BakeHub.BonesOf(cha).TryGetValue(Bone, out _point);
                if (_point == null) _point = oci.guideObject?.transformTarget;
            }
            if (!IsRow || !TimelineAccess.Installed) return;
            var rows = Timeline.Timeline.GetAllInterpolables(false);
            _row = rows.FirstOrDefault(r => r != null && r.oci == oci && r.owner == Owner && r.id == Id && ParameterName(r) == Parameter);
            _frame = _row != null ? Moved(_row)?.parent : null;
        }

        public void Forget() { _nextLook = 0f; _print = 0; _oci = null; }

        // --- a row: all of its hits at once, from the curve ---

        private void ReadRow(JiggleRig rig)
        {
            if (_row == null) { Note = "its row is not in Timeline"; Hits.Clear(); return; }
            float duration = TimelineAccess.Duration;
            int print = 17 * _row.keyframes.Count + duration.GetHashCode() + (Flip ? 3 : 0) + (HerOwn ? 7 : 0) + Ignore.GetHashCode();
            foreach (var kv in _row.keyframes)
                print = print * 31 + kv.Key.GetHashCode() + (kv.Value.value?.GetHashCode() ?? 0) + kv.Value.curve.length * 5;
            if (print == _print) return;
            _print = print;

            Hits.Clear();
            var keys = _row.keyframes.ToList();
            if (keys.Count < 2 || !(keys[0].Value.value is Vector3) || duration <= 0f) { Note = "that row doesn't hold a movement"; return; }

            const float rate = 120f;
            int n = Mathf.CeilToInt(duration * rate) + 1;
            var t = new float[n]; var v = new Vector3[n];
            int at = 0;
            for (int i = 0; i < n; i++)
            {
                t[i] = Mathf.Min(duration, i / rate);
                while (at + 1 < keys.Count && keys[at + 1].Key <= t[i]) at++;
                var a = keys[at];
                if (t[i] <= a.Key || at + 1 == keys.Count) { v[i] = (Vector3)a.Value.value; continue; }
                var b = keys[at + 1];
                v[i] = Vector3.LerpUnclamped((Vector3)a.Value.value, (Vector3)b.Value.value, a.Value.curve.Evaluate((t[i] - a.Key) / (b.Key - a.Key)));
            }

            // A row on a folder says how things move, not where the man is: what it moves is taken to be him, from
            // where he stands now.
            var frame = Frame();
            var man = Partner(rig);
            var anchor = rig.Anchor(Where);
            bool known = man != null && anchor != null;
            var origin = Vector3.zero;
            if (known)
            {
                float now = Mathf.Clamp(TimelineClock.PlaybackTime, 0f, duration);
                var gap = frame.InverseTransformVector(man.position - anchor.position);
                origin = gap - (HerOwn ? -1f : 1f) * v[Mathf.Min(n - 1, Mathf.RoundToInt(now * rate))];
            }
            for (int i = 0; i < n; i++) v[i] = origin + (HerOwn ? -v[i] : v[i]);

            Hits.AddRange(HitFinder.Find(t, v, duration, known, Flip, Ignore, out Loops));
            Note = Hits.Count > 0 ? Hits.Count + " hits" : "no thrusts found in that row";
            JigglePlugin.Log.LogInfo("Jiggle: " + Note + " in '" + Label + "' for '" + rig.Name + "'" + (Loops ? ", looping." : "."));
        }

        /// <summary>The space the hits' directions are in: the row's own, or her hips.</summary>
        private Transform _frame;
        private Transform Frame() => _frame;

        /// <summary>Whoever this row most likely moves: its own character, or the nearest other one.</summary>
        private Transform Partner(JiggleRig rig)
        {
            var cha = (_oci as Studio.OCIChar)?.charInfo;
            if (cha != null && cha != rig.Character) return BakeHub.BonesOf(cha).TryGetValue(JiggleBones.DriverBone, out var hips) ? hips : null;
            return Nearest(rig.Character);
        }

        /// <summary>The hips of the character nearest to this one, a man before a woman.</summary>
        internal static Transform Nearest(ChaControl to) => NearestCharacter(to, out var hips) != null ? hips : null;

        internal static Studio.OCIChar NearestCharacter(ChaControl to, out Transform hips)
        {
            hips = null;
            Studio.OCIChar found = null;
            float best = float.MaxValue;
            var studio = Singleton<Studio.Studio>.Instance;
            if (to == null || studio?.dicObjectCtrl == null || !BakeHub.BonesOf(to).TryGetValue(JiggleBones.DriverBone, out var here)) return null;
            foreach (var oci in studio.dicObjectCtrl.Values)
            {
                var c = (oci as Studio.OCIChar)?.charInfo;
                if (c == null || c == to || !BakeHub.BonesOf(c).TryGetValue(JiggleBones.DriverBone, out var h)) continue;
                float d = (h.position - here.position).magnitude + (c.sex == 0 ? 0f : 1000f);
                if (d < best) { best = d; hips = h; found = (Studio.OCIChar)oci; }
            }
            return found;
        }

        // --- an object: watched while the timeline plays ---

        private const float Bins = 60f;
        private Vector3[] _seen;
        private bool[] _has;
        private int _filled, _lastBin = -1;
        /// <summary>Two laps found different hits: what moves is not tied to the timeline (a Studio animation).</summary>
        private bool _loose;
        private int _learned;

        private readonly List<Hit> _live = new List<Hit>();
        private readonly List<KeyValuePair<float, float>> _recent = new List<KeyValuePair<float, float>>();
        private Vector3 _lastP;
        private float _lastTime = -1f, _peak, _high;
        private bool _armed;

        private bool Learned => _learned > 0 && !_loose;

        public void Watch(JiggleRig rig)
        {
            Look();
            if (IsRow) { ReadRow(rig); return; }

            var anchor = rig.Anchor(Where);
            if (_point == null || anchor == null) { Note = "what it follows is not in the scene"; return; }

            // In her own frame and without the rock we added ourselves, or each hit would soften the next.
            var p = Quaternion.Inverse(rig.HipsRotation) * (_point.position - (anchor.position - rig.RockNow));

            if (TimelineClock.IsPlaying) Learn(p);
            else _lastBin = -1;
            Live(p);

            Note = Learned ? Hits.Count + " hits" : TimelineClock.IsPlaying && !_loose ? "watching the first lap" : "following live";
        }

        private void Learn(Vector3 p)
        {
            float duration = TimelineAccess.Duration;
            int n = Mathf.Max(2, Mathf.RoundToInt(duration * Bins));
            if (duration <= 0f || n > 60 * 60 * 30) return;
            if (_seen == null || _seen.Length != n) { _seen = new Vector3[n]; _has = new bool[n]; _filled = 0; _lastBin = -1; }

            int bin = Mathf.Clamp(Mathf.RoundToInt(TimelineClock.PlaybackTime * Bins), 0, n - 1);
            if (_lastBin >= 0 && bin < _lastBin - 2)
            {
                if (_filled >= 0.9f * n) Lap(duration, n);
                System.Array.Clear(_has, 0, n);
                _filled = 0;
                _lastBin = -1;
            }
            // Bins a slower frame stepped over.
            if (_lastBin >= 0 && bin - _lastBin > 1 && bin - _lastBin <= 6)
                for (int k = _lastBin + 1; k < bin; k++) Put(k, Vector3.Lerp(_seen[_lastBin], p, (k - _lastBin) / (float)(bin - _lastBin)));
            Put(bin, p);
            _lastBin = bin;
        }

        private void Put(int bin, Vector3 p)
        {
            if (!_has[bin]) { _has[bin] = true; _filled++; }
            _seen[bin] = p;
        }

        private void Lap(float duration, int n)
        {
            var t = new List<float>(); var p = new List<Vector3>();
            for (int i = 0; i < n; i++) if (_has[i]) { t.Add(i / Bins); p.Add(_seen[i]); }
            var found = HitFinder.Find(t.ToArray(), p.ToArray(), duration, true, Flip, Ignore, out bool loops);

            // The list only changes when the hits did: a frame's difference between two laps must not make an
            // export differ from what was watched.
            // One doubtful touch among a hundred that comes and goes is not a different movement either.
            int kept = found.Count(f => Hits.Any(h => Mathf.Abs(Mathf.DeltaAngle(f.Time / duration * 360f, h.Time / duration * 360f)) / 360f * duration < 1.5f / Bins));
            bool same = Mathf.Max(found.Count, Hits.Count) - kept <= 0.1f * Hits.Count;
            if (same && _learned > 0) { _loose = false; _learned = 2; return; }
            _loose = _learned > 0 && !_edited;
            _edited = false;
            _learned = 1;
            Loops = loops;
            Hits.Clear();
            Hits.AddRange(found);
        }

        private bool _edited;
        /// <summary>A setting that changes which hits count was moved: the next lap may differ from the last.</summary>
        public void Edited() { _edited = true; _print = 0; }

        /// <summary>
        /// Hits as they happen, for a first lap, a scene without a timeline, or motion that isn't tied to it. Late
        /// by a frame or two: the stroke has to slow down before it can be known to end.
        /// </summary>
        private void Live(Vector3 p)
        {
            // Dragging the playhead moves everything, and none of it is a thrust.
            float at = TimelineClock.PlaybackTime;
            bool scrubbed = !TimelineClock.IsPlaying && at != _lastAt;
            _lastAt = at;
            float now = Time.time, dt = now - _lastTime, d = p.magnitude * (Flip ? -1f : 1f);
            var step = p - _lastP;
            _lastP = p;
            _lastTime = now;
            if (dt <= 0f) return;
            if (scrubbed || dt > 0.2f || step.magnitude > 15f * dt) { _recent.Clear(); _armed = false; _high = d; _peak = 0f; return; }

            float was = _recent.Count > 0 ? _recent[_recent.Count - 1].Value : d;
            _recent.Add(new KeyValuePair<float, float>(now, d));
            while (_recent.Count > 0 && now - _recent[0].Key > 2f) _recent.RemoveAt(0);
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var r in _recent) { lo = Mathf.Min(lo, r.Value); hi = Mathf.Max(hi, r.Value); }

            float speed = (was - d) / dt;
            if (d >= _high || !_armed && speed <= 0f) { _high = d; _peak = 0f; _armed = true; }
            if (!_armed) return;
            _peak = Mathf.Max(_peak, speed);
            if (_high - d > Mathf.Max(0.008f, 0.5f * (hi - lo)) && speed < 0.35f * _peak && step.magnitude > 0f)
            {
                _live.Add(new Hit { Time = now, Direction = _way.sqrMagnitude > 0f ? _way.normalized : step.normalized, Power = 1f });
                while (_live.Count > 8) _live.RemoveAt(0);
                if (!TimelineClock.IsPlaying) _untimed = now;
                _armed = false;
                _way = Vector3.zero;
            }
            else if (speed > 0f) _way = _way * 0.7f + step;
        }
        private Vector3 _way;
        private float _lastAt = -1f;
        /// <summary>When something last hit her with the timeline standing still.</summary>
        private float _untimed = -99f;

        /// <summary>One hit now, along the last one's direction, so the feel can be tuned with nothing moving.</summary>
        public void Test(JiggleRig rig)
        {
            var way = Hits.Count > 0 ? Direction(Hits[0], rig) : Vector3.zero;
            if (way == Vector3.zero)
            {
                var man = Nearest(rig.Character);
                way = man != null ? (rig.Anchor(Where).position - man.position).normalized : rig.HipsRotation * Vector3.forward;
            }
            _tests.Add(new Hit { Time = Time.time, Direction = way, Power = 1f });
        }
        private readonly List<Hit> _tests = new List<Hit>();

        private Vector3 Direction(Hit h, JiggleRig rig)
        {
            var frame = IsRow ? Frame() : null;
            if (IsRow && frame == null) return Vector3.zero;
            return IsRow ? frame.TransformDirection(h.Direction) : rig.HipsRotation * h.Direction;
        }

        // --- what a part feels ---

        private struct Felt { public float Age; public Vector3 Way; public float Power; }
        private static readonly List<Felt> _felt = new List<Felt>();

        /// <summary>
        /// Adds this source's push on something reached <paramref name="delay"/> after a contact.
        ///
        /// A new hit takes over from the last one while it rises, instead of adding to what still rings of it.
        /// Added up, a rhythm near the ring's own speed would build and build; flesh that is struck again doesn't.
        /// </summary>
        public void Push(JiggleRig rig, float delay, ref Vector3 push, ref float amount)
        {
            if (!On || Strength == 0f) return;
            var shape = rig.Shape;
            _felt.Clear();

            float now = Time.time;
            for (int i = _tests.Count - 1; i >= 0; i--)
            {
                if (now - _tests[i].Time > 6f) { _tests.RemoveAt(i); continue; }
                Feel(now - _tests[i].Time - delay, _tests[i].Direction, 1f, shape);
            }

            bool live = !IsRow && (!Learned || !TimelineClock.IsPlaying && now - _untimed < 2f);
            if (live)
                foreach (var h in _live) Feel(now - h.Time - Offset - delay, rig.HipsRotation * h.Direction, 1f, shape);
            else
            {
                float t = TimelineClock.PlaybackTime, duration = TimelineAccess.Duration;
                foreach (var h in Hits)
                {
                    float age = t - h.Time - Offset - delay, power = Mathf.Lerp(1f, h.Power, BySpeed);
                    if (Loops && duration > 0f)
                        for (age = Mathf.Repeat(age, duration); age < shape.Life; age += duration) Feel(age, Direction(h, rig), power, shape);
                    else Feel(age, Direction(h, rig), power, shape);
                }
            }
            if (_felt.Count == 0) return;

            _felt.Sort((a, b) => a.Age.CompareTo(b.Age));
            float left = 1f;
            foreach (var f in _felt)
            {
                float r = shape.At(f.Age) * f.Power * Strength * left;
                push += f.Way * r;
                amount += r;
                left *= 1f - shape.Rising(f.Age);
                if (left <= 0f) break;
            }
        }

        private static void Feel(float age, Vector3 way, float power, HitShape shape)
        {
            if (age > 0f && age < shape.Life) _felt.Add(new Felt { Age = age, Way = way, Power = power });
        }

        /// <summary>Seconds since the last hit, for the window's light.</summary>
        public float SinceHit()
        {
            float best = float.MaxValue, now = Time.time;
            foreach (var h in _tests) best = Mathf.Min(best, now - h.Time);
            if (!IsRow && !Learned) { foreach (var h in _live) best = Mathf.Min(best, now - h.Time); return best; }
            foreach (var h in Hits) { float a = TimelineClock.PlaybackTime - h.Time - Offset; if (a >= 0f) best = Mathf.Min(best, a); }
            return best;
        }

        // --- with the scene ---

        private const char Sep = '\u001f';

        public string Save()
        {
            var c = CultureInfo.InvariantCulture;
            string F(float x) => x.ToString("R", c);
            return string.Join(Sep.ToString(), new[]
            {
                On ? "1" : "0", ((int)Where).ToString(c), F(Strength), F(Offset), Flip ? "1" : "0", HerOwn ? "1" : "0", F(BySpeed), F(Ignore),
                IsRow ? "1" : "0", ObjectKey.ToString(c), Owner, Id, Parameter, Label, Bone, Loops ? "1" : "0",
                IsRow || !Learned ? "" : string.Join(";", Hits.Select(h => F(h.Time) + "," + F(h.Direction.x) + "," + F(h.Direction.y) + "," + F(h.Direction.z) + "," + F(h.Power)).ToArray()),
            });
        }

        public static HitSource Load(string text, System.Func<int, int> key)
        {
            var f = text.Split(Sep);
            if (f.Length < 17) return null;
            var c = CultureInfo.InvariantCulture;
            float P(string s, float fallback) => float.TryParse(s, NumberStyles.Float, c, out float v) ? v : fallback;
            var h = new HitSource
            {
                On = f[0] == "1", Where = f[1] == "1" ? Area.Mouth : Area.Pelvis, Strength = P(f[2], 1f), Offset = P(f[3], 0f), Flip = f[4] == "1",
                HerOwn = f[5] == "1", BySpeed = P(f[6], 0.5f), Ignore = P(f[7], 0.35f), IsRow = f[8] == "1",
                ObjectKey = int.TryParse(f[9], NumberStyles.Integer, c, out int k) ? key(k) : -1,
                Owner = f[10], Id = f[11], Parameter = f[12], Label = f[13], Bone = f[14], Loops = f[15] == "1",
            };
            // What was learned comes along, so an export right after loading already has its first lap.
            foreach (var one in f[16].Split(';'))
            {
                var v = one.Split(',');
                if (v.Length == 5) h.Hits.Add(new Hit { Time = P(v[0], 0f), Direction = new Vector3(P(v[1], 0f), P(v[2], 0f), P(v[3], 0f)), Power = P(v[4], 1f) });
            }
            if (h.Hits.Count > 0) h._learned = 1;
            return h;
        }

        public HitSource Copy() => Load(Save(), k => k);
    }

    /// <summary>
    /// How flesh answers one hit over time: up fast, then back through rest and out. A formula of the time since
    /// the hit and nothing else, so a moment of the timeline always looks the same: played, scrubbed or exported.
    /// </summary>
    internal struct HitShape
    {
        /// <summary>Seconds to the peak.</summary>
        public float Rise;
        /// <summary>Swings a second.</summary>
        public float Speed;
        /// <summary>0 comes back without passing rest, 1 rings.</summary>
        public float Bounce;
        /// <summary>How fast the ringing dies: 0.1 long, 0.5 short.</summary>
        public float Settle;

        public float Life
        {
            get
            {
                float w = 2f * Mathf.PI * Mathf.Max(0.1f, Speed);
                return Mathf.Max(0.01f, Rise) + Mathf.Min(6f, 5f / (w * Mathf.Clamp(Settle, 0.03f, 0.95f)));
            }
        }

        public float Rising(float age)
        {
            float u = Mathf.Clamp01(age / Mathf.Max(0.01f, Rise));
            return u * u * (3f - 2f * u);
        }

        public float At(float age)
        {
            if (age <= 0f) return 0f;
            float b = age - Mathf.Max(0.01f, Rise);
            if (b < 0f) return Rising(age);
            float w = 2f * Mathf.PI * Mathf.Max(0.1f, Speed), z = Mathf.Clamp(Settle, 0.03f, 0.95f), wd = w * Mathf.Sqrt(1f - z * z);
            float ring = Mathf.Exp(-z * w * b) * (Mathf.Cos(wd * b) + z * w / wd * Mathf.Sin(wd * b));
            float back = Mathf.Exp(-w * b) * (1f + w * b);
            // Down to nothing at the end of its life, not cut off.
            float end = Mathf.Clamp01((Life - age) / (0.2f * Life));
            return Mathf.LerpUnclamped(back, ring, Bounce) * end;
        }
    }
}
