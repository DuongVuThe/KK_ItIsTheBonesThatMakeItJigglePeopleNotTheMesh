// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Globalization;
using System.Linq;
using System.Xml;
using KKAPI.Utilities;
using Studio;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// Timeline control over the jiggle, per character.
    ///
    /// Registered against the character itself, so it sits with the rest of that character's
    /// curves rather than somewhere separate. What is worth animating is the AMOUNT: a shot often
    /// wants the jiggle to build as the motion does, or to stop dead on an impact, and neither is
    /// expressible by a single value for the whole timeline.
    ///
    /// The bones are exposed too, but only as BAKE TARGETS, and the distinction matters. A
    /// keyframe on a value the solver recomputes every frame would be overwritten before it was
    /// ever drawn, which is why these were left out originally. What makes them work now is that a
    /// part whose curve is being interpolated skips its own simulation entirely and takes the
    /// keyframed value instead, so the curve is the authority rather than something the solver
    /// fights.
    ///
    /// What is keyed is the SPRING - the raw displacement in bone space - not the finished offset.
    /// The offset, the volume-preserving squash and the twist are all pure functions of that one
    /// vector, so keying it means a baked scene still respects an Amount or a Squash changed
    /// afterwards, and one Vector3 per part covers what would otherwise need three curves.
    ///
    /// A separate model id per bone rather than one model with a bone parameter: Timeline hashes
    /// an interpolable from its owner, id and object, and relying on the parameter to separate two
    /// curves on the same character is a bet on an implementation detail not worth making.
    /// </summary>
    internal static class JiggleInterpolables
    {
        public const string Owner = "Jiggle";

        public static void RegisterAll()
        {
            if (!TimelineCompatibility.IsTimelineAvailable())
            {
                JigglePlugin.Log.LogWarning("Timeline not installed — jiggle cannot be keyframed.");
                return;
            }

            int count = 0;
            foreach (var preset in JiggleBones.Table)
                count += AddSpring(preset.Bone, preset.Part) ? 1 : 0;

            count += Add("amount", "Jiggle: amount",
                (rig, v) => rig.Scale = v, rig => rig.Scale) ? 1 : 0;
            count += Add("hitStrength", "Jiggle: hit strength", (rig, v) => rig.HitStrength = v, rig => rig.HitStrength) ? 1 : 0;
            count += Add("bodyRock", "Jiggle: body rock", (rig, v) => rig.Rock = v, rig => rig.Rock) ? 1 : 0;
            count += Add("enabled", "Jiggle: enabled",
                (rig, v) => rig.Enabled = v > 0.5f, rig => rig.Enabled ? 1f : 0f) ? 1 : 0;

            count += AddSlap(SlapLayer.LeftId, "Jiggle: slap left") ? 1 : 0;
            count += AddSlap(SlapLayer.RightId, "Jiggle: slap right") ? 1 : 0;

            JigglePlugin.Log.LogInfo($"Registered {count} jiggle interpolable(s) with Timeline.");
        }

        /// <summary>Model id for one part's spring curve. Also what the bake looks up.</summary>
        public static string SpringId(string bone) => "spring." + bone;

        private static bool AddSpring(string bone, string part)
        {
            try
            {
                TimelineCompatibility.AddInterpolableModelDynamic<Vector3, string>(
                    owner: Owner,
                    id: SpringId(bone),
                    name: "Jiggle: " + part,
                    interpolateBefore: (oci, param, left, right, factor) =>
                    {
                        var target = RigFor(oci)?.TargetByBone(bone);
                        if (target == null) return;

                        target.Spring = Vector3.LerpUnclamped(left, right, factor);
                        target.DrivenFrame = Time.frameCount;
                    },
                    interpolateAfter: null,
                    isCompatibleWithTarget: oci => oci is OCIChar,
                    getValue: (oci, param) => RigFor(oci)?.TargetByBone(bone)?.Spring ?? Vector3.zero,
                    readValueFromXml: (param, node) => new Vector3(
                        ReadFloat(node, "x"), ReadFloat(node, "y"), ReadFloat(node, "z")),
                    writeValueToXml: (param, writer, value) =>
                    {
                        writer.WriteAttributeString("x",
                            value.x.ToString(CultureInfo.InvariantCulture));
                        writer.WriteAttributeString("y",
                            value.y.ToString(CultureInfo.InvariantCulture));
                        writer.WriteAttributeString("z",
                            value.z.ToString(CultureInfo.InvariantCulture));
                    },
                    getParameter: oci => "",
                    readParameterFromXml: (oci, node) => "",
                    writeParameterToXml: (oci, writer, param) => { },
                    checkIntegrity: (oci, param, left, right) => true,
                    useOciInHash: true,
                    getFinalName: (label, oci, param) => label,
                    shouldShow: (oci, param) => RigFor(oci) != null);
                return true;
            }
            catch (Exception e)
            {
                JigglePlugin.Log.LogError($"Could not register jiggle curve for '{bone}': {e}");
                return false;
            }
        }

        private static bool Add(string id, string name,
                                Action<JiggleRig, float> set, Func<JiggleRig, float> get)
        {
            try
            {
                TimelineCompatibility.AddInterpolableModelDynamic<float, string>(
                    owner: Owner,
                    id: id,
                    name: name,
                    interpolateBefore: (oci, param, left, right, factor) =>
                    {
                        var rig = RigFor(oci);
                        if (rig != null) set(rig, Mathf.LerpUnclamped(left, right, factor));
                    },
                    interpolateAfter: null,
                    isCompatibleWithTarget: oci => oci is OCIChar,
                    getValue: (oci, param) =>
                    {
                        var rig = RigFor(oci);
                        return rig != null ? get(rig) : 1f;
                    },
                    readValueFromXml: (param, node) => ReadFloat(node, "value"),
                    writeValueToXml: (param, writer, value) =>
                        writer.WriteAttributeString("value",
                            value.ToString(CultureInfo.InvariantCulture)),
                    getParameter: oci => "",
                    readParameterFromXml: (oci, node) => "",
                    writeParameterToXml: (oci, writer, param) => { },
                    // Never false: a character whose rig has not been added yet must not have its
                    // keyframes discarded for it.
                    checkIntegrity: (oci, param, left, right) => true,
                    useOciInHash: true,
                    getFinalName: (label, oci, param) => label,
                    shouldShow: (oci, param) => RigFor(oci) != null);
                return true;
            }
            catch (Exception e)
            {
                JigglePlugin.Log.LogError($"Could not register jiggle interpolable '{id}': {e}");
                return false;
            }
        }

        /// <summary>
        /// A row whose keys are slaps. Nothing happens between them, so there is nothing to interpolate: SlapLayer
        /// reads the keys itself. A key made in Timeline takes the angle and strength the window shows.
        /// </summary>
        private static bool AddSlap(string id, string name)
        {
            try
            {
                TimelineCompatibility.AddInterpolableModelDynamic<Slap, string>(
                    owner: Owner,
                    id: id,
                    name: name,
                    interpolateBefore: (oci, param, a, b, factor) => { },
                    interpolateAfter: null,
                    isCompatibleWithTarget: oci => oci is OCIChar,
                    getValue: (oci, param) => RigFor(oci)?.Slaps.Hand ?? new Slap(30f, 15f, 1f),
                    readValueFromXml: (param, node) => new Slap(ReadFloat(node, "around", 0f), ReadFloat(node, "up", 0f), ReadFloat(node, "strength", 1f)),
                    writeValueToXml: (param, writer, value) =>
                    {
                        writer.WriteAttributeString("around", value.Around.ToString("R", CultureInfo.InvariantCulture));
                        writer.WriteAttributeString("up", value.Up.ToString("R", CultureInfo.InvariantCulture));
                        writer.WriteAttributeString("strength", value.Strength.ToString("R", CultureInfo.InvariantCulture));
                    },
                    getParameter: oci => "",
                    readParameterFromXml: (oci, node) => "",
                    writeParameterToXml: (oci, writer, param) => { },
                    checkIntegrity: (oci, param, left, r) => true,
                    useOciInHash: true,
                    getFinalName: (label, oci, param) => label,
                    shouldShow: (oci, param) => RigFor(oci) != null);
                return true;
            }
            catch (Exception e)
            {
                JigglePlugin.Log.LogError($"Could not register the slap row '{id}': {e}");
                return false;
            }
        }

        internal static JiggleRig RigFor(ObjectCtrlInfo oci)
        {
            var character = (oci as OCIChar)?.charInfo;
            if (character == null || JiggleRunner.Instance == null) return null;
            return JiggleRunner.Instance.Rigs.FirstOrDefault(r => r.Character == character);
        }

        private static float ReadFloat(XmlNode node, string attribute, float fallback = 1f)
        {
            var value = node?.Attributes?[attribute]?.Value;
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture,
                out float parsed) ? parsed : fallback;
        }
    }
}
