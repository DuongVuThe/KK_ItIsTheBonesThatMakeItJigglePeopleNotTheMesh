// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BakeShared;
using UnityEngine;
using Row = Timeline.Interpolable;

namespace Rhythm
{
    /// <summary>What a pair has in Timeline now, and what was in its place before.</summary>
    internal class Written
    {
        internal class Was { public bool Existed; public string Keys = ""; }

        /// <summary>By who * 5 + handle; missing where nothing was written.</summary>
        public readonly Dictionary<int, Was> Before = new Dictionary<int, Was>();
        public readonly List<Vector2> Ranges = new List<Vector2>();
        /// <summary>The written keys, to notice hand edits.</summary>
        public int Print;

        public bool Has(int who, int handle) => Before.ContainsKey(who * 5 + handle);
        public bool Covers(float t) => Ranges.Any(r => t >= r.x - KeyWriter.Near && t <= r.y + KeyWriter.Near);
    }

    /// <summary>
    /// Turns the movement into normal Timeline keys on Studio's own handle rows, the ones that are keyed by hand:
    /// a key where the movement turns, the shape between two of them in the key's easing curve.
    /// </summary>
    internal static class KeyWriter
    {
        public const float Near = 0.0005f;
        /// <summary>Metres off at most. A circle is made of short straight lines, and finer ones only cost keys.</summary>
        private const double Tolerance = 0.0005, Round = 0.001;
        private const int Samples = 16;

        /// <summary>The stretches of the timeline that belong to the pair, neighbours joined.</summary>
        public static List<Vector2> Ranges(Pair pair)
        {
            var list = new List<Vector2>();
            for (int i = 0; i < pair.Sections.Count; i++)
            {
                if (pair.Sections[i].Style == Style.None) continue;
                float a = pair.Sections[i].Start, b = pair.End(i);
                if (list.Count > 0 && Mathf.Abs(list[list.Count - 1].y - a) < Near) list[list.Count - 1] = new Vector2(list[list.Count - 1].x, b);
                else list.Add(new Vector2(a, b));
            }
            return list;
        }

        private static bool Within(List<Vector2> ranges, float t)
        {
            for (int i = 0; i < ranges.Count; i++) if (t >= ranges[i].x - Near && t <= ranges[i].y + Near) return true;
            return false;
        }

        /// <summary>
        /// Keys of someone else in the stretches that would be written, and a number that changes with any of ours.
        /// Rounded, because a saved scene brings numbers back a digit shorter. Plain loops: a long scene has tens of
        /// thousands of keys, and the window looks again and again.
        /// </summary>
        public static int Look(Pair pair, out int others)
        {
            others = 0;
            int print = 17;
            if (!TimelineRows.Installed) return print;
            var ranges = Ranges(pair);
            for (int w = 0; w < 2; w++)
                for (int h = 0; h < 5; h++)
                {
                    var row = Find(pair, w, h);
                    if (row == null) continue;
                    bool mine = pair.Mine(w, h);
                    var times = row.keyframes.Keys;
                    var keys = row.keyframes.Values;
                    for (int i = 0; i < times.Count; i++)
                    {
                        float t = times[i];
                        if (!mine || !Within(pair.Keys.Ranges, t)) { if (Within(ranges, t)) others++; continue; }
                        if (!(keys[i].value is Vector3 v)) continue;
                        unchecked
                        {
                            print = print * 31 + w * 5 + h;
                            print = print * 31 + Mathf.RoundToInt(t * 500f + 0.213f);
                            print = print * 31 + Mathf.RoundToInt(v.x * 2000f + 0.217f) + 7 * Mathf.RoundToInt(v.y * 2000f + 0.217f) + 49 * Mathf.RoundToInt(v.z * 2000f + 0.217f);
                            print = print * 31 + keys[i].curve.length;
                        }
                    }
                }
            return print;
        }

        /// <summary>Whether keys move these handles, so where they stand now is no pose of the user's.</summary>
        public static bool Keyed(Pair pair)
        {
            if (!TimelineRows.Installed) return false;
            for (int w = 0; w < 2; w++) for (int h = 0; h < 5; h++) if (Find(pair, w, h)?.keyframes.Count > 0) return true;
            return false;
        }

        private static Row Find(Pair pair, int who, int handle)
            => TimelineRows.HandleRow(pair.Who[who], Handles.Of(pair.Who[who], handle));

        /// <summary>Writes every section. Returns what to tell the user.</summary>
        public static string Write(Pair pair)
        {
            if (!TimelineRows.Installed) return "Timeline is not installed";
            float duration = RhythmClock.Duration;
            if (duration <= 0.01f) return "the timeline has no duration - set one in Timeline first";
            var ranges = Ranges(pair);
            if (ranges.Count == 0) return "every section says \"Nothing\"";

            Clear(pair, false);
            RhythmRunner.Instance?.Follow(pair);
            var written = new Written();
            written.Ranges.AddRange(ranges);
            int keys = 0, rows = 0;
            double worst = 0;
            for (int w = 0; w < 2; w++)
                for (int h = 0; h < 5; h++)
                {
                    var pending = new List<Action<Row>>();
                    float moved = 0f;
                    foreach (var r in ranges) worst = Math.Max(worst, Fit(pair, w, h, r, pending, ref moved));
                    var row = Find(pair, w, h);
                    // A part set to stand still needs no row of its own.
                    if (row == null && moved < 0.0005f) continue;
                    var was = new Written.Was { Existed = row != null };
                    if (row == null)
                    {
                        row = TimelineRows.AddHandle(pair.Who[w], Handles.Of(pair.Who[w], h), out var error);
                        if (row == null) { RhythmPlugin.Log.LogWarning("Rhythm: no row for " + pair.Name(w) + ": " + error); continue; }
                    }
                    else was.Keys = Text(row.keyframes.Where(k => written.Covers(k.Key)));
                    written.Before[w * 5 + h] = was;
                    foreach (float t in row.keyframes.Keys.Where(written.Covers).ToList()) row.keyframes.Remove(t);
                    foreach (var p in pending) p(row);
                    row.enabled = true;
                    rows++;
                    keys += pending.Count;
                }
            pair.Keys = written;
            written.Print = Look(pair, out _);
            Apply();
            string text = keys + " keys on " + rows + " rows";
            RhythmPlugin.Log.LogInfo("Rhythm: wrote " + text + " for " + pair.Name(0) + " and " + pair.Name(1) + ", at most " + (worst * 1000).ToString("0.00") + " mm off.");
            return "Wrote " + text + ".";
        }

        /// <summary>
        /// One handle over one stretch, split where the movement turns, so keys sit on the beat and can be edited
        /// by hand. Between two of them the fit adds more only where a single easing can't hold the shape.
        /// </summary>
        private static double Fit(Pair pair, int who, int handle, Vector2 range, List<Action<Row>> into, ref float moved)
        {
            var at = Marks(pair, who, handle, range);
            double worst = 0;
            for (int m = 0; m + 1 < at.Count; m++)
            {
                double a = at[m], b = at[m + 1];
                var take = new CurveFit.Take { T = new double[Samples + 1], V = new double[Samples + 1][] };
                for (int i = 0; i <= Samples; i++)
                {
                    double t = i == Samples ? b : a + (b - a) * i / Samples;
                    // Inside the stretch on both sides: at its very end the next section has not begun.
                    var v = At(pair, who, handle, i == Samples ? t - 1e-6 : i == 0 ? t + 1e-6 : t, out var rest);
                    moved = Mathf.Max(moved, (v - rest).magnitude);
                    take.T[i] = t;
                    take.V[i] = new double[] { v.x, v.y, v.z };
                }
                var fitted = CurveFit.Fit(take, pair.Sections[pair.IndexAt((a + b) / 2)].Style == Style.Grind ? Round : Tolerance);
                worst = Math.Max(worst, CurveFit.Worst(take, fitted));
                foreach (var key in fitted)
                {
                    // The last key of a piece is the first of the next, which knows the easing that follows.
                    if (key.Sample == Samples && m + 2 < at.Count) continue;
                    var one = key;
                    var v = take.V[key.Sample];
                    var value = new Vector3((float)v[0], (float)v[1], (float)v[2]);
                    into.Add(row => TimelineRows.Put(row, one, value));
                }
            }
            return worst;
        }

        private static Vector3 At(Pair pair, int who, int handle, double t, out Vector3 rest)
            => pair.At(who, handle, t, out var v, out rest) ? v : rest;

        private static List<double> Marks(Pair pair, int who, int handle, Vector2 range)
        {
            var at = new List<double> { range.x, range.y };
            var turns = new List<float>();
            for (int i = 0; i < pair.Sections.Count; i++)
            {
                double start = pair.Sections[i].Start, end = pair.End(i);
                if (start < range.x - Near || start >= range.y - Near) continue;
                at.Add(start);
                double blend = pair.BlendIn(i);
                if (blend > 0) { at.Add(start + blend); at.Add(end - blend); }
                Turns(i, start, end, 0);
                // While it comes over from the section before, that one's strokes run on.
                if (blend > 0) Turns(pair.Before(i), start, start + blend, i > 0 ? 0 : pair.End(pair.Before(i)));

                void Turns(int s, double from, double to, double shift)
                {
                    Stroke.Turns(pair.Sections[s], who, Handles.Parts[handle], turns);
                    double period = pair.Period(s), zero = pair.Sections[s].Start - shift;
                    if (turns.Count == 0) return;
                    int k = (int)Math.Floor((from - zero) / period) - 1, last = (int)Math.Ceiling((to - zero) / period) + 1;
                    for (; k <= last; k++)
                        foreach (float u in turns)
                        {
                            double t = zero + (k + u) * period;
                            if (t > from && t < to) at.Add(t);
                        }
                }
            }
            at.Sort();
            // Two marks a hair apart are one; the ends of the stretch stay.
            var clean = new List<double> { at[0] };
            foreach (double t in at) if (t - clean[clean.Count - 1] > 0.004) clean.Add(t);
            if (at[at.Count - 1] > clean[clean.Count - 1]) { if (clean.Count > 1) clean[clean.Count - 1] = at[at.Count - 1]; else clean.Add(at[at.Count - 1]); }
            return clean;
        }

        /// <summary>Takes our keys out again and puts back what was there.</summary>
        public static bool Clear(Pair pair, bool show)
        {
            var keys = pair.Keys;
            if (keys == null || !TimelineRows.Installed) return false;
            // Back to the pose first: with the keys gone nothing else would take the handles out of the stroke.
            for (int w = 0; w < 2; w++)
                for (int h = 0; h < 5; h++)
                {
                    if (!keys.Has(w, h)) continue;
                    var guide = Handles.Of(pair.Who[w], h);
                    var row = Find(pair, w, h);
                    if (guide != null && pair.Sections.Count > 0) guide.changeAmount.pos = pair.Sections[pair.IndexAt(RhythmClock.Now)].Rest[w][h];
                    if (row == null) continue;
                    var was = keys.Before[w * 5 + h];
                    foreach (float t in row.keyframes.Keys.Where(keys.Covers).ToList()) row.keyframes.Remove(t);
                    Read(row, was.Keys);
                    if (!was.Existed && row.keyframes.Count == 0) TimelineRows.Remove(row);
                }
            pair.Keys = null;
            pair.Edited = false;
            if (show) Apply();
            return true;
        }

        private static void Apply()
        {
            // Timeline ignores a seek to where it already is.
            if (!RhythmClock.Playing) Timeline.Timeline.Seek(RhythmClock.Now > 0.001f ? RhythmClock.Now - 1e-5f : RhythmClock.Now + 1e-5f);
            TimelineRows.Refresh();
        }

        /// <summary>What our row plays at a moment, or null.</summary>
        public static Vector3? Played(Pair pair, int who, int handle, float time)
        {
            var row = Find(pair, who, handle);
            if (row == null || row.keyframes.Count == 0) return null;
            var keys = row.keyframes;
            int i = 0;
            while (i < keys.Count && keys.Keys[i] <= time) i++;
            if (i == 0) return keys.Values[0].value as Vector3?;
            if (i == keys.Count) return keys.Values[i - 1].value as Vector3?;
            float a = keys.Keys[i - 1], b = keys.Keys[i];
            return Vector3.LerpUnclamped((Vector3)keys.Values[i - 1].value, (Vector3)keys.Values[i].value, keys.Values[i - 1].curve.Evaluate((time - a) / (b - a)));
        }

        // --- keys as text, for what was there before ---

        private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static float P(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        private static string Text(IEnumerable<KeyValuePair<float, Timeline.Keyframe>> keys)
        {
            var sb = new StringBuilder();
            foreach (var kv in keys)
            {
                if (!(kv.Value.value is Vector3 v)) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(F(kv.Key)).Append(',').Append(F(v.x)).Append(',').Append(F(v.y)).Append(',').Append(F(v.z));
                foreach (var k in kv.Value.curve.keys)
                    sb.Append(',').Append(F(k.time)).Append(',').Append(F(k.value)).Append(',').Append(F(k.inTangent)).Append(',').Append(F(k.outTangent));
            }
            return sb.ToString();
        }

        private static void Read(Row row, string text)
        {
            foreach (var one in text.Split(';'))
            {
                var p = one.Split(',');
                if (p.Length < 12) continue;
                var curve = new UnityEngine.Keyframe[(p.Length - 4) / 4];
                for (int i = 0; i < curve.Length; i++) curve[i] = new UnityEngine.Keyframe(P(p[4 + i * 4]), P(p[5 + i * 4]), P(p[6 + i * 4]), P(p[7 + i * 4]));
                row.keyframes[P(p[0])] = new Timeline.Keyframe(new Vector3(P(p[1]), P(p[2]), P(p[3])), row, new AnimationCurve(curve));
            }
        }
    }
}
