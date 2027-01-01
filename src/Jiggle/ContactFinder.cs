// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// For the old "Contacts" drive only: when a keyed movement arrives at the contact point, read from its curve.
    /// Hits has a better one (HitFinder); this stays because old scenes were tuned with its moments.
    /// </summary>
    internal static class ContactFinder
    {
        internal struct Sample
        {
            public float Time;
            public Vector3 Value;
        }

        /// <summary>0, 1, 2 for x, y, z: the direction the movement goes furthest in.</summary>
        internal static int MainAxis(List<Sample> curve)
        {
            if (curve.Count == 0) return 2;
            var box = new Bounds(curve[0].Value, Vector3.zero);
            foreach (var s in curve) box.Encapsulate(s.Value);
            int best = 0;
            for (int i = 1; i < 3; i++) if (box.size[i] > box.size[best]) best = i;
            return best;
        }

        /// <summary>
        /// One stroke after the other: out, then in again. A stroke has arrived once it has come back in by the share
        /// `pushIn` of how far out it was; the next one begins when it is out again by the share `pullOut` of that.
        /// </summary>
        internal static List<float> Find(List<Sample> curve, int axis, float contact, float pushIn, float pullOut)
        {
            var found = new List<float>();
            if (curve.Count < 2) return found;
            float middle = 0f;
            foreach (var s in curve) middle += s.Value[axis] / curve.Count;
            bool above = middle >= contact;

            float begin = 0f, furthest = 0f;
            bool stroke = true;
            foreach (var s in curve)
            {
                // how far out it is; beyond the contact point counts as there
                float way = Mathf.Max(0f, above ? s.Value[axis] - contact : contact - s.Value[axis]);
                if (!stroke)
                {
                    if (way < begin) continue;
                    stroke = true;
                    furthest = way;
                    continue;
                }
                furthest = Mathf.Max(furthest, way);
                if (furthest <= 0f || way > furthest * (1f - pushIn)) continue;
                found.Add(s.Time);
                begin = furthest * pullOut;
                stroke = false;
            }
            return found;
        }
    }
}
