// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using UnityEngine;

namespace Rhythm
{
    internal enum Style { Thrust, Ride, Meet, Grind, None }

    /// <summary>What is moved: Studio's five body handles, left and right alike.</summary>
    internal enum Part { Hips, Waist, Shoulders }

    /// <summary>
    /// One stretch of the timeline with its own movement, speed and strength, and the pose it moves around.
    ///
    /// The defaults are the middle of what scenes keyed by hand do on the same handles: one beat
    /// for both characters, the leader 50 to 215 mm, waist handles above the hips and shoulders below, the other
    /// character 0.15 to 0.8 of it and up to a third of a stroke later.
    /// </summary>
    internal class Section
    {
        public float Start;
        public Style Style = Style.Thrust;
        /// <summary>Strokes a second, before whole strokes are fitted into the section.</summary>
        public float Speed = 2f;
        public float Strength = 1f;

        /// <summary>Millimetres at strength 1 and two strokes a second.</summary>
        public float Length = 100f;
        /// <summary>Share of the stroke that goes in, and how hard it arrives.</summary>
        public float Push = 0.35f, Sharp = 0.5f;
        /// <summary>Of the hips' way.</summary>
        public float Waist = 1.25f, Shoulders = 0.45f;
        /// <summary>The other character: how far, and when it peaks, in strokes after the contact.</summary>
        public float Answer = 0.4f, Delay = 0.15f;
        /// <summary>How much strokes differ from each other.</summary>
        public float Vary;
        /// <summary>Degrees off the line between them.</summary>
        public float Up, Side;
        public bool Head;
        /// <summary>Grinding: 0 front and back, 0.5 circles, 1 side to side.</summary>
        public float Sway = 0.5f;
        /// <summary>Seconds it takes to come over from the section before.</summary>
        public float Blend = 0.4f;
        /// <summary>Follows the handles until it is given a pose of its own.</summary>
        public bool Linked = true;

        /// <summary>The pose, as the handles' own values. [0] who leads a thrust, [1] the other one.</summary>
        public readonly Vector3[][] Rest = { new Vector3[5], new Vector3[5] };
        /// <summary>Side, up and forward (from the first to the second) in each one's handle space: [who, 3 * toward the head + axis].</summary>
        public readonly Vector3[][] Axes = { new Vector3[6], new Vector3[6] };

        public Section Copy()
        {
            var s = new Section
            {
                Start = Start, Style = Style, Speed = Speed, Strength = Strength, Length = Length, Push = Push, Sharp = Sharp, Waist = Waist,
                Shoulders = Shoulders, Answer = Answer, Delay = Delay, Vary = Vary, Up = Up, Side = Side, Head = Head, Sway = Sway, Blend = Blend, Linked = Linked,
            };
            for (int w = 0; w < 2; w++) { Rest[w].CopyTo(s.Rest[w], 0); Axes[w].CopyTo(s.Axes[w], 0); }
            return s;
        }
    }

    /// <summary>
    /// The movement, as a formula of time: nothing in it remembers the frame before, so a moment of the timeline is
    /// the same played, scrubbed or written into keys.
    ///
    /// The pose the user made is the contact. Whoever leads pulls back from it and comes home on the beat, so it
    /// never goes deeper than posed; the other one is at home on the beat too and gives way after it.
    ///
    /// A section begins with the leader furthest out, so the first key is the pulled back one and a loop closes where
    /// the movement turns slowly, not on the impact.
    /// </summary>
    internal static class Stroke
    {
        /// <summary>Shoulders come a little behind the hips, in strokes.</summary>
        private const float ShoulderLag = 0.06f;

        public static float Metres(Section s, float period)
            => 0.001f * s.Length * s.Strength * Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0.01f, period) / 0.5f), 0.5f, 1.4f);

        private static float PushShare(Section s) => Mathf.Clamp(s.Push * (1.15f - 0.15f * s.Strength), 0.05f, 0.9f);
        private static float Answers(Section s) => s.Answer * Mathf.Min(1.5f, Mathf.Sqrt(Mathf.Max(0f, s.Strength)));
        private static float Share(Section s, Part part) => part == Part.Hips ? 1f : part == Part.Waist ? s.Waist : s.Shoulders;
        private static float PeakAt(Section s) => Mathf.Clamp(s.Delay, 0.03f, 0.45f);
        private static float BackAt(Section s) => Mathf.Min(0.93f, PeakAt(s) + 0.6f);
        private static bool Leads(Section s, int who) => s.Style == Style.Meet || (s.Style == Style.Thrust) == (who == 0);

        /// <summary>Where in a stroke, counted from the contact, a section begins: the leader furthest out. A circle has no such point.</summary>
        public static float Begin(Section s) => s.Style == Style.Grind || s.Style == Style.None ? 0f : 1f - PushShare(s);

        /// <param name="who">0 the one who thrusts, 1 the one who rides.</param>
        /// <param name="phase">Strokes since the section began.</param>
        /// <param name="count">Strokes in the section, after which the variation repeats.</param>
        /// <returns>Metres to the side, up, and from the first toward the second.</returns>
        public static Vector3 At(Section s, int who, Part part, double phase, int count, float period)
        {
            if (s.Style == Style.None) return Vector3.zero;
            phase += Begin(s);      // from here on whole numbers are the contacts
            if (part == Part.Shoulders) phase -= ShoulderLag;
            float metres = Metres(s, period) * Share(s, part);
            Vector3 way;
            if (s.Style == Style.Grind)
            {
                float size = 0.35f * metres;
                if (who == 0) { size *= Answers(s) * 0.5f; phase -= PeakAt(s); }
                double a = 2.0 * System.Math.PI * (phase - System.Math.Floor(phase));
                way = new Vector3(size * Mathf.Min(1f, 2f * s.Sway) * (float)System.Math.Sin(a), size * Mathf.Min(1f, 2f - 2f * s.Sway) * (float)System.Math.Cos(a), 0f);
            }
            else
            {
                int k = (int)System.Math.Floor(phase);
                float u = (float)(phase - k);
                metres *= Vary(s, k, count);
                float z;
                if (Leads(s, who))
                {
                    // Back is away from the other one, whoever leads.
                    float share = s.Style == Style.Meet ? (who == 0 ? 1f : Answers(s)) / (1f + Answers(s)) : 1f;
                    z = Away(s, u) * share * (who == 0 ? -1f : 1f);
                }
                else z = Gives(s, u) * Answers(s) * (who == 0 ? -0.5f : 1f);
                way = new Vector3(0f, 0f, z * metres);
            }
            return s.Up == 0f && s.Side == 0f ? way : Quaternion.Euler(-s.Up, s.Side, 0f) * way;
        }

        private static float Smooth(float x) => x * x * (3f - 2f * x);

        /// <summary>0 at the contact, 1 furthest out.</summary>
        private static float Away(Section s, float u)
        {
            float push = PushShare(s), turn = 1f - push;
            if (u < turn) return Smooth(u / turn);
            float x = (u - turn) / push;
            return 1f - Mathf.Lerp(Smooth(x), x * x, Mathf.Clamp01(s.Sharp * s.Strength));
        }

        /// <summary>How far the one who is hit gives way: at once, and slowly back before the next one.</summary>
        private static float Gives(Section s, float u)
        {
            float peak = PeakAt(s), back = BackAt(s);
            if (u < peak) { float x = 1f - u / peak; return 1f - x * x; }
            return u < back ? 1f - Smooth((u - peak) / (back - peak)) : 0f;
        }

        /// <summary>The same stroke of the same section always comes out the same.</summary>
        private static float Vary(Section s, int stroke, int count)
        {
            if (s.Vary == 0f) return 1f;
            int k = ((stroke % count) + count) % count;
            uint h = (uint)(k * 73856093 + 19349663);
            h ^= h >> 13; h *= 1274126177; h ^= h >> 16;
            return Mathf.Max(0.1f, 1f + s.Vary * ((h & 0xffff) / 32767.5f - 1f) * 0.5f);
        }

        /// <summary>Where the movement turns or bends, in strokes since the section began: the natural places for keys.</summary>
        public static void Turns(Section s, int who, Part part, List<float> into)
        {
            into.Clear();
            if (s.Style == Style.None) return;
            float lag = part == Part.Shoulders ? ShoulderLag : 0f;
            if (s.Style == Style.Grind)
            {
                if (who == 0) lag += PeakAt(s);
                for (int i = 0; i < 4; i++) into.Add(lag + 0.25f * i);
            }
            else if (Leads(s, who)) { into.Add(lag); into.Add(lag + 1f - PushShare(s)); }
            else { into.Add(lag); into.Add(lag + PeakAt(s)); into.Add(lag + BackAt(s)); }
            for (int i = 0; i < into.Count; i++) into[i] = Mathf.Repeat(into[i] - Begin(s), 1f);
        }
    }
}
