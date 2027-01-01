// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using BakeShared;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// Bakes the jiggle into Timeline. The recording and fitting are BakeShared.BodyBake's; this picks the parts.
    ///
    /// To KKPE: the finished bones, with Squish's sag on them when asked, played back by KKPE alone. To our own
    /// rows: the spring, which only the spring drives have (hits already play the same every time).
    /// </summary>
    internal class JiggleBake : MonoBehaviour, ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake
    {
        internal static JiggleBake Instance;
        internal enum Target { Jiggle, Kkpe }

        private readonly BodyBake _bake = new BodyBake();

        public bool Running => _bake.Running;
        public string Status { get => _bake.Status; private set => _bake.Status = value; }
        public float Progress => _bake.Progress;

        /// <summary>The most any frame may be off: 1 is 1 mm, 0.6 degrees, 1% of scale.</summary>
        public float Accuracy = 0.5f;

        /// <summary>Play one lap before recording, so a loop starts with the ring its end left behind.</summary>
        public bool SettlePass = true;
        public bool IncludeSquish = true;
        public Target Mode = Target.Kkpe;

        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.Running => Running;
        string ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.Status => Status;
        float ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.Accuracy { get => Accuracy; set => Accuracy = value; }
        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.SettlePass { get => SettlePass; set => SettlePass = value; }
        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.IncludeOther { get => IncludeSquish; set => IncludeSquish = value; }
        bool ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.IBake.ToKkpe { get => Mode == Target.Kkpe; set => Mode = value ? Target.Kkpe : Target.Jiggle; }

        internal static void Create()
        {
            if (Instance != null) return;
            var go = new GameObject("JiggleBake");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<JiggleBake>();
        }

        public void Begin(List<JiggleRig> rigs)
        {
            if (Running) return;
            if (!TimelineAccess.Installed) { Status = "Timeline is not installed"; return; }

            var parts = new List<BodyBake.Part>();
            var skipped = new List<string>();
            foreach (var rig in rigs)
            {
                var oci = TimelineAccess.OciFor(rig.Character);
                if (oci == null) { skipped.Add(rig.Name + " (not in Studio)"); continue; }
                int before = parts.Count;

                if (Mode == Target.Kkpe)
                {
                    if (!KkpeBridge.Ready(oci)) { skipped.Add(rig.Name + " (no KKPE)"); continue; }
                    if (rig.Undecided.Count > 0) { skipped.Add(rig.Name + " (say above what its KKPE keys are first)"); continue; }
                    var bones = rig.MovedBones().ToList();
                    if (IncludeSquish) bones.AddRange(BakeHub.PartsOf("Squish", rig.Character));
                    AttachFollow.AddUsed(rig.Character, bones);     // accessories on the skin these move
                    foreach (var bone in bones.Where(b => b != null).Distinct())
                        parts.Add(new BodyBake.Part { Oci = oci, Character = rig.Character, Bone = bone, Label = rig.Name + " / " + bone.name });
                }
                else
                {
                    if (rig.Drive.DriveMode == JiggleDrive.Mode.Hits) { skipped.Add(rig.Name + " (hits play the same every time without a bake)"); continue; }
                    foreach (var t in rig.Targets.Where(t => t.Enabled && t.Bone != null))
                    {
                        var target = t;
                        parts.Add(new BodyBake.Part
                        {
                            Oci = oci, Character = rig.Character, Bone = t.Bone, Label = rig.Name + " / " + t.Part,
                            Own = () => target.Spring,
                            OwnRow = make => make
                                ? TimelineAccess.GetOrCreate(oci, JiggleInterpolables.Owner, JiggleInterpolables.SpringId(target.Bone.name), out _)
                                : TimelineAccess.Find(oci, JiggleInterpolables.Owner, JiggleInterpolables.SpringId(target.Bone.name)),
                        });
                    }
                }
                if (parts.Count == before) skipped.Add(rig.Name + " (no parts on)");
            }
            _bake.Begin(this, parts, Accuracy, SettlePass, string.Join(", ", skipped.ToArray()));
        }

        public void Cancel() => _bake.Cancel();

        /// <summary>Takes every bake off these characters: our own rows, and the KKPE bake of both plugins.</summary>
        public void ClearBaked(List<JiggleRig> rigs)
        {
            if (Running || !TimelineAccess.Installed) return;
            int own = 0, bones = 0;
            foreach (var rig in rigs)
            {
                var oci = TimelineAccess.OciFor(rig.Character);
                if (oci == null) continue;
                foreach (var t in rig.Targets)
                {
                    var row = t.Bone != null ? TimelineAccess.Find(oci, JiggleInterpolables.Owner, JiggleInterpolables.SpringId(t.Bone.name)) : null;
                    if (row == null || row.keyframes.Count == 0) continue;
                    row.keyframes.Clear();
                    own++;
                }
                bones += BodyBake.Clear(oci, BakeHub.BakedOn(rig.Character));
            }
            if (own > 0) TimelineAccess.RefreshView();
            Status = own + bones == 0 ? "there was no bake to clear" : "cleared the bake" + (bones > 0 ? " on " + bones + " bone(s)" : "") + ", the motion is live again";
        }

        /// <summary>
        /// Hands the jiggle's bones back from KKPE without touching a curve: for a scene whose timeline is gone
        /// while KKPE still holds the last pose.
        /// </summary>
        public void ReleaseKkpe(JiggleRig rig)
        {
            var oci = TimelineAccess.OciFor(rig.Character);
            if (oci == null) return;
            int n = rig.Targets.Count(t => t.Bone != null && BodyBake.Release(oci, t.Bone));
            rig.Undecided.Clear();
            Status = n > 0 ? "released " + n + " bone(s) from KKPE - the jiggle moves them again" : "KKPE was not holding any jiggle bones";
        }
    }
}
