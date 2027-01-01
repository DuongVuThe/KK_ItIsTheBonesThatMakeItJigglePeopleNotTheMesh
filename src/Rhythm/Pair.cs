// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using System.Linq;
using BakeShared;
using HarmonyLib;
using RootMotion.FinalIK;
using Studio;
using UnityEngine;

namespace Rhythm
{
    /// <summary>Studio's five body handles of one character.</summary>
    internal static class Handles
    {
        /// <summary>Hips, waist left and right, shoulder left and right, by their place in Studio's list.</summary>
        private static readonly int[] Order = { 0, 7, 10, 1, 4 };
        private static readonly string[] Names = { "cf_t_hips", "cf_t_waist_L", "cf_t_waist_R", "cf_t_shoulder_L", "cf_t_shoulder_R" };
        private static readonly string[] Spoken = { "the hips", "the left waist", "the right waist", "the left shoulder", "the right shoulder" };
        public static readonly Part[] Parts = { Part.Hips, Part.Waist, Part.Waist, Part.Shoulders, Part.Shoulders };
        private static readonly FullBodyBipedEffector[] Effectors =
        {
            FullBodyBipedEffector.Body, FullBodyBipedEffector.LeftThigh, FullBodyBipedEffector.RightThigh, FullBodyBipedEffector.LeftShoulder, FullBodyBipedEffector.RightShoulder,
        };
        private static readonly int[] Groups = { 0, 2, 1, 4, 3 };       // the IK switches that go with them: body, legs, arms
        private static readonly string[] GroupNames = { "body", "right leg", "left leg", "right arm", "left arm" };

        public static GuideObject Of(OCIChar oci, int i)
        {
            var list = oci?.listIKTarget;
            if (list == null) return null;
            if (Order[i] < list.Count && Named(list[Order[i]], i)) return list[Order[i]].guideObject;
            foreach (var t in list) if (Named(t, i)) return t.guideObject;
            return null;
        }

        private static bool Named(OCIChar.IKInfo t, int i)
            => t?.guideObject != null && t.guideObject.transformTarget != null && t.guideObject.transformTarget.name.StartsWith(Names[i]);

        public static IKEffector Effector(IKSolverFullBodyBiped solver, int i) => solver.GetEffector(Effectors[i]);

        /// <summary>What keeps a character's handles from moving it, or null.</summary>
        public static string Problem(OCIChar oci)
        {
            if (oci == null) return "a character is gone from the scene";
            string name = oci.charInfo.fileParam.fullname;
            if (!oci.oiCharInfo.enableIK) return name + ": IK is off. Switch it on in Studio's kinematics panel.";
            for (int i = 0; i < 5; i++)
            {
                if (Of(oci, i) == null) return name + ": no IK handle for " + Spoken[i];
                if (!oci.oiCharInfo.activeIK[Groups[i]]) return name + ": IK of the " + GroupNames[Groups[i]] + " is off, so it won't move";
            }
            var links = Links();
            if (links != null)
                for (int i = 0; i < 5; i++)
                    if (links.Contains(Of(oci, i).transformTarget)) return name + ": a node constraint holds " + Spoken[i];
            return null;
        }

        private static System.Reflection.FieldInfo _self, _list, _on, _child, _pos;
        private static bool _looked;

        /// <summary>Everything a node constraint moves.</summary>
        private static HashSet<Transform> Links()
        {
            if (!_looked)
            {
                _looked = true;
                var type = AccessTools.TypeByName("NodesConstraints.NodesConstraints");
                if (type != null) { _self = AccessTools.Field(type, "_self"); _list = AccessTools.Field(type, "_constraints"); }
            }
            var self = _self?.GetValue(null);
            if (self == null || !(_list?.GetValue(self) is System.Collections.IEnumerable all)) return null;
            var found = new HashSet<Transform>();
            foreach (var c in all)
            {
                if (c == null) continue;
                if (_on == null) { var t = c.GetType(); _on = AccessTools.Field(t, "enabled"); _child = AccessTools.Field(t, "childTransform"); _pos = AccessTools.Field(t, "position"); }
                if (_on?.GetValue(c) is bool on && on && (!(_pos?.GetValue(c) is bool p) || p) && _child?.GetValue(c) is Transform child && child != null) found.Add(child);
            }
            return found;
        }
    }

    /// <summary>Two characters on one beat: the sections of the timeline, and where everything is at a moment.</summary>
    internal class Pair
    {
        /// <summary>[0] the one who thrusts, [1] the one who rides.</summary>
        public readonly OCIChar[] Who = new OCIChar[2];
        public readonly List<Section> Sections = new List<Section>();
        /// <summary>What was in the timeline before the keys were written; null while nothing is.</summary>
        public Written Keys;

        public string Problem = "";
        /// <summary>Keys on these handles that aren't from here, in the stretches that would be written.</summary>
        public int Others;
        public bool Edited;

        public string Name(int who) => Who[who]?.charInfo != null ? Who[who].charInfo.fileParam.fullname : "?";
        public bool Has(ChaControl cha) => cha != null && (Who[0]?.charInfo == cha || Who[1]?.charInfo == cha);

        // --- the pose ---

        /// <summary>
        /// Takes the pose of this moment for a section. Where our own keys play, the handles are somewhere in a
        /// stroke now, so only what the user moved them since counts.
        /// </summary>
        public void TakePose(Section s, float time)
        {
            var hips = new Transform[2]; Transform head = null;
            for (int w = 0; w < 2; w++) hips[w] = Bone(w, "cf_j_hips");
            head = Bone(1, "cf_j_head");
            for (int w = 0; w < 2; w++)
                for (int i = 0; i < 5; i++)
                {
                    var g = Handles.Of(Who[w], i);
                    if (g == null) continue;
                    var now = g.changeAmount.pos;
                    var played = Mine(w, i) && Keys.Covers(time) ? KeyWriter.Played(this, w, i, time) : null;
                    s.Rest[w][i] = played == null ? now : Sections[IndexAt(time)].Rest[w][i] + (now - played.Value);
                }
            if (hips[0] == null || hips[1] == null) return;
            // The line between them is read off the pose itself, not off the moment.
            var from = RestWorld(s, 0);
            var to = RestWorld(s, 1);
            Frame(s, 0, from, to, hips);
            Frame(s, 1, from, head != null ? head.position : to, hips);
        }

        private Vector3 RestWorld(Section s, int w)
        {
            var g = Handles.Of(Who[w], 0);
            var space = g != null ? g.transformTarget.parent : null;
            return space != null ? space.TransformPoint(s.Rest[w][0]) : Bone(w, "cf_j_hips").position;
        }

        private void Frame(Section s, int toward, Vector3 from, Vector3 to, Transform[] hips)
        {
            var z = to - from;
            z = z.magnitude > 0.02f ? z.normalized : hips[0].forward;
            var x = Vector3.ProjectOnPlane(hips[1].right, z);
            if (x.magnitude < 0.2f) x = Vector3.ProjectOnPlane(hips[1].forward, z);
            x.Normalize();
            var y = Vector3.Cross(z, x);
            if (y.y < 0f) { x = -x; y = -y; }
            for (int w = 0; w < 2; w++)
            {
                var space = Handles.Of(Who[w], 0)?.transformTarget.parent;
                if (space == null) continue;
                s.Axes[w][toward * 3] = space.InverseTransformDirection(x);
                s.Axes[w][toward * 3 + 1] = space.InverseTransformDirection(y);
                s.Axes[w][toward * 3 + 2] = space.InverseTransformDirection(z);
            }
        }

        private Transform Bone(int w, string name)
            => Who[w]?.charInfo != null && BakeHub.BonesOf(Who[w].charInfo).TryGetValue(name, out var b) ? b : null;

        // --- the sections ---

        /// <summary>Without a timeline the preview still needs a length to fit strokes into.</summary>
        public static float Duration => RhythmClock.Duration > 0f ? RhythmClock.Duration : 10f;

        public int IndexAt(double time)
        {
            int found = 0;
            for (int i = 0; i < Sections.Count; i++) if (Sections[i].Start <= time) found = i;
            return found;
        }

        public float End(int i) => i + 1 < Sections.Count ? Sections[i + 1].Start : Mathf.Max(Duration, Sections[i].Start + 0.1f);
        public int Count(int i) => Mathf.Max(1, Mathf.RoundToInt(Sections[i].Speed * (End(i) - Sections[i].Start)));
        public float Period(int i) => (End(i) - Sections[i].Start) / Count(i);

        /// <summary>The section whose movement goes over into this one; the first one's is the last, because the timeline loops.</summary>
        public int Before(int i) => i > 0 ? i - 1 : Sections.Count - 1;
        /// <summary>
        /// Never quite nothing: sections meet with the leader furthest out, and that is not the same place for a long
        /// stroke and a short one.
        /// </summary>
        public float BlendIn(int i)
            => Sections.Count < 2 ? 0f : Mathf.Min(Mathf.Max(Sections[i].Blend, 0.25f * Period(i)), 0.5f * (End(i) - Sections[i].Start));

        /// <summary>A handle's value at a moment of the timeline. False where the section leaves the handles alone.</summary>
        public bool At(int who, int handle, double time, out Vector3 value, out Vector3 rest)
        {
            value = rest = Vector3.zero;
            if (Sections.Count == 0) return false;
            int i = IndexAt(time);
            // The very end belongs to the last section, not to what a repeat of the first one would do.
            var s = Sections[i];
            if (s.Style == Style.None) return false;
            value = Of(i, who, handle, time, out rest);

            float blend = BlendIn(i);
            if (blend <= 0f) return true;
            double into = time - s.Start;
            if (into < blend)
            {
                int b = Before(i);
                float x = (float)(into / blend);
                x = x * x * (3f - 2f * x);
                var was = rest;
                if (Sections[b].Style != Style.None)
                {
                    was = Of(b, who, handle, i > 0 ? time : time + End(b), out var restBefore);
                    rest = Vector3.LerpUnclamped(restBefore, rest, x);
                }
                value = Vector3.LerpUnclamped(was, value, x);
            }
            int next = (i + 1) % Sections.Count;
            double left = End(i) - time;
            if (left < blend && Sections[next].Style == Style.None)
            {
                float x = Mathf.Clamp01((float)(left / blend));
                value = Vector3.LerpUnclamped(rest, value, x * x * (3f - 2f * x));
            }
            return true;
        }

        private Vector3 Of(int i, int who, int handle, double time, out Vector3 rest)
        {
            float period = Period(i);
            return Value(Sections[i], who, handle, (time - Sections[i].Start) / period, Count(i), period, out rest);
        }

        /// <summary>The pose and the stroke together, in the handle's own space.</summary>
        public Vector3 Value(Section s, int who, int handle, double phase, int count, float period, out Vector3 rest)
        {
            rest = s.Rest[who][handle];
            var way = Stroke.At(s, who, Handles.Parts[handle], phase, count, period);
            if (way == Vector3.zero) return rest;
            var space = Handles.Of(Who[who], handle)?.transformTarget.parent;
            int t = s.Head ? 3 : 0;
            var a = s.Axes[who];
            var local = a[t] * way.x + a[t + 1] * way.y + a[t + 2] * way.z;
            // Metres in the world, whatever size the character has.
            return rest + (space != null ? space.InverseTransformVector(space.TransformDirection(local)) : local);
        }

        // --- the keys ---

        public bool Mine(int who, int handle) => Keys != null && Keys.Has(who, handle);
    }
}
