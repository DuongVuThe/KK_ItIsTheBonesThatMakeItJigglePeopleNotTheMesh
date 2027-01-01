// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;

namespace Jiggle
{
    /// <summary>
    /// Which bones jiggle, and how hard.
    ///
    /// The numbers are measured, not invented. Four hand-animated scenes were analysed against the
    /// hip motion that drives them: each secondary bone trails the hips by a quarter to a third of
    /// a cycle at 1.0-1.25Hz, with amplitudes from 20% of the driver at the waist down to a couple
    /// of percent at the head. A quarter-cycle lag is what a spring does when driven at its own
    /// resonance, which is why the natural frequency here sits close to the drive frequency rather
    /// than far above it - though see the frequencies below, which sit well ABOVE the thrust
    /// rate for a reason the measurement alone did not reveal: a spring driven at its own
    /// frequency produces a smooth copy of the drive and no visible wobble at all.
    ///
    /// Bones are matched by name because that is what survives a scene: the objects driving them
    /// are renamed and re-rigged per scene, but cf_s_waist02 is always cf_s_waist02.
    /// </summary>
    internal static class JiggleBones
    {
        internal class Preset
        {
            public string Bone;
            public string Part;
            public float Gain;          // position response
            public float Squash;        // scale response
            public float Twist;         // rotation response
            public float Frequency;     // natural frequency, Hz
            public float Damping;       // damping ratio
            public bool DefaultOn;

            /// <summary>Scale may only shrink, never grow. See JiggleRig.SquashFor.</summary>
            public bool Contract;
        }

        /// <summary>
        /// Measured from pronebone.png / .xml at a 1.22Hz drive:
        ///   cf_s_waist02   20% amplitude, 103 degrees lag
        ///   cf_s_spine01   16%,           125 degrees
        ///   cf_s_spine02   18%,           125 degrees
        ///   cf_j_neck       5%,            88 degrees
        ///   cf_j_head       6%,            22 degrees
        /// The rest are seeded by proximity to those and are meant to be tuned.
        /// </summary>
        public static readonly Preset[] Table =
        {
            // Torso — the strongest response, and the reason the whole thing reads as weight.
            New("cf_s_waist01",   "Waist upper", 0.16f, 2.6f, 0.26f, true, squash: 0.30f),
            New("cf_s_waist02",   "Waist",      0.20f, 2.6f, 0.26f, true, squash: 0.26f),
            New("cf_s_spine02",   "Belly",      0.18f, 2.8f, 0.26f, true, squash: 0.22f),
            New("cf_s_spine01",   "Lower back", 0.16f, 2.8f, 0.28f, true),

            // Soft tissue. Higher frequency and lighter damping: smaller mass, quicker wobble.
            New("cf_d_siri01_L",  "Butt L",     0.26f, 3.4f, 0.22f, true, squash: 0.20f),
            New("cf_d_siri01_R",  "Butt R",     0.26f, 3.4f, 0.22f, true, squash: 0.20f),
            // For hits (HitResponse); the spring drives leave them off, as they were before these were known.
            New("cf_s_siri_L",    "Butt L 2",   0.14f, 3.8f, 0.22f, false, squash: 0.20f),
            New("cf_s_siri_R",    "Butt R 2",   0.14f, 3.8f, 0.22f, false, squash: 0.20f),
            New("cf_j_siri_L_01", "Butt L 3",   0.10f, 4.0f, 0.22f, false, squash: 0.16f),
            New("cf_j_siri_R_01", "Butt R 3",   0.10f, 4.0f, 0.22f, false, squash: 0.16f),
            New("cf_d_thigh01_L", "Thigh L 0",  0.10f, 3.2f, 0.24f, false),
            New("cf_d_thigh01_R", "Thigh R 0",  0.10f, 3.2f, 0.24f, false),

            New("cf_d_bust01_L",  "Breast L",   0.24f, 3.8f, 0.2f, false, squash: 0.24f),
            New("cf_d_bust01_R",  "Breast R",   0.24f, 3.8f, 0.2f, false, squash: 0.24f),
            New("cf_s_bust02_L",  "Breast L 2", 0.14f, 4.0f, 0.2f, false, squash: 0.26f),
            New("cf_s_bust02_R",  "Breast R 2", 0.14f, 4.0f, 0.2f, false, squash: 0.26f),

            // Kokan and ana. Small, tight tissue: the highest frequency in the table and the
            // lightest gain, because what reads here is a flinch rather than a swing - anything
            // approaching the butt's travel looks like the whole pelvis sliding.
            //
            // Most of the effect is carried by squash rather than position, which is why the
            // squash values are high relative to their gain: these are volumes that compress and
            // recover, and they barely move in the process.
            //
            // Twist is left at zero deliberately, not merely low. TwistFor returns identity for
            // any non-positive value and Apply then skips the write, so rotation is structurally
            // impossible here rather than just small - which is what was asked for, and is worth
            // having as a guarantee rather than a setting someone can nudge off zero by accident.
            New("cf_j_kokan",     "Kokan",      0.05f, 4.6f, 0.24f, true, squash: 0.16f),
            New("cf_j_ana",       "Ana",        0.04f, 4.8f, 0.24f, true, squash: 0.14f),

            New("cf_s_thigh01_L", "Thigh L",    0.16f, 3.2f, 0.24f, true),
            New("cf_s_thigh01_R", "Thigh R",    0.16f, 3.2f, 0.24f, true),
            New("cf_d_thigh02_L", "Thigh L 2",  0.14f, 3.6f, 0.24f, true),
            New("cf_d_thigh02_R", "Thigh R 2",  0.14f, 3.6f, 0.24f, true),

            // Shoulders and upper arms. Measured over three of the four scenes at ranges around
            // 0.03 - real, but a third of what the torso does, so the gains are set to match
            // rather than guessed upward. cf_d_shoulder is the one place rotation is used
            // consistently enough to give Lean a non-zero default.
            New("cf_s_shoulder02_L", "Shoulder L", 0.10f, 3.2f, 0.28f, true, squash: 0.10f),
            New("cf_s_shoulder02_R", "Shoulder R", 0.10f, 3.2f, 0.28f, true, squash: 0.10f),
            New("cf_d_shoulder_L",   "Shoulder L 2", 0.08f, 3.0f, 0.3f, true, twist: 0.15f),
            New("cf_d_shoulder_R",   "Shoulder R 2", 0.08f, 3.0f, 0.3f, true, twist: 0.15f),

            New("cf_s_arm01_L",   "Upper arm L", 0.10f, 3.4f, 0.28f, true, squash: 0.10f),
            New("cf_s_arm01_R",   "Upper arm R", 0.10f, 3.4f, 0.28f, true, squash: 0.10f),
            New("cf_s_arm02_L",   "Forearm L",   0.09f, 3.6f, 0.28f, true, squash: 0.08f),
            New("cf_s_arm02_R",   "Forearm R",   0.09f, 3.6f, 0.28f, true, squash: 0.08f),

            // Head and neck lag least - they are held, not hanging.
            New("cf_j_neck",      "Neck",       0.06f, 2.4f, 0.36f, true),
            New("cf_j_head",      "Head",       0.07f, 2.2f, 0.4f, true),

            // Eyes. Off by default, and contract-only: an eye that swells reads as a bug
            // instantly, where one that tightens for a few frames reads as a flinch. Contract
            // mode makes that a property of the channel rather than a value someone has to keep
            // on the safe side of.
            //
            New("cf_J_hitomi_tx_L", "Eye L", 0.02f, 6.0f, 0.30f, false, squash: 0.20f, contract: true),
            New("cf_J_hitomi_tx_R", "Eye R", 0.02f, 6.0f, 0.30f, false, squash: 0.20f, contract: true),

            // Face and hair, animated by hand in the reference scenes rather than constrained.
            // Both of these are animated in the reference scenes with scale as much as position -
            // a_n_headside in six of them, cf_J_FaceLow_tz in five.
            New("cf_J_FaceLow_tz", "Cheeks",    0.10f, 4.2f, 0.26f, true, squash: 0.18f),
            New("a_n_headside",    "Hair side", 0.12f, 2.8f, 0.22f, true, squash: 0.20f),
        };

        private static Preset New(string bone, string part, float gain, float frequency,
                                  float damping, bool on, float squash = 0f, float twist = 0f,
                                  bool contract = false)
            => new Preset
            {
                Bone = bone, Part = part, Gain = gain, Squash = squash, Twist = twist,
                Frequency = frequency, Damping = damping, DefaultOn = on, Contract = contract,
            };

        private static Dictionary<string, Preset> _byBone;

        public static Preset For(string boneName)
        {
            if (_byBone == null)
            {
                _byBone = new Dictionary<string, Preset>();
                foreach (var p in Table) _byBone[p.Bone] = p;
            }
            return _byBone.TryGetValue(boneName, out var preset) ? preset : null;
        }

        /// <summary>
        /// The bone whose motion everything else answers to.
        ///
        /// cf_j_hips rather than the IK target: the IK target is what you keyframe, but the hips
        /// bone is where that ends up after the solve, and it also picks up motion from anything
        /// else driving the body.
        /// </summary>
        public const string DriverBone = "cf_j_hips";
    }
}
