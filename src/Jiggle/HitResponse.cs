// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using BakeShared;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// What one bone does when the body is hit.
    ///
    /// The numbers are the middle of what many scenes keyed by hand do: the butt
    /// takes most of it at once, then the hit runs up the body as a wave, 0.03 to 0.2 s behind.
    /// </summary>
    internal class HitPart
    {
        public string Bone, Part;
        public bool On;
        /// <summary>Seconds after the contact at Wave 1, for a hit from below and one at the mouth.</summary>
        public float Delay, MouthDelay;
        /// <summary>How much of its movement a hit at the mouth gives it.</summary>
        public float MouthShare;
        /// <summary>Millimetres along the hit, and toward her head as a share of that.</summary>
        public float Push, Lift;
        /// <summary>Degrees it tips with the hit, and turns about its own length, mirrored left and right.</summary>
        public float Tilt, Splay;
        /// <summary>Percent flatter along the hit; it bulges half that across.</summary>
        public float Squash;
        /// <summary>From where it turns to where the hit takes it, in her hips' space. Decides which way it tips.</summary>
        public Vector3 Lever;

        public HitPart Copy() => (HitPart)MemberwiseClone();

        private static readonly Vector3 Back = new Vector3(0f, 0.25f, -1f), Up = Vector3.up, Down = Vector3.down;
        // A hit from below runs along the spine, where a straight lever would not tip anything. These two answer to
        // one from below and one from behind alike, the upper waist against the waist and the belly, as in the scenes.
        private static readonly Vector3 StaysBack = new Vector3(0f, -0.6f, 0.8f), CurlsOver = new Vector3(0f, 0.6f, -0.8f);

        private static HitPart P(string bone, string part, float delay, float push, float lift, float tilt, float splay, float squash, Vector3 lever,
                                 float mouthDelay = 0.1f, float mouthShare = 0f, bool on = true)
            => new HitPart
            {
                Bone = bone, Part = part, Delay = delay, Push = push, Lift = lift, Tilt = tilt, Splay = splay, Squash = squash, Lever = lever,
                MouthDelay = mouthDelay, MouthShare = mouthShare, On = on,
            };

        /// <summary>
        /// A butt cheek is three bones, each hanging on the one before (cf_d_siri01 carries the other two), so
        /// its 25 mm, 22 degrees and 22 percent are spread over them. The rest move by themselves.
        /// </summary>
        public static readonly HitPart[] Table =
        {
            P("cf_d_siri01_L", "Butt L", 0f, 15f, 0.35f, 14f, 4f, 10f, Back), P("cf_d_siri01_R", "Butt R", 0f, 15f, 0.35f, 14f, 4f, 10f, Back),
            P("cf_s_siri_L", "Butt L 2", 0.015f, 10f, 0.35f, 8f, 6f, 14f, Back), P("cf_s_siri_R", "Butt R 2", 0.015f, 10f, 0.35f, 8f, 6f, 14f, Back),
            P("cf_j_siri_L_01", "Butt L 3", 0.03f, 6f, 0.35f, 6f, 0f, 8f, Back), P("cf_j_siri_R_01", "Butt R 3", 0.03f, 6f, 0.35f, 6f, 0f, 8f, Back),
            P("cf_s_waist02", "Waist", 0.03f, 14f, 0.2f, 7f, 0f, 10f, CurlsOver), P("cf_s_waist01", "Waist upper", 0.06f, 14f, 0.2f, 5f, 0f, 12f, StaysBack),
            P("cf_d_thigh01_L", "Thigh L 0", 0.04f, 3f, 0.2f, 0f, -3f, 4f, Down), P("cf_d_thigh01_R", "Thigh R 0", 0.04f, 3f, 0.2f, 0f, -3f, 4f, Down),
            P("cf_s_thigh01_L", "Thigh L", 0.05f, 8f, 0.2f, 0f, -10f, 14f, Down), P("cf_s_thigh01_R", "Thigh R", 0.05f, 8f, 0.2f, 0f, -10f, 14f, Down),
            P("cf_d_thigh02_L", "Thigh L 2", 0.1f, 6f, 0.1f, 0f, -4f, 8f, Down), P("cf_d_thigh02_R", "Thigh R 2", 0.1f, 6f, 0.1f, 0f, -4f, 8f, Down),
            P("cf_s_spine02", "Belly", 0.1f, 9f, 0.2f, 4f, 0f, 10f, CurlsOver, 0.12f, 0.2f), P("cf_s_spine01", "Lower back", 0.12f, 10f, 0.2f, 4f, 0f, 8f, CurlsOver, 0.16f, 0.1f),
            P("cf_s_shoulder02_L", "Shoulder L", 0.16f, 3f, 0.2f, 0f, 0f, 4f, Up, 0.08f, 1f), P("cf_s_shoulder02_R", "Shoulder R", 0.16f, 3f, 0.2f, 0f, 0f, 4f, Up, 0.08f, 1f),
            P("cf_j_neck", "Neck", 0.17f, 2f, 0.1f, 1.5f, 0f, 0f, Up, 0.04f, 3f), P("cf_j_head", "Head", 0.2f, 2f, 0.1f, 1.5f, 0f, 0f, Up, 0f, 4f),
            P("cf_J_FaceLow_tz", "Cheeks", 0.2f, 0.6f, 0f, 0f, 0f, 2f, Up, 0f, 5f), P("a_n_headside", "Hair side", 0.22f, 2f, 0f, 2f, 0f, 0f, Up, 0.05f, 2f),
        };

        public static HitPart For(string bone)
        {
            foreach (var p in Table) if (p.Bone == bone) return p;
            return null;
        }
    }

    /// <summary>
    /// Rocks the whole body through its IK, the way a push on the hips would: hips, thighs and shoulders give,
    /// while hands and feet stay where they are planted.
    ///
    /// The IK targets themselves are Studio's (keys, folders and the user's own dragging write them), so they are
    /// not touched. The solver's own copy is moved between reading the targets and solving, and moved back.
    /// </summary>
    internal class BodyRock
    {
        // Metres at Body rock 1, and seconds behind the contact.
        private static readonly float[] Reach = { 0.020f, 0.045f, 0.045f, 0.010f, 0.010f }, Delay = { 0.04f, 0.02f, 0.02f, 0.10f, 0.10f };
        private static readonly float[] MouthReach = { 0.004f, 0f, 0f, 0.015f, 0.015f }, MouthDelay = { 0.14f, 0f, 0f, 0.06f, 0.06f };

        private readonly JiggleRig _rig;
        private RootMotion.FinalIK.IKSolverFullBodyBiped _solver;
        private RootMotion.FinalIK.FullBodyBipedIK _ik;
        private readonly Vector3[] _moved = new Vector3[5];
        private bool _on;

        public BodyRock(JiggleRig rig) => _rig = rig;

        /// <summary>Whether the IK carries the rock; if not, the hips bone is nudged instead.</summary>
        public bool ByIk => _ik != null && _ik.enabled && _ik.isActiveAndEnabled && _solver.IKPositionWeight > 0f;

        public void Follow(Studio.OCIChar oci)
        {
            var ik = oci?.finalIK;
            if (ik == _ik) return;
            Release();
            _ik = ik;
            if (ik == null) return;
            _solver = ik.solver;
            _solver.OnPreRead += Read;
            _solver.OnPreSolve += Before;
            _solver.OnPostSolve += After;
        }

        public void Release()
        {
            if (_solver != null) { After(); _solver.OnPreRead -= Read; _solver.OnPreSolve -= Before; _solver.OnPostSolve -= After; }
            _solver = null;
            _ik = null;
        }

        private RootMotion.FinalIK.IKEffector Effector(int i)
            => i == 0 ? _solver.bodyEffector : i == 1 ? _solver.leftThighEffector : i == 2 ? _solver.rightThighEffector
             : i == 3 ? _solver.leftShoulderEffector : _solver.rightShoulderEffector;

        /// <summary>How far one of the five gives now, world space.</summary>
        public Vector3 At(int i) => _rig.RockAt(Reach[i], Delay[i], MouthReach[i], MouthDelay[i]);

        // A pinned effector takes its position and ignores positionOffset; a loose one is the other way round.
        private void Read()
        {
            _on = _rig.Rocking;
            for (int i = 0; i < 5; i++)
            {
                _moved[i] = _on ? At(i) : Vector3.zero;
                var e = Effector(i);
                e.positionOffset += _moved[i] * (1f - e.positionWeight);
            }
        }

        private bool _in;

        private void Before()
        {
            if (!_on || _in) return;
            _in = true;
            for (int i = 0; i < 5; i++) Effector(i).position += _moved[i];
        }

        private void After()
        {
            if (!_in) return;
            _in = false;
            for (int i = 0; i < 5; i++) Effector(i).position -= _moved[i];
        }
    }
}
