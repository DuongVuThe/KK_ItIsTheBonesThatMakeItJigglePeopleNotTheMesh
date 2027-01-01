// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
namespace Squish
{
    /// <summary>
    /// Which bones hang, and how heavily.
    ///
    /// This is not the jiggle table with different numbers. Jiggle answers a QUESTION ABOUT TIME -
    /// the body accelerated, so the flesh rang and then settled, and at rest it does nothing at
    /// all. What is missing from that is the part which does not go away: flesh has weight, and
    /// weight has a direction. Lay a character on her side and everything soft should fall
    /// sideways and stay there; roll her over and it should follow. That is a question about
    /// ORIENTATION, and it is what makes a body read as soft rather than as a posed statue that
    /// happens to wobble when pushed.
    ///
    /// Weight is a mass, in the sense that it scales how far the part sags under one gravity.
    ///
    /// Frequency and Damping are the same pair the jiggle plugin uses, and they are here for the
    /// same reason it needed them: a first-order lag can only ever slide toward a new rest
    /// position, so movement produces a slow drift and never a wobble. A spring both settles into
    /// its equilibrium AND overshoots on the way, so the steady hang and the jiggle come out of
    /// one system rather than two. Squish sits lower and heavier than jiggle - roughly 2Hz where
    /// jiggle sits near 3.5 - because it is modelling the bulk of a part rather than its surface.
    ///
    /// Spread is how much of the sag turns into shape rather than travel - the blobby half.
    /// Something heavy and soft flattens against whatever holds it up while it slides; something
    /// firm mostly just slides. High spread with low weight reads as jelly, the reverse as a
    /// water balloon, which is why the two are separate numbers rather than one "softness".
    /// </summary>
    internal static class SquishBones
    {
        internal class Preset
        {
            public string Bone;
            public string Part;

            /// <summary>How far it sags under one gravity, in metres.</summary>
            public float Weight;

            /// <summary>How much of the sag becomes squash rather than travel.</summary>
            public float Spread;

            /// <summary>Natural frequency, Hz. Lower is heavier and looser.</summary>
            public float Frequency;

            /// <summary>Damping ratio. Below 1 overshoots, which is the wobble.</summary>
            public float Damping;

            /// <summary>
            /// How strongly this part answers the body's movement, relative to the rig's
            /// Movement bar. Soft bulk reacts more than limbs made mostly of muscle.
            /// </summary>
            public float Sensitivity;

            public bool DefaultOn;

            /// <summary>
            /// How far the part tilts as it wobbles, 0 for not at all.
            ///
            /// Driven by the DEVIATION from the hang rather than by the hang itself - see
            /// SquishRig.LeanFor. Zero is structural rather than merely small: LeanFor returns
            /// identity for any non-positive value and Apply then skips the rotation write
            /// entirely, so a bone left at zero here can never be rotated by accident.
            /// </summary>
            public float Lean;

            /// <summary>
            /// Scale may only shrink, never grow. Set for the eyes; see SquishRig.SpreadFor.
            ///
            /// A table fact rather than a setting: it is not serialised and not in the window, so
            /// it comes back from this table on every load and nobody can nudge a slider and
            /// reintroduce the bulge it exists to prevent.
            /// </summary>
            public bool Contract;

            /// <summary>
            /// Neighbour parts whose sag this part rides along with, by bone name. Null for none.
            ///
            /// For a small bone that sits INSIDE flesh other parts move. cf_j_ana is a sibling of
            /// the butt and waist bones rather than their child, so their sag never reached it:
            /// the skin around it sagged while the anus ring - skinned to cf_j_ana alone - stayed
            /// put or swung on its own spring, and the gap between them stretched into a tube. A
            /// follower takes the average of its neighbours' offsets first and adds its own
            /// wobble on top. The follow applies even with the part switched off; the switch only
            /// controls the extra wobble. A table fact, like Contract.
            /// </summary>
            public string[] Follow;

            /// <summary>
            /// Ceiling on this part's OWN sag, in metres; 0 uses the rig's limit. Paired with
            /// Follow: the neighbours carry the bulk of the movement, so the follower's own
            /// spring is only allowed a few millimetres of give.
            /// </summary>
            public float Slack;
        }

        public static readonly Preset[] Table =
        {
            // Chest and belly carry the most and read the most.
            New("cf_d_bust01_L",  "Breast L",   0.020f, 0.55f, 1.9f, 0.16f, true, 1.25f),
            New("cf_d_bust01_R",  "Breast R",   0.020f, 0.55f, 1.9f, 0.16f, true, 1.25f),
            New("cf_s_bust02_L",  "Breast L 2", 0.012f, 0.60f, 2.2f, 0.16f, true, 1.35f),
            New("cf_s_bust02_R",  "Breast R 2", 0.012f, 0.60f, 2.2f, 0.16f, true, 1.35f),

            New("cf_s_spine02",   "Belly",       0.012f, 0.50f, 2.1f, 0.22f, true, 1.00f),
            New("cf_s_waist01",   "Waist upper", 0.010f, 0.45f, 2.2f, 0.24f, true, 0.90f),
            New("cf_s_waist02",   "Waist",       0.012f, 0.50f, 2.1f, 0.22f, true, 1.00f),

            New("cf_d_siri01_L",  "Butt L",     0.016f, 0.60f, 2.0f, 0.18f, true, 1.15f),
            New("cf_d_siri01_R",  "Butt R",     0.016f, 0.60f, 2.0f, 0.18f, true, 1.15f),

            // Limbs sag less and firmer: more of them is bone and muscle, so they sit higher in
            // frequency and closer to critically damped.
            New("cf_s_thigh01_L", "Thigh L",    0.010f, 0.40f, 2.4f, 0.26f, true, 0.85f),
            New("cf_s_thigh01_R", "Thigh R",    0.010f, 0.40f, 2.4f, 0.26f, true, 0.85f),
            New("cf_d_thigh02_L", "Thigh L 2",  0.008f, 0.45f, 2.6f, 0.26f, true, 0.90f),
            New("cf_d_thigh02_R", "Thigh R 2",  0.008f, 0.45f, 2.6f, 0.26f, true, 0.90f),

            New("cf_s_arm01_L",   "Upper arm L", 0.006f, 0.35f, 2.8f, 0.28f, true, 0.80f),
            New("cf_s_arm01_R",   "Upper arm R", 0.006f, 0.35f, 2.8f, 0.28f, true, 0.80f),
            New("cf_s_arm02_L",   "Forearm L",   0.004f, 0.30f, 3.0f, 0.30f, false, 0.75f),
            New("cf_s_arm02_R",   "Forearm R",   0.004f, 0.30f, 3.0f, 0.30f, false, 0.75f),

            // Shoulders. The outer pair carries flesh and squashes; the inner pair is the one
            // place rotation earns a non-zero default, the same conclusion the jiggle table came
            // to - a shoulder dropping under load leans as much as it travels.
            New("cf_s_shoulder02_L", "Shoulder L",   0.006f, 0.30f, 2.6f, 0.26f, true, 0.85f),
            New("cf_s_shoulder02_R", "Shoulder R",   0.006f, 0.30f, 2.6f, 0.26f, true, 0.85f),
            New("cf_d_shoulder_L",   "Shoulder L 2", 0.005f, 0.20f, 2.4f, 0.28f, true, 0.80f,
                lean: 0.15f),
            New("cf_d_shoulder_R",   "Shoulder R 2", 0.005f, 0.20f, 2.4f, 0.28f, true, 0.80f,
                lean: 0.15f),

            // Hair at the side of the head. Not flesh, but it hangs and swings for exactly the
            // same reason, and it is the one new part that reads from any distance.
            New("a_n_headside",      "Hair side",    0.008f, 0.45f, 2.4f, 0.22f, true, 1.00f,
                lean: 0.10f),

            // Neck and head travel and lean but never SPREAD: scaling either one distorts the
            // face and the hairline, which is a different kind of wrong from soft tissue
            // flattening. Off by default - a head that sags is a strong look to opt into, not to
            // find halfway through a shot.
            New("cf_j_neck",         "Neck",         0.004f, 0.00f, 2.0f, 0.34f, false, 0.70f,
                lean: 0.05f),
            New("cf_j_head",         "Head",         0.004f, 0.00f, 1.9f, 0.38f, false, 0.70f,
                lean: 0.06f),

            // Eyes: shrink-only, and never any lean. The volume-preserving spread gives back
            // across the motion what it takes along it, which is right for flesh and wrong for an
            // eye - a pupil that bulges outward reads as a rendering fault the instant it
            // happens, however small. Rotation is worse still, so it is structurally zero here.
            New("cf_J_hitomi_tx_L",  "Eye L",        0.001f, 0.20f, 5.0f, 0.30f, false, 0.60f,
                contract: true),
            New("cf_J_hitomi_tx_R",  "Eye R",        0.001f, 0.20f, 5.0f, 0.30f, false, 0.60f,
                contract: true),

            // Small and close-up only, so all three are opt-in.
            New("cf_j_kokan",        "Kokan",        0.004f, 0.35f, 3.4f, 0.24f, false, 0.80f),
            // Ana rides on the butt and waist sag (see Preset.Follow) with only 3 mm of its own.
            New("cf_j_ana",          "Ana",          0.003f, 0.30f, 3.6f, 0.24f, false, 0.75f,
                follow: new[] { "cf_d_siri01_L", "cf_d_siri01_R", "cf_s_waist02" },
                slack: 0.003f),
            New("cf_s_spine01",      "Lower back",   0.010f, 0.40f, 2.2f, 0.24f, false, 0.90f),

            // Face, off by default. A sagging cheek is striking in a close-up and wrong in
            // everything else, so it is opt-in rather than something to discover mid-shot.
            New("cf_J_FaceLow_tz", "Cheeks",    0.004f, 0.50f, 3.2f, 0.26f, false, 0.90f),
        };

        // The positional order here is NOT the field declaration order - `on` and `sensitivity`
        // are swapped relative to Preset. That is pre-existing and load-bearing for eighteen call
        // sites, so the two new columns go on the END as optional named arguments rather than
        // anywhere that would renumber what is already there.
        private static Preset New(string bone, string part, float weight, float spread,
                                  float frequency, float damping, bool on, float sensitivity,
                                  float lean = 0f, bool contract = false,
                                  string[] follow = null, float slack = 0f)
            => new Preset
            {
                Bone = bone, Part = part, Weight = weight, Spread = spread,
                Frequency = frequency, Damping = damping, DefaultOn = on,
                Sensitivity = sensitivity, Lean = lean, Contract = contract,
                Follow = follow, Slack = slack,
            };
    }
}
