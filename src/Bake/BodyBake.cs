// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;
using Row = Timeline.Interpolable;
using Keys = System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<float, Timeline.Keyframe>>;

namespace BakeShared
{
    /// <summary>
    /// Records bones while the timeline plays and writes them as Timeline keys.
    ///
    /// Two kinds of part. A KKPE part is a bone as it is DRAWN, with everything both plugins added on it, so one
    /// bake covers both and neither can disturb it later. An own-curve part is the plugin's own spring or sag.
    ///
    /// Every frame is recorded, at a fixed 60 a second of timeline time whatever the machine manages, and the
    /// keys are fitted afterwards (CurveFit), so accuracy is a promise about every frame.
    /// </summary>
    internal class BodyBake
    {
        internal static Action<string> LogWarning = _ => { }, LogInfo = _ => { };
        internal static void Warn(string text) => LogWarning(text);

        internal class Part
        {
            public Studio.ObjectCtrlInfo Oci;
            public ChaControl Character;
            public string Label;
            public Transform Bone;

            /// <summary>Set for an own-curve part: what to record, and the row it goes to.</summary>
            public Func<Vector3> Own;
            public Func<bool, Row> OwnRow;

            internal readonly List<double[]>[] Drawn = { new List<double[]>(), new List<double[]>(), new List<double[]>() };
            internal readonly bool[] Moved = new bool[3];
            internal string Edit = "";
            internal bool WasBaked;
            internal Dictionary<string, Row> Rows = new Dictionary<string, Row>();
        }

        private class Job
        {
            public Part Part;
            public int Channel;
            public CurveFit.Take Take;
            public double Tolerance;
            public List<CurveFit.Key> Keys;
            public double Worst;
        }

        private const int Fps = 60;
        private const float SettleSeconds = 5f;
        private const int Position = 0, Rotation = 1, Scale = 2;

        public bool Running { get; private set; }
        public string Status = "";
        public float Progress;

        private MonoBehaviour _host;
        private Coroutine _routine;
        private List<Part> _parts;
        private readonly Dictionary<Row, object> _before = new Dictionary<Row, object>();
        private readonly List<double> _times = new List<double>();
        private readonly List<float> _frameTimes = new List<float>();
        private int _captureWas, _sampled = -1;
        private bool _recording;

        /// <summary>
        /// Keys a scene's creator had on a row before a bake took it over, for this session. Shared by both
        /// plugins, so either one's Clear can give them back.
        /// </summary>
        private static Dictionary<object, object> Stash => BakeHub.Stash;

        /// <summary>
        /// The neck and head are the look-at's and often FK's: held by KKPE they are moved again afterwards, or
        /// their turn is refused. Our small movement on them stays live, and her gaze can still be changed.
        /// </summary>
        private static bool StaysLive(Transform bone) => bone != null && (bone.name == "cf_j_neck" || bone.name == "cf_j_head");

        /// <param name="accuracy">1 is 1 mm, 0.6 degrees and 1% of scale.</param>
        public void Begin(MonoBehaviour host, List<Part> parts, float accuracy, bool settle, string note)
        {
            if (Running) return;
            if (BakeHub.Busy) { Status = "another bake is running"; return; }
            if (parts.RemoveAll(p => p.Own == null && StaysLive(p.Bone)) > 0) note = (note.Length > 0 ? note + ", " : "") + "neck and head (they stay live)";
            if (parts.Count == 0) { Status = "nothing to bake" + (note.Length > 0 ? ": " + note : ""); return; }
            float duration = Timeline.Timeline.duration;
            if (duration <= 0.01f) { Status = "the timeline has no duration - set one in Timeline first"; return; }

            _host = host;
            _parts = parts;
            Running = true;
            BakeHub.Busy = true;
            Progress = 0f;
            _captureWas = Time.captureFramerate;
            _routine = host.StartCoroutine(Run(duration, Mathf.Max(0.01f, accuracy), settle, note));
        }

        /// <summary>Goes up with every bake that was written, and the KKPE bones that one wrote.</summary>
        public static int Serial { get; private set; }
        public static HashSet<Transform> LastBones { get; private set; } = new HashSet<Transform>();

        public void Cancel() { if (Running) Abort("cancelled"); }

        private void Abort(string why)
        {
            if (_routine != null && _host != null) _host.StopCoroutine(_routine);
            StopRecording();
            foreach (var kv in _before) PutBack(kv.Key, kv.Value);
            foreach (var p in _parts)
                if (p.WasBaked) BakeHub.Mark(p.Bone, p.Edit);
            Finish(why);
        }

        private void Finish(string status)
        {
            StopRecording();
            try { Timeline.Timeline.Stop(); Timeline.Timeline.Seek(0f); TimelineRows.Refresh(); }
            catch (Exception e) { Warn("Bake: Timeline would not stop cleanly: " + e.Message); }
            _before.Clear();
            _parts = null;
            Running = false;
            BakeHub.Busy = false;
            Status = status;
        }

        private void StopRecording()
        {
            if (_recording) Camera.onPreRender -= OnPreRender;
            _recording = false;
            Time.captureFramerate = _captureWas;
        }

        // --- before: the live motion has to be what plays ---

        private void Prepare()
        {
            _before.Clear();
            var rows = new Dictionary<Studio.ObjectCtrlInfo, Dictionary<Transform, Dictionary<string, Row>>>();
            foreach (var p in _parts)
            {
                if (p.Own != null)
                {
                    var own = p.OwnRow(false);
                    if (own != null) { _before[own] = Copy(own); own.keyframes.Clear(); }
                    continue;
                }

                if (!rows.TryGetValue(p.Oci, out var on)) rows[p.Oci] = on = TimelineRows.BoneRows(p.Oci);
                if (on.TryGetValue(p.Bone, out var mine)) p.Rows = mine;

                p.WasBaked = BakeHub.IsBaked(p.Bone);
                if (p.WasBaked)
                {
                    // The old bake steps out and what was there before it steps back in, so this records the
                    // live motion and not the last recording.
                    p.Edit = BakeHub.EditBefore(p.Bone);
                    foreach (var row in p.Rows.Values)
                    {
                        _before[row] = Copy(row);
                        PutBack(row, Stash.TryGetValue(row, out var was) ? was : null);
                    }
                    BakeHub.Unmark(p.Bone);
                    KkpeBridge.Release(p.Oci, p.Bone);
                    KkpeBridge.WriteEdit(p.Oci, p.Bone, p.Edit);
                }
                else
                {
                    // Not the channels a row plays: those are wherever the playhead happens to be.
                    p.Edit = string.Join(";", KkpeBridge.ReadEdit(p.Oci, p.Bone).Split(';')
                        .Where(e => e.Length > 0 && !(p.Rows.TryGetValue(ChannelId("prs".IndexOf(e[0])), out var r) && r.enabled && r.keyframes.Count > 0))
                        .ToArray());
                }
            }
        }

        private static string ChannelId(int channel)
            => channel == Position ? KkpeBridge.PositionId : channel == Rotation ? KkpeBridge.RotationId : KkpeBridge.ScaleId;

        /// <summary>A row's keys and whether it was on, in plain types: the other plugin has to read it too.</summary>
        private static object Copy(Row row) => new KeyValuePair<bool, Keys>(row.enabled, row.keyframes.ToList());

        private static void PutBack(Row row, object copy)
        {
            row.keyframes.Clear();
            if (!(copy is KeyValuePair<bool, Keys> was)) return;
            foreach (var kv in was.Value) row.keyframes[kv.Key] = kv.Value;
            row.enabled = was.Key;
        }

        // --- the take ---

        private void OnPreRender(Camera camera)
        {
            // The first camera's onPreRender: every plugin's onPreCull has run, so both sets of offsets are on
            // whichever plugin comes first.
            if (Time.frameCount == _sampled) return;
            _sampled = Time.frameCount;
            _frameTimes.Add(Timeline.Timeline.playbackTime);
            foreach (var p in _parts)
            {
                if (p.Own != null) { p.Drawn[0].Add(Numbers(p.Own())); continue; }
                if (p.Bone == null) continue;
                p.Drawn[Position].Add(Numbers(p.Bone.localPosition));
                var q = p.Bone.localRotation;
                p.Drawn[Rotation].Add(new double[] { q.x, q.y, q.z, q.w });
                p.Drawn[Scale].Add(Numbers(p.Bone.localScale));
            }
        }

        private static double[] Numbers(Vector3 v) => new double[] { v.x, v.y, v.z };

        /// <summary>
        /// At the end of the frame both plugins have taken their offsets off again, so what the bone holds now is
        /// the pose without them. A channel nobody moves by more than half of what may be off needs no row at all.
        /// </summary>
        private void CompareWithClean(float accuracy)
        {
            foreach (var p in _parts)
            {
                if (p.Own != null || p.Bone == null || p.Drawn[0].Count == 0) continue;
                if (!p.Moved[Position]) p.Moved[Position] = Apart(p.Drawn[Position], p.Bone.localPosition, 5e-4 * accuracy);
                if (!p.Moved[Scale]) p.Moved[Scale] = Apart(p.Drawn[Scale], p.Bone.localScale, 5e-3 * accuracy);
                if (!p.Moved[Rotation])
                {
                    var d = p.Drawn[Rotation][p.Drawn[Rotation].Count - 1];
                    p.Moved[Rotation] = Quaternion.Angle(new Quaternion((float)d[0], (float)d[1], (float)d[2], (float)d[3]), p.Bone.localRotation) > 0.3f * accuracy;
                }
            }
        }

        private static bool Apart(List<double[]> drawn, Vector3 clean, double by)
        {
            var d = drawn[drawn.Count - 1];
            return Math.Abs(d[0] - clean.x) > by || Math.Abs(d[1] - clean.y) > by || Math.Abs(d[2] - clean.z) > by;
        }

        private IEnumerator Run(float duration, float accuracy, bool settle, string note)
        {
            try { Prepare(); }
            catch (Exception e) { Warn("Bake: " + e); Abort("could not prepare the bake - see the log"); yield break; }

            _frameTimes.Clear();
            _sampled = -1;
            Time.captureFramerate = Fps;
            Status = settle ? "settling..." : "recording...";
            Timeline.Timeline.Stop();
            Timeline.Timeline.Seek(0f);
            yield return null;
            Timeline.Timeline.Play();
            Camera.onPreRender += OnPreRender;
            _recording = true;

            // Straight through the loop point without stopping: with a settle pass at least one lap is thrown away,
            // and the next starts with the motion its end left behind. A short loop needs several before Squish's
            // sag comes round to the same place.
            int laps = settle ? 1 + Mathf.Max(1, Mathf.CeilToInt(SettleSeconds / duration)) : 1, wraps = 0, stuck = 0, first = 0, end = -1;
            float previous = -1f;
            while (end < 0)
            {
                yield return new WaitForEndOfFrame();
                if (_frameTimes.Count == 0)
                {
                    if (++stuck > 300) { Abort("no camera is drawing, so there is nothing to record"); yield break; }
                    continue;
                }
                float now = _frameTimes[_frameTimes.Count - 1];
                if (!Timeline.Timeline.isPlaying) { Abort("playback was stopped, so the bake was cancelled"); yield break; }
                stuck = Mathf.Abs(now - previous) < 1e-6f ? stuck + 1 : 0;
                if (stuck > 300) { Abort("the timeline is not moving"); yield break; }

                if (previous >= 0f && now < previous - 1e-4f)
                {
                    wraps++;
                    if (wraps == laps) end = _frameTimes.Count - 1;
                    else { first = _frameTimes.Count - 1; if (wraps == laps - 1) Status = "recording..."; }
                }
                previous = now;
                if (wraps == laps - 1) CompareWithClean(accuracy);
                Progress = Mathf.Clamp01((wraps + now / duration) / laps) * 0.95f;
            }
            StopRecording();
            Timeline.Timeline.Pause();
            Status = "fitting curves...";
            yield return null;

            var jobs = new List<Job>();
            try { MakeJobs(jobs, first, end, duration, accuracy); }
            catch (Exception e) { Warn("Bake: " + e); Abort("the recording could not be read - see the log"); yield break; }

            int left = jobs.Count;
            string failed = null;
            foreach (var job in jobs)
            {
                var j = job;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { j.Keys = CurveFit.Fit(j.Take, j.Tolerance); j.Worst = CurveFit.Worst(j.Take, j.Keys); }
                    catch (Exception e) { failed = e.ToString(); }
                    finally { Interlocked.Decrement(ref left); }
                });
            }
            while (Interlocked.CompareExchange(ref left, 0, 0) > 0) yield return null;
            if (failed != null) { Warn("Bake: " + failed); Abort("the curves could not be fitted - see the log"); yield break; }

            Write(jobs, end - first, note);
        }

        private void MakeJobs(List<Job> jobs, int first, int end, float duration, float accuracy)
        {
            int n = end - first;
            _times.Clear();
            _times.Add(0);
            for (int i = first; i < end; i++) _times.Add(_frameTimes[i]);
            _times.Add(duration);
            // The first frame after a wrap can sit on 0 exactly.
            bool atZero = _times.Count > 2 && _times[1] < 1e-4;

            foreach (var p in _parts)
                for (int c = 0; c < 3; c++)
                {
                    if (p.Own != null ? c > 0 : p.Bone == null || !p.Moved[c]) continue;
                    var all = p.Drawn[c];
                    if (all.Count < end + 1 || n < 2) continue;

                    var v = new List<double[]> { null };
                    for (int i = first; i < end; i++) v.Add(all[i]);
                    v.Add(null);
                    Seam(v, first > 0 ? all[first - 1] : null, all[end], first > 0 ? _frameTimes[first - 1] - duration : 0, _frameTimes[end] + duration);

                    var t = new List<double>(_times);
                    if (atZero) { t.RemoveAt(1); v.RemoveAt(1); }
                    jobs.Add(new Job
                    {
                        Part = p, Channel = c,
                        Take = new CurveFit.Take { T = t.ToArray(), V = v.ToArray(), Turn = p.Own == null && c == Rotation },
                        Tolerance = accuracy * (p.Own != null || c == Position ? 0.001 : c == Rotation ? 0.6 : 0.01),
                    });
                }
        }

        /// <summary>
        /// The values at exactly 0 and at the end, which no frame lands on. When the take loops they are one
        /// value, so playback joins itself; when it doesn't, the nearest frame's.
        /// </summary>
        private void Seam(List<double[]> v, double[] before, double[] after, double beforeTime, double afterTime)
        {
            int last = v.Count - 1;
            double step = 0;
            for (int i = 2; i < last; i++) step = Math.Max(step, Gap(v[i - 1], v[i]));

            bool loops = Gap(v[last - 1], after) <= Math.Max(3 * step, 1e-6);
            if (!loops) { v[0] = v[1]; v[last] = v[last - 1]; return; }

            double t = _times[last - 1], u = afterTime > t ? (_times[last] - t) / (afterTime - t) : 0;
            v[last] = Blend(v[last - 1], after, u);
            v[0] = v[last];
            if (before == null || Gap(before, v[1]) > Math.Max(3 * step, 1e-6)) v[0] = v[1];
        }

        private static double Gap(double[] a, double[] b)
        {
            double plus = 0, minus = 0;
            for (int i = 0; i < a.Length; i++) { plus += (a[i] - b[i]) * (a[i] - b[i]); minus += (a[i] + b[i]) * (a[i] + b[i]); }
            return Math.Sqrt(a.Length == 4 ? Math.Min(plus, minus) : plus);
        }

        private static double[] Blend(double[] a, double[] b, double u)
        {
            double dot = 0;
            for (int i = 0; i < a.Length; i++) dot += a[i] * b[i];
            double s = a.Length == 4 && dot < 0 ? -1 : 1, len = 0;
            var r = new double[a.Length];
            for (int i = 0; i < a.Length; i++) { r[i] = a[i] + (s * b[i] - a[i]) * u; len += r[i] * r[i]; }
            if (a.Length == 4) for (int i = 0; i < 4; i++) r[i] /= Math.Sqrt(len);
            return r;
        }

        // --- after ---

        private void Write(List<Job> jobs, int frames, string note)
        {
            int curves = 0, keys = 0;
            double mm = 0, deg = 0;
            var bones = new HashSet<Transform>();
            var who = new HashSet<ChaControl>();
            var touched = new HashSet<Row>();
            try
            {
                foreach (var job in jobs)
                {
                    var p = job.Part;
                    Row row;
                    string error = null;
                    if (p.Own != null) row = p.OwnRow(true);
                    else if (!p.Rows.TryGetValue(ChannelId(job.Channel), out row))
                        row = TimelineRows.Add(p.Oci, ChannelId(job.Channel), p.Bone, out error);
                    if (row == null) { Warn("Bake: no curve for '" + p.Label + "': " + (error ?? "Timeline refused it")); continue; }

                    // A creator's own keys, taken over for the first time.
                    if (p.Own == null && !p.WasBaked && row.keyframes.Count > 0) Stash[row] = Copy(row);

                    row.keyframes.Clear();
                    row.enabled = true;
                    touched.Add(row);
                    var v = job.Take.V;
                    TimelineRows.Write(row, job.Keys, s => job.Take.Turn
                        ? (object)new Quaternion((float)v[s][0], (float)v[s][1], (float)v[s][2], (float)v[s][3])
                        : new Vector3((float)v[s][0], (float)v[s][1], (float)v[s][2]));

                    curves++;
                    keys += job.Keys.Count;
                    if (job.Take.Turn) deg = Math.Max(deg, job.Worst);
                    else if (job.Channel == Position) mm = Math.Max(mm, job.Worst * 1000);
                    who.Add(p.Character);
                    if (p.Own == null) bones.Add(p.Bone);
                }
                foreach (var p in _parts)
                    if (bones.Contains(p.Bone)) BakeHub.Mark(p.Bone, p.Edit);
                LastBones = bones;
                Serial++;
            }
            catch (Exception e)
            {
                Warn("Bake: " + e);
                foreach (var row in touched) if (!_before.ContainsKey(row)) PutBack(row, Stash.TryGetValue(row, out var was) ? was : null);
                Abort("writing the keys failed - see the log");
                return;
            }

            // Channels the old bake keyed and the new one doesn't need keep no old keys: Prepare emptied them.
            string text = curves == 0
                ? "nothing moved, so nothing was written"
                : "baked " + who.Count + " character(s): " + keys + " keyframes on " + curves + " curves (" + frames +
                  " frames recorded, at most " + mm.ToString("0.00") + " mm and " + deg.ToString("0.0") + "\u00b0 off)";
            if (note.Length > 0) text += "   skipped " + note;
            LogInfo("Bake: " + text);
            Progress = 1f;
            Finish(text);
        }

        /// <summary>
        /// Takes a bake off these bones: the keys go, KKPE lets go, and what was there before (a hand-made KKPE
        /// edit, or the creator's keys if the scene hasn't been reloaded since) comes back.
        /// </summary>
        public static int Clear(Studio.ObjectCtrlInfo oci, IEnumerable<Transform> bones)
        {
            int n = 0;
            var rows = TimelineRows.Installed ? TimelineRows.BoneRows(oci) : new Dictionary<Transform, Dictionary<string, Row>>();
            foreach (var bone in bones.Distinct().ToList())
            {
                if (!BakeHub.IsBaked(bone)) continue;
                if (rows.TryGetValue(bone, out var mine))
                    foreach (var row in mine.Values)
                    {
                        PutBack(row, Stash.TryGetValue(row, out var was) ? was : null);
                        Stash.Remove(row);
                    }
                Release(oci, bone);
                n++;
            }
            // Timeline ignores a seek to where it already is.
            if (n > 0) { Timeline.Timeline.Seek(Timeline.Timeline.playbackTime + 1e-5f); TimelineRows.Refresh(); }
            return n;
        }

        /// <summary>KKPE lets go of the bone, and the hand-made edit from before the bake comes back.</summary>
        public static bool Release(Studio.ObjectCtrlInfo oci, Transform bone)
        {
            string edit = BakeHub.EditBefore(bone);
            BakeHub.Unmark(bone);
            bool held = KkpeBridge.Release(oci, bone);
            KkpeBridge.WriteEdit(oci, bone, edit);
            return held;
        }
    }
}
