// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using UnityEngine;

namespace Jiggle
{
    /// <summary>One contact: when, which way it pushes, and how hard next to the others of its source.</summary>
    internal struct Hit
    {
        public float Time;
        public Vector3 Direction;
        public float Power;
    }

    /// <summary>
    /// Finds the contacts in a movement: where the striker is, relative to what it strikes, over time.
    ///
    /// A contact is the end of a push in, not a keyframe: the moment the last few percent of the stroke are left,
    /// which is when two bodies meet in scenes keyed by hand (the keys for the flesh start about 10 ms before the
    /// hips are deepest). Everything is measured against the strokes around it, so a slow deep part and a fast
    /// shallow part of one timeline both work with no setting.
    /// </summary>
    internal static class HitFinder
    {
        /// <summary>Share of the stroke done at contact.</summary>
        private const float Contact = 0.93f;
        /// <summary>A turn counts once it goes back this share of the strokes around it.</summary>
        private const float Turn = 0.2f;
        /// <summary>Faster than this between two samples is a cut or a jump, not a thrust (m/s).</summary>
        private const float Cut = 15f;
        private const float SmallestStroke = 0.003f;

        /// <param name="p">Striker minus struck, in any frame that stays put.</param>
        /// <param name="known">False when p's origin means nothing (no partner): the contact is then the end of
        /// the faster half of the stroke.</param>
        /// <param name="ignore">Strokes smaller than this share of the ones around them are not hits.</param>
        public static List<Hit> Find(float[] t, Vector3[] p, float duration, bool known, bool flip, float ignore, out bool loops)
        {
            var hits = new List<Hit>();
            int n = t.Length;
            loops = false;
            if (n < 8) return hits;

            float reach = 0f;
            for (int i = 1; i < n; i++) reach = Mathf.Max(reach, (p[i] - p[0]).magnitude);
            // A quick thrust covers a good part of its way between the last frame and the first: that still joins up,
            // as long as it is no faster there than elsewhere.
            float fastest = 0f, gap = (p[n - 1] - p[0]).magnitude;
            for (int i = 1; i < n; i++) fastest = Mathf.Max(fastest, (p[i] - p[i - 1]).magnitude / Mathf.Max(1e-4f, t[i] - t[i - 1]));
            loops = duration > 0f && (gap < 0.15f * reach + 0.002f || gap < 0.35f * reach && gap <= 1.2f * fastest * Mathf.Max(0f, duration - t[n - 1] + t[0]));

            if (loops)
            {
                // Two laps, and the hits of the middle of them: no edge to treat specially.
                var t2 = new float[2 * n]; var p2 = new Vector3[2 * n];
                for (int i = 0; i < n; i++) { t2[i] = t[i]; t2[n + i] = t[i] + duration; p2[i] = p2[n + i] = p[i]; }
                t = t2; p = p2; n *= 2;
            }

            var speeds = new List<float>();
            for (int a = 0; a < n;)
            {
                int b = a + 1;
                while (b < n && (p[b] - p[b - 1]).magnitude <= Cut * Mathf.Max(1e-4f, t[b] - t[b - 1])) b++;
                if (b - a >= 8) Segment(t, p, a, b, known, flip, ignore, hits, speeds);
                a = b;
            }

            if (loops)
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    var h = hits[i];
                    if (h.Time < duration * 0.5f || h.Time >= duration * 1.5f) { hits.RemoveAt(i); speeds.RemoveAt(i); continue; }
                    h.Time = Mathf.Repeat(h.Time, duration);
                    hits[i] = h;
                }

            if (hits.Count > 0)
            {
                var sorted = new List<float>(speeds);
                sorted.Sort();
                float median = Mathf.Max(1e-4f, sorted[sorted.Count / 2]);
                for (int i = 0; i < hits.Count; i++) { var h = hits[i]; h.Power = Mathf.Clamp(speeds[i] / median, 0.2f, 2.5f); hits[i] = h; }
            }
            hits.Sort((x, y) => x.Time.CompareTo(y.Time));
            return hits;
        }

        private static void Segment(float[] t, Vector3[] p, int a, int b, bool known, bool flip, float ignore, List<Hit> hits, List<float> speeds)
        {
            int n = b - a;
            var axis = MainDirection(p, a, b);
            var x = new float[n];
            var d = new float[n];
            for (int i = 0; i < n; i++) { x[i] = Vector3.Dot(p[a + i], axis); d[i] = p[a + i].magnitude; }

            // The distance itself where it says enough, because the direction may turn over a long timeline; the
            // main direction where the striker mostly slides past.
            float together = 0f, mx = 0f, md = 0f;
            for (int i = 0; i < n; i++) { mx += x[i]; md += d[i]; }
            mx /= n; md /= n;
            for (int i = 0; i < n; i++) together += (x[i] - mx) * (d[i] - md);
            bool closer = known ? together >= 0f : !FasterDown(t, x, a, n);
            if (known && Range(d, 0, n) > 0.6f * Range(x, 0, n)) x = d;
            else if (known ? !closer : closer) for (int i = 0; i < n; i++) x[i] = -x[i];
            if (flip) for (int i = 0; i < n; i++) x[i] = -x[i];

            // The strokes around each moment: highest and lowest within a second and a half, in quarter seconds.
            var around = Around(t, x, a, n, 1.5f);

            int hi = 0, lo = 0;
            bool falling = false;
            for (int i = 1; i <= n; i++)
            {
                bool last = i == n;
                float turn = last ? 0f : Mathf.Max(SmallestStroke * 0.5f, Turn * around[i]);
                if (!falling)
                {
                    if (last) break;
                    if (x[i] > x[hi]) hi = i;
                    if (x[hi] - x[i] > turn) { falling = true; lo = i; }
                    continue;
                }
                if (!last && x[i] < x[lo]) lo = i;
                if (!last && x[i] - x[lo] <= turn) continue;
                if (last && lo == n - 1) break;       // still pushing in when the timeline ends

                float stroke = x[hi] - x[lo];
                if (stroke >= Mathf.Max(SmallestStroke, ignore * around[lo])) Add(t, p, a, x, hi, lo, stroke, hits, speeds, flip);
                falling = false;
                hi = Mathf.Min(i, n - 1);
            }
        }

        private static void Add(float[] t, Vector3[] p, int a, float[] x, int hi, int lo, float stroke, List<Hit> hits, List<float> speeds, bool flip)
        {
            float time = At(t, x, a, hi, lo, x[lo] + (1f - Contact) * stroke, out var there, p);
            At(t, x, a, hi, lo, x[lo] + 0.5f * stroke, out var before, p);
            float speed = 0f;
            for (int i = hi + 1; i <= lo; i++) speed = Mathf.Max(speed, (x[i - 1] - x[i]) / Mathf.Max(1e-4f, t[a + i] - t[a + i - 1]));
            var way = there - before;
            float length = way.magnitude;
            if (length < 1e-6f) return;
            hits.Add(new Hit { Time = time, Direction = way / length, Power = 1f });
            speeds.Add(speed);
        }

        private static float At(float[] t, float[] x, int a, int hi, int lo, float level, out Vector3 where, Vector3[] p)
        {
            for (int i = hi + 1; i <= lo; i++)
                if (x[i] <= level)
                {
                    float k = Mathf.Clamp01((x[i - 1] - level) / Mathf.Max(1e-9f, x[i - 1] - x[i]));
                    where = Vector3.Lerp(p[a + i - 1], p[a + i], k);
                    return Mathf.Lerp(t[a + i - 1], t[a + i], k);
                }
            where = p[a + lo];
            return t[a + lo];
        }

        private static float Range(float[] x, int from, int to)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = from; i < to; i++) { lo = Mathf.Min(lo, x[i]); hi = Mathf.Max(hi, x[i]); }
            return hi - lo;
        }

        private static float[] Around(float[] t, float[] x, int a, int n, float seconds)
        {
            float step = Mathf.Max(1e-3f, (t[a + n - 1] - t[a]) / (n - 1));
            int block = Mathf.Max(1, Mathf.RoundToInt(0.25f / step)), m = (n + block - 1) / block, side = Mathf.CeilToInt(seconds / (block * step));
            var lo = new float[m]; var hi = new float[m];
            for (int k = 0; k < m; k++)
            {
                lo[k] = float.MaxValue; hi[k] = float.MinValue;
                for (int i = k * block; i < Mathf.Min(n, (k + 1) * block); i++) { lo[k] = Mathf.Min(lo[k], x[i]); hi[k] = Mathf.Max(hi[k], x[i]); }
            }
            var r = new float[m];
            for (int k = 0; k < m; k++)
            {
                float l = float.MaxValue, h = float.MinValue;
                for (int j = Mathf.Max(0, k - side); j <= Mathf.Min(m - 1, k + side); j++) { l = Mathf.Min(l, lo[j]); h = Mathf.Max(h, hi[j]); }
                r[k] = h - l;
            }
            var each = new float[n];
            for (int i = 0; i < n; i++) each[i] = r[i / block];
            return each;
        }

        private static bool FasterDown(float[] t, float[] x, int a, int n)
        {
            float down = 0f, up = 0f, dt = 0f, ut = 0f;
            for (int i = 1; i < n; i++)
            {
                float s = x[i] - x[i - 1], h = t[a + i] - t[a + i - 1];
                if (Mathf.Abs(s) < 1e-6f) continue;
                if (s < 0f) { down -= s; dt += h; } else { up += s; ut += h; }
            }
            return down / Mathf.Max(1e-4f, dt) >= up / Mathf.Max(1e-4f, ut);
        }

        /// <summary>The direction the movement mostly runs along.</summary>
        private static Vector3 MainDirection(Vector3[] p, int a, int b)
        {
            var mean = Vector3.zero;
            for (int i = a; i < b; i++) mean += p[i];
            mean /= b - a;
            float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            for (int i = a; i < b; i++)
            {
                var v = (p[i] - mean) * 100f;
                xx += v.x * v.x; xy += v.x * v.y; xz += v.x * v.z; yy += v.y * v.y; yz += v.y * v.z; zz += v.z * v.z;
            }
            var d = xx >= yy && xx >= zz ? new Vector3(xx, xy, xz) : yy >= zz ? new Vector3(xy, yy, yz) : new Vector3(xz, yz, zz);
            for (int k = 0; k < 24; k++)
            {
                float m = Mathf.Max(Mathf.Abs(d.x), Mathf.Max(Mathf.Abs(d.y), Mathf.Abs(d.z)));
                if (m <= 1e-12f) return Vector3.forward;
                d /= m;
                d = new Vector3(xx * d.x + xy * d.y + xz * d.z, xy * d.x + yy * d.y + yz * d.z, xz * d.x + yz * d.y + zz * d.z);
            }
            float len = Mathf.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
            return len > 1e-12f ? d / len : Vector3.forward;
        }
    }
}
