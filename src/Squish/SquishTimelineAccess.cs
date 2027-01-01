// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// Everything that names a Timeline type, so the assembly is only touched when Timeline is
    /// installed and the plugin still loads without it. Every entry point checks Installed first,
    /// which is what keeps the JIT from resolving Timeline.dll on a machine that has none.
    ///
    /// Transport and duration are public static API. Only creating a new interpolable needs
    /// reflection, because Timeline keeps its model registry and its scene list private.
    /// </summary>
    internal static class SquishTimelineAccess
    {
        public static bool Installed => TimelineClock.Installed;

        private static global::Timeline.Timeline Instance()
        {
            if (!Chainloader.PluginInfos.TryGetValue(TimelineClock.TimelineGuid, out var info))
                return null;
            return info?.Instance as global::Timeline.Timeline;
        }

        // ---------------------------------------------------------------
        // Transport
        // ---------------------------------------------------------------

        public static float Duration
        {
            get
            {
                if (!Installed) return 0f;
                try { return global::Timeline.Timeline.duration; }
                catch { return 0f; }
            }
        }

        public static void Seek(float time)
        {
            if (!Installed) return;
            try { global::Timeline.Timeline.Seek(Mathf.Max(0f, time)); }
            catch { }
        }

        public static void Play()
        {
            if (!Installed) return;
            try { global::Timeline.Timeline.Play(); } catch { }
        }

        public static void Stop()
        {
            if (!Installed) return;
            try { global::Timeline.Timeline.Stop(); } catch { }
        }

        public static void Pause()
        {
            if (!Installed) return;
            try { global::Timeline.Timeline.Pause(); } catch { }
        }

        // ---------------------------------------------------------------
        // Interpolables
        // ---------------------------------------------------------------

        private static readonly FieldInfo ModelsField =
            AccessTools.Field(typeof(global::Timeline.Timeline), "_interpolableModelsDictionary");
        private static readonly FieldInfo SelectedOciField =
            AccessTools.Field(typeof(global::Timeline.Timeline), "_selectedOCI");
        private static readonly MethodInfo AddInterpolableMethod =
            AccessTools.Method(typeof(global::Timeline.Timeline), "AddInterpolable",
                new[] { typeof(global::Timeline.InterpolableModel) });
        private static readonly MethodInfo UpdateViewMethod =
            AccessTools.Method(typeof(global::Timeline.Timeline), "UpdateInterpolablesView");

        public static global::Timeline.Interpolable Find(
            Studio.ObjectCtrlInfo oci, string owner, string id)
        {
            if (!Installed || oci == null) return null;
            foreach (var i in global::Timeline.Timeline.GetAllInterpolables(false))
                if (i != null && i.oci == oci && i.owner == owner && i.id == id)
                    return i;
            return null;
        }

        /// <summary>
        /// The interpolable for one curve, created through Timeline's own add path if it does not
        /// exist yet.
        ///
        /// Timeline's AddInterpolable is used rather than building an Interpolable here, because
        /// its sequence is _selectedOCI -> new Interpolable -> _interpolables.Add ->
        /// _interpolablesTree.AddLeaf -> UpdateInterpolablesView, and the UI walks the TREE. Adding
        /// to the collection alone produces an interpolable that is real, holds keyframes, plays
        /// back - and is invisible, which is indistinguishable from a bake that silently did
        /// nothing.
        /// </summary>
        public static global::Timeline.Interpolable GetOrCreate(
            Studio.ObjectCtrlInfo oci, string owner, string id, out string error)
        {
            error = null;
            if (oci == null) { error = "no studio object for this character"; return null; }
            if (!Installed) { error = "Timeline not installed"; return null; }

            var existing = Find(oci, owner, id);
            if (existing != null) return existing;

            var model = FindModel(owner, id);
            if (model == null)
            {
                error = $"no '{owner}/{id}' interpolable model is registered";
                return null;
            }

            var instance = Instance();
            if (instance == null || SelectedOciField == null || AddInterpolableMethod == null)
            {
                error = "could not reach Timeline's add-interpolable path";
                return null;
            }

            // AddInterpolable works on whatever is selected, so the selection is pointed at this
            // character for the duration and put back afterwards.
            object previous = SelectedOciField.GetValue(instance);
            try
            {
                SelectedOciField.SetValue(instance, oci);
                AddInterpolableMethod.Invoke(instance, new object[] { model });
            }
            finally
            {
                SelectedOciField.SetValue(instance, previous);
            }

            var created = Find(oci, owner, id);
            if (created == null) { error = "Timeline did not create the interpolable"; return null; }
            return created;
        }

        /// <summary>Writes one keyframe of whatever type the interpolable already holds.</summary>
        public static void SetRaw(
            global::Timeline.Interpolable interpolable, float time, object value)
        {
            if (interpolable?.keyframes == null) return;
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            interpolable.keyframes[time] = new global::Timeline.Keyframe(value, interpolable, curve);
        }

        private static global::Timeline.InterpolableModel FindModel(string owner, string id)
        {
            var instance = Instance();
            if (instance == null || ModelsField == null) return null;
            if (!(ModelsField.GetValue(instance) is IDictionary dict)) return null;

            foreach (DictionaryEntry entry in dict)
            {
                if (!(entry.Value is IEnumerable models)) continue;
                foreach (var m in models)
                {
                    if (m is global::Timeline.InterpolableModel model &&
                        model.owner == owner && model.id == id)
                        return model;
                }
            }
            return null;
        }

        /// <summary>Writes one keyframe, replacing any already at that time.</summary>
        public static void SetValue(
            global::Timeline.Interpolable interpolable, float time, Vector3 value)
        {
            if (interpolable?.keyframes == null) return;
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            interpolable.keyframes[time] = new global::Timeline.Keyframe(value, interpolable, curve);
        }

        /// <summary>Redraws Timeline's interpolable and keyframe views after writing.</summary>
        public static void RefreshView()
        {
            if (!Installed) return;
            var instance = Instance();
            if (instance == null) return;
            try
            {
                UpdateViewMethod?.Invoke(instance, null);
                global::Timeline.Timeline.RefreshInterpolablesList();
            }
            catch { }
        }

        /// <summary>The studio object for a character, which every Timeline call is keyed on.</summary>
        public static Studio.ObjectCtrlInfo OciFor(ChaControl character)
        {
            if (character == null) return null;
            var studio = Studio.Studio.Instance;
            if (studio?.dicObjectCtrl == null) return null;

            foreach (var kv in studio.dicObjectCtrl)
                if ((kv.Value as Studio.OCIChar)?.charInfo == character) return kv.Value;
            return null;
        }
    }
}
