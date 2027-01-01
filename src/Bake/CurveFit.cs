// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;

namespace BakeShared
{
    /// <summary>
    /// Turns a take (one value per recorded frame) into as few Timeline keyframes as possible.
    ///
    /// Timeline eases from one key to the next with a curve that may have many points and may go past 1, and
    /// KKPE applies it unclamped. So one pair of keys can hold a swing past rest and back, which is how a
    /// hit is keyed by hand: the shape sits in the curve, not in extra keys. Between two keys the value
    /// only ever moves along the straight line (or the turn) from one to the other, so a stretch can be one pair
    /// of keys when its samples lie on that line, and the easing is then their position along it.
    ///
    /// Plain maths on doubles, no Unity calls: it runs on worker threads.
    /// </summary>
    internal static class CurveFit
    {
        internal struct Knot { public double X, Y, M; }

        internal class Key
        {
            public float Time;
            /// <summary>Index of the recorded frame whose value the key holds.</summary>
            public int Sample;
            /// <summary>Easing to the next key; null for a straight line.</summary>
            public Knot[] Ease;
        }

        internal class Take
        {
            public double[] T;
            /// <summary>3 numbers a frame, or 4 (x y z w) for a rotation.</summary>
            public double[][] V;
            public bool Turn;
        }

        private const int MaxKnots = 5;
        private const int Window = 100;
        private const int Grid = 5;

        /// <param name="tolerance">Metres, scale units or degrees: the most any recorded frame may be off.</param>
        internal static List<Key> Fit(Take take, double tolerance)
        {
            int n = take.T.Length;
            var keys = new List<Key>();
            if (n == 0) return keys;
            if (n == 1) { keys.Add(new Key { Time = (float)take.T[0], Sample = 0 }); return keys; }
            tolerance = Math.Max(tolerance, take.Turn ? 0.01 : 1e-6);

            var at = Candidates(take, tolerance);
            int m = at.Count;
            var cost = new double[m];
            var from = new int[m];
            var ease = new Knot[m][];
            for (int j = 1; j < m; j++) { cost[j] = double.MaxValue; from[j] = -1; }

            for (int i = 0; i < m; i++)
            {
                if (cost[i] == double.MaxValue) continue;

                // A stretch that stands still can be any length; it is not limited to the window.
                int still = i;
                for (int j = i + 1; j < m; j++)
                {
                    bool same = true;
                    for (int s = at[j - 1] + 1; s <= at[j] && same; s++) same = Distance(take, at[i], s) <= tolerance;
                    if (!same) break;
                    still = j;
                }

                for (int j = i + 1; j < m; j++)
                {
                    bool inWindow = at[j] - at[i] <= Window;
                    if (!inWindow && j > still) break;
                    if (cost[i] + 1.0 >= cost[j]) continue;

                    Knot[] e;
                    if (at[j] - at[i] == 1) e = null;
                    else if (!Stretch(take, at[i], at[j], tolerance, out e)) continue;

                    // A key costs far more than a point on a curve, but fewer points is still nicer to edit.
                    double c = cost[i] + 1.0 + (e == null ? 0.0 : 0.02 * e.Length);
                    if (c < cost[j]) { cost[j] = c; from[j] = i; ease[j] = e; }
                }
            }

            var path = new List<int>();
            for (int j = m - 1; j > 0; j = from[j]) path.Add(j);
            path.Add(0);
            path.Reverse();
            for (int k = 0; k < path.Count; k++)
                keys.Add(new Key
                {
                    Time = (float)take.T[at[path[k]]],
                    Sample = at[path[k]],
                    Ease = k + 1 < path.Count ? ease[path[k + 1]] : null,
                });
            return keys;
        }

        /// <summary>The largest distance between a recorded frame and what the keys play there.</summary>
        internal static double Worst(Take take, List<Key> keys)
        {
            double worst = 0;
            for (int k = 0; k + 1 < keys.Count; k++)
            {
                int a = keys[k].Sample, b = keys[k + 1].Sample;
                for (int s = a + 1; s < b; s++)
                    worst = Math.Max(worst, Off(take, a, b, s, Ease(keys[k].Ease, (take.T[s] - take.T[a]) / (take.T[b] - take.T[a]))));
            }
            return worst;
        }

        /// <summary>Where a key may sit: every turning point, and a regular grid between them.</summary>
        private static List<int> Candidates(Take take, double tolerance)
        {
            int n = take.T.Length;
            var mark = new bool[n];
            mark[0] = mark[n - 1] = true;
            for (int i = Grid; i < n; i += Grid) mark[i] = true;
            for (int c = 0; c < take.V[0].Length; c++)
                for (int i = 1; i < n - 1; i++)
                {
                    double a = take.V[i][c] - take.V[i - 1][c], b = take.V[i + 1][c] - take.V[i][c];
                    if (a * b < 0 || (a == 0) != (b == 0)) mark[i] = true;
                }
            var list = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (!mark[i]) continue;
                // Where not even one step of the grid fits, every frame may hold a key: from one frame to the next
                // always fits, so there is always a way through.
                if (list.Count > 0 && i - list[list.Count - 1] > 1 && !Stretch(take, list[list.Count - 1], i, tolerance, out _))
                    for (int k = list[list.Count - 1] + 1; k < i; k++) list.Add(k);
                list.Add(i);
            }
            return list;
        }

        private static bool Stretch(Take take, int a, int b, double tol, out Knot[] ease)
        {
            ease = null;
            int n = b - a;
            double span = Delta(take, a, b, out double dx, out double dy, out double dz);

            if (span <= tol)
            {
                // Both ends (nearly) the same value: the line has no length to ease along.
                for (int s = a + 1; s < b; s++)
                    if (Off(take, a, b, s, (take.T[s] - take.T[a]) / (take.T[b] - take.T[a])) > tol) return false;
                return true;
            }

            var x = new double[n + 1];
            var y = new double[n + 1];
            double back = 1.0 / (span * span), start = take.T[a], length = take.T[b] - take.T[a];
            for (int s = 0; s <= n; s++)
            {
                x[s] = (take.T[a + s] - start) / length;
                Delta(take, a, a + s, out double px, out double py, out double pz);
                double u = (px * dx + py * dy + pz * dz) * back;
                double ox = px - u * dx, oy = py - u * dy, oz = pz - u * dz;
                if (ox * ox + oy * oy + oz * oz > tol * tol) return false;
                // Beyond this the curve would be a wild multiple of a tiny step between the keys.
                if (u > 4 || u < -3) return false;
                y[s] = u;
            }
            y[0] = 0; y[n] = 1;

            var knots = new List<int> { 0, n };
            while (true)
            {
                var k = Tangents(x, y, knots);
                double worst = 0; int where = -1;
                for (int s = 1; s < n; s++)
                {
                    double off = Off(take, a, b, a + s, Ease(k, x[s]));
                    if (off > worst) { worst = off; where = s; }
                }
                if (worst <= tol) { ease = Straight(k) ? null : k; return true; }
                if (knots.Count >= MaxKnots || where < 0 || knots.Contains(where)) return false;
                knots.Add(where);
                knots.Sort();
            }
        }

        private static bool Straight(Knot[] k)
            => k.Length == 2 && Math.Abs(k[0].M - 1) < 1e-3 && Math.Abs(k[1].M - 1) < 1e-3;

        /// <summary>The slope at every point that brings the curve closest to the samples (least squares).</summary>
        private static Knot[] Tangents(double[] x, double[] y, List<int> at)
        {
            int k = at.Count;
            var knots = new Knot[k];
            for (int i = 0; i < k; i++) { knots[i].X = x[at[i]]; knots[i].Y = y[at[i]]; }

            var A = new double[k, k + 1];
            for (int i = 0; i + 1 < k; i++)
            {
                double x0 = knots[i].X, h = knots[i + 1].X - x0;
                for (int s = at[i] + 1; s < at[i + 1]; s++)
                {
                    double u = (x[s] - x0) / h, u2 = u * u, u3 = u2 * u;
                    double rest = y[s] - (2 * u3 - 3 * u2 + 1) * knots[i].Y - (3 * u2 - 2 * u3) * knots[i + 1].Y;
                    double p = (u3 - 2 * u2 + u) * h, q = (u3 - u2) * h;
                    A[i, i] += p * p; A[i, i + 1] += p * q; A[i, k] += p * rest;
                    A[i + 1, i] += p * q; A[i + 1, i + 1] += q * q; A[i + 1, k] += q * rest;
                }
            }
            // A faint pull towards the plain slope, so a point with no samples around it still has an answer.
            for (int i = 0; i < k; i++)
            {
                int lo = Math.Max(0, i - 1), hi = Math.Min(k - 1, i + 1);
                double plain = (knots[hi].Y - knots[lo].Y) / (knots[hi].X - knots[lo].X);
                A[i, i] += 1e-9; A[i, k] += 1e-9 * plain;
            }
            for (int c = 0; c < k; c++)
            {
                int best = c;
                for (int r = c + 1; r < k; r++) if (Math.Abs(A[r, c]) > Math.Abs(A[best, c])) best = r;
                if (best != c) for (int j = 0; j <= k; j++) { double t = A[c, j]; A[c, j] = A[best, j]; A[best, j] = t; }
                for (int r = 0; r < k; r++)
                {
                    if (r == c) continue;
                    double f = A[r, c] / A[c, c];
                    for (int j = c; j <= k; j++) A[r, j] -= f * A[c, j];
                }
            }
            for (int i = 0; i < k; i++) knots[i].M = A[i, k] / A[i, i];
            return knots;
        }

        /// <summary>The same Hermite curve Unity's AnimationCurve plays.</summary>
        internal static double Ease(Knot[] k, double x)
        {
            if (k == null) return x;
            int i = 0;
            while (i + 2 < k.Length && x >= k[i + 1].X) i++;
            double h = k[i + 1].X - k[i].X, u = (x - k[i].X) / h, u2 = u * u, u3 = u2 * u;
            return (2 * u3 - 3 * u2 + 1) * k[i].Y + (u3 - 2 * u2 + u) * h * k[i].M + (3 * u2 - 2 * u3) * k[i + 1].Y + (u3 - u2) * h * k[i + 1].M;
        }

        private static double Distance(Take take, int a, int b) => Delta(take, a, b, out _, out _, out _);

        /// <summary>From frame a to frame b: the step, or for a rotation the turn (axis times degrees).</summary>
        private static double Delta(Take take, int a, int b, out double x, out double y, out double z)
        {
            var p = take.V[a]; var q = take.V[b];
            if (!take.Turn) { x = q[0] - p[0]; y = q[1] - p[1]; z = q[2] - p[2]; return Math.Sqrt(x * x + y * y + z * z); }
            return Between(p, q[0], q[1], q[2], q[3], out x, out y, out z);
        }

        private static double Between(double[] p, double qx, double qy, double qz, double qw, out double x, out double y, out double z)
        {
            double a = -p[0], b = -p[1], c = -p[2], d = p[3];
            x = d * qx + a * qw + b * qz - c * qy;
            y = d * qy - a * qz + b * qw + c * qx;
            z = d * qz + a * qy - b * qx + c * qw;
            double w = d * qw - a * qx - b * qy - c * qz;
            if (w < 0) { x = -x; y = -y; z = -z; w = -w; }
            double s = Math.Sqrt(x * x + y * y + z * z);
            double angle = 2 * Math.Atan2(s, w) * 180 / Math.PI;
            double k = s > 1e-9 ? angle / s : 2 * 180 / Math.PI;
            x *= k; y *= k; z *= k;
            return angle;
        }

        /// <summary>How far frame s is from the value played when the easing from a to b stands at u.</summary>
        private static double Off(Take take, int a, int b, int s, double u)
        {
            var p = take.V[a]; var q = take.V[b]; var v = take.V[s];
            if (!take.Turn)
            {
                double x = p[0] + (q[0] - p[0]) * u - v[0], y = p[1] + (q[1] - p[1]) * u - v[1], z = p[2] + (q[2] - p[2]) * u - v[2];
                return Math.Sqrt(x * x + y * y + z * z);
            }
            double dot = p[0] * q[0] + p[1] * q[1] + p[2] * q[2] + p[3] * q[3], sign = 1;
            if (dot < 0) { dot = -dot; sign = -1; }
            double f, g;
            if (dot > 0.9999995) { f = 1 - u; g = u; }
            else { double t = Math.Acos(dot), si = Math.Sin(t); f = Math.Sin((1 - u) * t) / si; g = Math.Sin(u * t) / si; }
            g *= sign;
            var m = new[] { p[0] * f + q[0] * g, p[1] * f + q[1] * g, p[2] * f + q[2] * g, p[3] * f + q[3] * g };
            double len = Math.Sqrt(m[0] * m[0] + m[1] * m[1] + m[2] * m[2] + m[3] * m[3]);
            for (int i = 0; i < 4; i++) m[i] /= len;
            return Between(m, v[0], v[1], v[2], v[3], out _, out _, out _);
        }
    }
}
