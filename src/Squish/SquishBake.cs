// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BakeShared;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// Bakes the sag into Timeline. The recording and fitting are BakeShared.BodyBake's (the same file Jiggle
    /// uses); this picks the parts.
    /// </summary>
    internal class SquishBake : MonoBehaviour, ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake
    {
        internal static SquishBake Instance;
        internal enum Target { Squish, Kkpe }

        private readonly BodyBake _bake = new BodyBake();

        public bool Running => _bake.Running;
        public string Status { get => _bake.Status; private set => _bake.Status = value; }
        public float Progress => _bake.Progress;

        /// <summary>The most any frame may be off: 1 is 1 mm, 0.6 degrees, 1% of scale.</summary>
        public float Accuracy = 0.5f;

        /// <summary>
        /// Play one lap before recording. A spring started from rest spends its first second arriving at a hang
        /// the rest of the take already has, which is exactly where a loop joins itself.
        /// </summary>
        public bool SettlePass = true;
        public bool IncludeJiggle = true;
        public Target Mode = Target.Squish;

        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.Running => Running;
        string ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.Status => Status;
        float ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.Accuracy { get => Accuracy; set => Accuracy = value; }
        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.SettlePass { get => SettlePass; set => SettlePass = value; }
        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.IncludeOther { get => IncludeJiggle; set => IncludeJiggle = value; }
        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.ToKkpe { get => Mode == Target.Kkpe; set => Mode = value ? Target.Kkpe : Target.Squish; }

        internal static void Create()
        {
            if (Instance != null) return;
            var go = new GameObject("SquishBake");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<SquishBake>();
        }

        public void Begin(List<SquishRig> rigs)
        {
            if (Running) return;
            if (!SquishTimelineAccess.Installed) { Status = "Timeline is not installed"; return; }

            var parts = new List<BodyBake.Part>();
            var skipped = new List<string>();
            foreach (var rig in rigs)
            {
                var oci = SquishTimelineAccess.OciFor(rig.Character);
                if (oci == null) { skipped.Add(rig.Name + " (not in Studio)"); continue; }
                int before = parts.Count;

                if (Mode == Target.Kkpe)
                {
                    if (!KkpeBridge.Ready(oci)) { skipped.Add(rig.Name + " (no KKPE)"); continue; }
                    if (rig.Undecided.Count > 0) { skipped.Add(rig.Name + " (say above what its KKPE keys are first)"); continue; }
                    var bones = rig.MovedBones().ToList();
                    if (IncludeJiggle) bones.AddRange(BakeHub.PartsOf("Jiggle", rig.Character));
                    AttachFollow.AddUsed(rig.Character, bones);     // accessories on the skin these move
                    foreach (var bone in bones.Where(b => b != null).Distinct())
                        parts.Add(new BodyBake.Part { Oci = oci, Character = rig.Character, Bone = bone, Label = rig.Name + " / " + bone.name });
                }
                else
                    foreach (var t in rig.Targets.Where(t => t.Enabled && t.Bone != null))
                    {
                        var target = t;
                        parts.Add(new BodyBake.Part
                        {
                            Oci = oci, Character = rig.Character, Bone = t.Bone, Label = rig.Name + " / " + t.Part,
                            Own = () => target.Sag,
                            OwnRow = make => make
                                ? SquishTimelineAccess.GetOrCreate(oci, SquishInterpolables.Owner, SquishInterpolables.SagId(target.Bone.name), out _)
                                : SquishTimelineAccess.Find(oci, SquishInterpolables.Owner, SquishInterpolables.SagId(target.Bone.name)),
                        });
                    }
                if (parts.Count == before) skipped.Add(rig.Name + " (no parts on)");
            }

            // From rest, so the settle pass (or the take, without one) always starts the same way.
            foreach (var rig in rigs) rig.Reset();
            _bake.Begin(this, parts, Accuracy, SettlePass, string.Join(", ", skipped.ToArray()));
        }

        public void Cancel() => _bake.Cancel();

        /// <summary>Takes every bake off these characters: our own rows, and the KKPE bake of both plugins.</summary>
        public void ClearBaked(List<SquishRig> rigs)
        {
            if (Running || !SquishTimelineAccess.Installed) return;
            int own = 0, bones = 0;
            foreach (var rig in rigs)
            {
                var oci = SquishTimelineAccess.OciFor(rig.Character);
                if (oci == null) continue;
                foreach (var t in rig.Targets)
                {
                    var row = t.Bone != null ? SquishTimelineAccess.Find(oci, SquishInterpolables.Owner, SquishInterpolables.SagId(t.Bone.name)) : null;
                    if (row == null || row.keyframes.Count == 0) continue;
                    row.keyframes.Clear();
                    own++;
                }
                bones += BodyBake.Clear(oci, BakeHub.BakedOn(rig.Character));
            }
            if (own > 0) SquishTimelineAccess.RefreshView();
            Status = own + bones == 0 ? "there was no bake to clear" : "cleared the bake" + (bones > 0 ? " on " + bones + " bone(s)" : "") + ", the motion is live again";
        }
    }
}
