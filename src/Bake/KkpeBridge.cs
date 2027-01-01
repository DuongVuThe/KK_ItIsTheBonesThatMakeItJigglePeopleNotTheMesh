// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BakeShared
{
    /// <summary>
    /// Reaches into KKPE far enough to bake into its bone curves instead of ours.
    ///
    /// The point of the exercise is that a KKPE-owned curve does not need THIS plugin to play back.
    /// Timeline never touches a bone itself - it stores a value and calls whoever registered the
    /// model - so a bake always depends on some plugin being present, and the only real choice is
    /// which one. KKPE is a reasonable answer because a scene that uses these bones almost
    /// certainly has it already.
    ///
    /// Everything here is reflection and no compile-time reference, so the plugin loads normally on
    /// a machine without KKPE and merely reports the mode as unavailable.
    ///
    /// The one piece of cleverness worth flagging: the parameter object identifying WHICH bone a
    /// curve belongs to is a KKPE-internal type, and this code never learns what it is. KKPE's own
    /// GetParameter reads the bone currently selected in its BonesEditor, so pointing that at a
    /// bone and letting Timeline's add path call GetParameter itself produces a correctly shaped,
    /// correctly hashed parameter without a line of code that knows its type. Guessing that type
    /// would have been the fragile part of this.
    /// </summary>
    internal static class KkpeBridge
    {
        public const string Owner = "KKPE";
        public const string PositionId = "bonePos";
        public const string ScaleId = "boneScale";
        public const string RotationId = "boneRot";

        private static bool _resolved;
        private static System.Type _poseController, _bonesEditor;
        private static FieldInfo _bonesEditorField, _boneTargetField, _dirtyBonesField;
        private static MethodInfo _resetPos, _resetRotation, _resetScale;

        /// <summary>
        /// Presence is decided by whether the types resolve, not by a plugin GUID.
        ///
        /// A GUID is a string that has to be remembered correctly, and getting it wrong reports
        /// "not installed" on a machine where it plainly is - which is exactly what happened here
        /// with a plausible-looking guess. The fields below are the ones this code actually needs;
        /// if they resolve the feature works, and if they do not it could not have worked whatever
        /// any registry said.
        /// </summary>
        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;

            _poseController = AccessTools.TypeByName("HSPE.PoseController");
            _bonesEditor = AccessTools.TypeByName("HSPE.AMModules.BonesEditor");
            if (_poseController == null || _bonesEditor == null) return;

            _bonesEditorField = AccessTools.Field(_poseController, "_bonesEditor");
            _boneTargetField = AccessTools.Field(_bonesEditor, "_boneTarget");

            // The set of bones KKPE has taken over, and the three calls that hand one back.
            // Each Reset ends in SetBoneNotDirtyIf, which drops the bone from the dictionary once
            // all three channels are clear - so all three have to be called, not just position.
            _dirtyBonesField = AccessTools.Field(_bonesEditor, "_dirtyBones");
            var signature = new[] { typeof(Transform), typeof(Transform), typeof(bool), typeof(int) };
            _resetPos = AccessTools.Method(_bonesEditor, "ResetBonePos", signature);
            _resetRotation = AccessTools.Method(_bonesEditor, "ResetBoneRot", signature);
            _resetScale = AccessTools.Method(_bonesEditor, "ResetBoneScale", signature);
        }

        private static void Warn(string text) => BodyBake.Warn(text);

        /// <summary>Whether the release path resolved. Separate from Installed: baking works without it.</summary>
        public static bool CanRelease
        {
            get
            {
                Resolve();
                return _dirtyBonesField != null && _resetPos != null &&
                       _resetRotation != null && _resetScale != null;
            }
        }

        public static bool Installed
        {
            get
            {
                Resolve();
                return _bonesEditorField != null && _boneTargetField != null;
            }
        }

        /// <summary>
        /// KKPE's editor for one character, reached the same way KKPE's own GetParameter does:
        /// off the studio object's guide transform rather than off the ChaControl, because that is
        /// the object KKPE actually puts its controller on.
        /// </summary>
        private static object BonesEditorFor(Studio.ObjectCtrlInfo oci)
        {
            if (!Installed || oci?.guideObject?.transformTarget == null) return null;

            var controller = oci.guideObject.transformTarget.GetComponent(_poseController);
            if (controller == null) return null;

            return _bonesEditorField.GetValue(controller);
        }

        /// <summary>Whether this character has a KKPE controller at all.</summary>
        public static bool Ready(Studio.ObjectCtrlInfo oci) => BonesEditorFor(oci) != null;

        /// <summary>The bone a parameter object refers to, without knowing the parameter's type.</summary>
        public static Transform BoneOf(object parameter)
        {
            if (parameter == null) return null;
            if (parameter is Transform direct) return direct;

            var type = parameter.GetType();

            var field = AccessTools.Field(type, "value");
            if (field != null && typeof(Transform).IsAssignableFrom(field.FieldType))
                return field.GetValue(parameter) as Transform;

            var property = AccessTools.Property(type, "value");
            if (property != null && typeof(Transform).IsAssignableFrom(property.PropertyType))
                return property.GetValue(parameter, null) as Transform;

            return null;
        }

        /// <summary>
        /// Points KKPE's bone selection at one bone and returns what was there, so the caller can
        /// put it back. Set directly rather than through ChangeBoneTarget, which also pushes undo
        /// state and moves the UI - side effects nobody asked for from a bake.
        /// </summary>
        public static object SwapBoneTarget(Studio.ObjectCtrlInfo oci, Transform bone)
        {
            var editor = BonesEditorFor(oci);
            if (editor == null) return null;

            var previous = _boneTargetField.GetValue(editor);
            _boneTargetField.SetValue(editor, bone);
            return previous;
        }

        public static void RestoreBoneTarget(Studio.ObjectCtrlInfo oci, object previous)
        {
            var editor = BonesEditorFor(oci);
            if (editor == null) return;
            _boneTargetField.SetValue(editor, previous);
        }

        /// <summary>
        /// Whether KKPE has taken ownership of this bone.
        ///
        /// Worth stating plainly, because it is the part of a KKPE bake that outlives the bake.
        /// Writing a bone through KKPE puts it in _dirtyBones, and from then on KKPE assigns that
        /// bone's local transform outright in its own LateUpdate - every frame, whether or not
        /// Timeline still exists, whether or not there is a curve left to read. Deleting the
        /// timeline removes the keyframes and nothing else; the ownership is KKPE's state, not
        /// Timeline's, and only KKPE can be asked to give it up.
        /// </summary>
        public static bool Holds(Studio.ObjectCtrlInfo oci, Transform bone)
        {
            if (!CanRelease || bone == null) return false;

            var editor = BonesEditorFor(oci);
            if (editor == null) return false;

            var dirty = _dirtyBonesField.GetValue(editor) as System.Collections.IDictionary;
            return dirty != null && dirty.Contains(bone.gameObject);
        }

        /// <summary>
        /// Hands one bone back, so whatever was driving it before can drive it again.
        ///
        /// All three channels, because KKPE only releases a bone once position, rotation and
        /// scale are all clear - a bone left dirty on one channel is still assigned every frame,
        /// which looks exactly like not having released it at all.
        ///
        /// This restores the bone's original values as a side effect, which is the point: it is
        /// the same thing KKPE's own reset buttons do.
        /// </summary>
        public static bool Release(Studio.ObjectCtrlInfo oci, Transform bone)
        {
            if (!Holds(oci, bone)) return false;

            var editor = BonesEditorFor(oci);
            if (editor == null) return false;

            foreach (var reset in new[] { _resetPos, _resetRotation, _resetScale })
            {
                try { reset.Invoke(editor, new object[] { bone, null, false, 0 }); }
                catch (System.Exception e)
                {
                    Warn(
                        $"KKPE would not release '{bone.name}' ({reset.Name}): {e.Message}");
                    return false;
                }
            }

            return !Holds(oci, bone);
        }

        // ---------------------------------------------------------------
        // A hand-made KKPE edit, kept through a bake
        // ---------------------------------------------------------------

        private static FieldInfo[] _channels;
        private static MethodInfo[] _set;

        private static bool ResolveEdits()
        {
            Resolve();
            if (_channels != null) return _channels[0] != null && _set[0] != null;
            var data = AccessTools.Inner(_bonesEditor, "TransformData");
            _channels = new[] { "position", "rotation", "scale" }
                .Select(n => data != null ? AccessTools.Field(data, n) : null).ToArray();
            _set = new[]
            {
                AccessTools.Method(_bonesEditor, "SetBonePosition", new[] { typeof(Transform), typeof(Vector3) }),
                AccessTools.Method(_bonesEditor, "SetBoneRotation", new[] { typeof(Transform), typeof(Quaternion) }),
                AccessTools.Method(_bonesEditor, "SetBoneScale", new[] { typeof(Transform), typeof(Vector3) }),
            };
            return _channels[0] != null && _set[0] != null;
        }

        /// <summary>
        /// What KKPE holds this bone at, as text ("" when it holds nothing). A bake writes over it, so it is kept
        /// and given back when the bake is cleared or made again.
        /// </summary>
        public static string ReadEdit(Studio.ObjectCtrlInfo oci, Transform bone)
        {
            if (!Holds(oci, bone) || !ResolveEdits()) return "";
            var data = (_dirtyBonesField.GetValue(BonesEditorFor(oci)) as System.Collections.IDictionary)?[bone.gameObject];
            if (data == null) return "";
            var parts = new List<string>();
            for (int c = 0; c < 3; c++)
            {
                object held = _channels[c]?.GetValue(data);
                if (held == null) continue;
                var type = held.GetType();
                if (!(bool)AccessTools.Property(type, "hasValue").GetValue(held, null)) continue;
                object value = AccessTools.Property(type, "value").GetValue(held, null);
                parts.Add("prs"[c] + ":" + (value is Quaternion q ? Text(q.x, q.y, q.z, q.w) : Text(((Vector3)value).x, ((Vector3)value).y, ((Vector3)value).z)));
            }
            return string.Join(";", parts.ToArray());
        }

        /// <summary>KKPE's own record of a bone it holds, for <see cref="Value"/>; null when it holds nothing.</summary>
        public static object DataOf(Studio.ObjectCtrlInfo oci, Transform bone)
            => Holds(oci, bone) && ResolveEdits() ? (_dirtyBonesField.GetValue(BonesEditorFor(oci)) as System.Collections.IDictionary)?[bone.gameObject] : null;

        private static readonly PropertyInfo[] _has = new PropertyInfo[3], _is = new PropertyInfo[3];

        /// <summary>What KKPE puts on one channel (0 position, 1 rotation, 2 scale) now.</summary>
        public static bool Value(object data, int channel, out object value)
        {
            value = null;
            object held = _channels[channel]?.GetValue(data);
            if (held == null) return false;
            if (_has[channel] == null)
            {
                _has[channel] = AccessTools.Property(held.GetType(), "hasValue");
                _is[channel] = AccessTools.Property(held.GetType(), "value");
            }
            if (!(bool)_has[channel].GetValue(held, null)) return false;
            value = _is[channel].GetValue(held, null);
            return true;
        }

        public static void WriteEdit(Studio.ObjectCtrlInfo oci, Transform bone, string edit)
        {
            if (string.IsNullOrEmpty(edit) || !ResolveEdits()) return;
            var editor = BonesEditorFor(oci);
            if (editor == null) return;
            foreach (var part in edit.Split(';'))
            {
                int c = part.Length > 2 ? "prs".IndexOf(part[0]) : -1;
                if (c < 0 || _set[c] == null) continue;
                var v = part.Substring(2).Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                if (v.Length != (c == 1 ? 4 : 3)) continue;
                _set[c].Invoke(editor, new object[] { bone, c == 1 ? (object)new Quaternion(v[0], v[1], v[2], v[3]) : new Vector3(v[0], v[1], v[2]) });
            }
        }

        private static string Text(params float[] v)
            => string.Join(",", v.Select(x => x.ToString("R", CultureInfo.InvariantCulture)).ToArray());
    }
}
