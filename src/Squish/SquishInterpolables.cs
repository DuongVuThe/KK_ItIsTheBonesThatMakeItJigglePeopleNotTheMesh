// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Globalization;
using System.Linq;
using System.Xml;
using KKAPI.Utilities;
using Studio;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// Timeline curves for the squish, one per part plus a couple of masters.
    ///
    /// The bones ARE exposed here, which is the opposite of the choice the jiggle plugin made, and
    /// the difference is worth stating because it looks inconsistent otherwise. Jiggle's bone
    /// motion is derived from the driver every frame, so a keyframe on it would be overwritten
    /// before it was ever drawn. These curves are the BAKE TARGET: a part whose curve is being
    /// interpolated this frame skips its own simulation and takes the keyframed value instead, so
    /// the curve is the authority rather than something the solver fights.
    ///
    /// What is keyed is the sag in the bone's parent space, not the final offset. Everything else -
    /// the saturation against the limit, the volume-preserving spread that turns sag into shape -
    /// is a pure function of that one vector, so keying it means a baked scene still respects a
    /// Limit or Spread changed afterwards, and one Vector3 per part is enough where three curves
    /// would otherwise be needed.
    ///
    /// A separate model id per bone rather than one model with a bone parameter: Timeline hashes an
    /// interpolable from its owner, id and object, and relying on the parameter to separate two
    /// curves on the same character is a bet on an implementation detail that is not worth making.
    /// </summary>
    internal static class SquishInterpolables
    {
        public const string Owner = "Squish";

        /// <summary>Model id for one part's sag curve. Also what the bake looks up.</summary>
        public static string SagId(string bone) => "sag." + bone;

        public static void RegisterAll()
        {
            if (!TimelineCompatibility.IsTimelineAvailable())
            {
                SquishPlugin.Log.LogWarning("Timeline not installed - squish cannot be baked.");
                return;
            }

            int count = 0;
            foreach (var preset in SquishBones.Table)
                count += AddSag(preset.Bone, preset.Part) ? 1 : 0;

            count += AddFloat("amount", "Squish: amount",
                (rig, v) => rig.Amount = v, rig => rig.Amount) ? 1 : 0;
            count += AddFloat("enabled", "Squish: enabled",
                (rig, v) => rig.Enabled = v > 0.5f, rig => rig.Enabled ? 1f : 0f) ? 1 : 0;

            SquishPlugin.Log.LogInfo($"Registered {count} squish interpolable(s) with Timeline.");
        }

        private static bool AddSag(string bone, string part)
        {
            try
            {
                TimelineCompatibility.AddInterpolableModelDynamic<Vector3, string>(
                    owner: Owner,
                    id: SagId(bone),
                    name: "Squish: " + part,
                    interpolateBefore: (oci, param, left, right, factor) =>
                    {
                        var target = TargetFor(oci, bone);
                        if (target == null) return;

                        target.Sag = Vector3.LerpUnclamped(left, right, factor);

                        // Stamped, not a flag that must be cleared: the rig checks this against
                        // the current frame, so a curve that stops being applied - playback
                        // stopped, keyframes deleted - hands the part back to the simulation on
                        // its own, with nothing to reset and nothing left stuck.
                        target.DrivenFrame = Time.frameCount;
                    },
                    interpolateAfter: null,
                    isCompatibleWithTarget: oci => oci is OCIChar,
                    getValue: (oci, param) => TargetFor(oci, bone)?.Sag ?? Vector3.zero,
                    readValueFromXml: (param, node) => new Vector3(
                        ReadFloat(node, "x"), ReadFloat(node, "y"), ReadFloat(node, "z")),
                    writeValueToXml: (param, writer, value) =>
                    {
                        writer.WriteAttributeString("x", Write(value.x));
                        writer.WriteAttributeString("y", Write(value.y));
                        writer.WriteAttributeString("z", Write(value.z));
                    },
                    getParameter: oci => "",
                    readParameterFromXml: (oci, node) => "",
                    writeParameterToXml: (oci, writer, param) => { },
                    // Never false: a character whose rig has not been added back yet must not have
                    // a whole baked take discarded on its behalf.
                    checkIntegrity: (oci, param, left, right) => true,
                    useOciInHash: true,
                    getFinalName: (label, oci, param) => label,
                    shouldShow: (oci, param) => RigFor(oci) != null);
                return true;
            }
            catch (Exception e)
            {
                SquishPlugin.Log.LogError($"Could not register squish curve for '{bone}': {e}");
                return false;
            }
        }

        private static bool AddFloat(string id, string name,
                                     Action<SquishRig, float> set, Func<SquishRig, float> get)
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
                        if (rig != null) set(rig, Mathf.Lerp(left, right, factor));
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
                        writer.WriteAttributeString("value", Write(value)),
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
                SquishPlugin.Log.LogError($"Could not register squish interpolable '{id}': {e}");
                return false;
            }
        }

        internal static SquishRig RigFor(ObjectCtrlInfo oci)
        {
            var character = (oci as OCIChar)?.charInfo;
            if (character == null || SquishRunner.Instance == null) return null;
            return SquishRunner.Instance.Rigs.FirstOrDefault(r => r.Character == character);
        }

        private static SquishRig.Target TargetFor(ObjectCtrlInfo oci, string bone)
            => RigFor(oci)?.TargetByBone(bone);

        private static string Write(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static float ReadFloat(XmlNode node, string attribute)
        {
            var value = node?.Attributes?[attribute]?.Value;
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture,
                out float parsed) ? parsed : 0f;
        }
    }
}
