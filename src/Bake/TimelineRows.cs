// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;
using Row = Timeline.Interpolable;

namespace BakeShared
{
    /// <summary>The Timeline rows a bake writes: finding, adding and filling KKPE's bone rows.</summary>
    internal static class TimelineRows
    {
        private const string Guid = "com.joan6694.illusionplugins.timeline";

        public static bool Installed => Chainloader.PluginInfos.ContainsKey(Guid);

        private static readonly FieldInfo Models = AccessTools.Field(typeof(Timeline.Timeline), "_interpolableModelsDictionary");
        private static readonly FieldInfo SelectedOci = AccessTools.Field(typeof(Timeline.Timeline), "_selectedOCI");
        private static readonly MethodInfo AddRow = AccessTools.Method(typeof(Timeline.Timeline), "AddInterpolable", new[] { typeof(Timeline.InterpolableModel) });
        private static readonly MethodInfo UpdateView = AccessTools.Method(typeof(Timeline.Timeline), "UpdateInterpolablesView");

        private static Timeline.Timeline Instance
            => Chainloader.PluginInfos.TryGetValue(Guid, out var info) ? info?.Instance as Timeline.Timeline : null;

        public static readonly string[] Ids = { KkpeBridge.PositionId, KkpeBridge.RotationId, KkpeBridge.ScaleId };

        /// <summary>Every KKPE bone row of one Studio object, by bone and channel.</summary>
        public static Dictionary<Transform, Dictionary<string, Row>> BoneRows(Studio.ObjectCtrlInfo oci)
        {
            var map = new Dictionary<Transform, Dictionary<string, Row>>();
            foreach (var row in Timeline.Timeline.GetAllInterpolables(false))
            {
                if (row == null || row.oci != oci || row.owner != KkpeBridge.Owner || Array.IndexOf(Ids, row.id) < 0) continue;
                var bone = KkpeBridge.BoneOf(row.parameter);
                if (bone == null) continue;
                if (!map.TryGetValue(bone, out var rows)) map[bone] = rows = new Dictionary<string, Row>();
                rows[row.id] = row;
            }
            return map;
        }

        /// <summary>
        /// Adds a KKPE row through Timeline's own path (one added to its list by hand plays but never shows), with
        /// KKPE's bone selection pointed at the bone only for that moment.
        /// </summary>
        public static Row Add(Studio.ObjectCtrlInfo oci, string id, Transform bone, out string error)
        {
            error = null;
            var instance = Instance;
            var model = Model(instance, KkpeBridge.Owner, id);
            if (model == null || SelectedOci == null || AddRow == null) { error = "KKPE's '" + id + "' row type is not in Timeline"; return null; }

            object wasBone = KkpeBridge.SwapBoneTarget(oci, bone), wasOci = SelectedOci.GetValue(instance);
            try { SelectedOci.SetValue(instance, oci); AddRow.Invoke(instance, new object[] { model }); }
            finally { SelectedOci.SetValue(instance, wasOci); KkpeBridge.RestoreBoneTarget(oci, wasBone); }

            foreach (var row in Timeline.Timeline.GetAllInterpolables(false))
                if (row != null && row.oci == oci && row.owner == KkpeBridge.Owner && row.id == id && KkpeBridge.BoneOf(row.parameter) == bone) return row;
            error = "Timeline did not add the row";
            return null;
        }

        // --- Studio's handles ---

        private const string HandleOwner = "Timeline", HandleId = "guideObjectPos";
        private static readonly MethodInfo RemoveRow = AccessTools.Method(typeof(Timeline.Timeline), "RemoveInterpolable");
        private static readonly FieldInfo Selection = AccessTools.Field(typeof(Studio.GuideObjectManager), "hashSelectObject");

        /// <summary>The position row of one Studio handle, or null.</summary>
        public static Row HandleRow(Studio.ObjectCtrlInfo oci, Studio.GuideObject handle)
        {
            if (oci == null || handle == null) return null;
            foreach (var row in Timeline.Timeline.GetAllInterpolables(false))
                if (row != null && row.oci == oci && row.owner == HandleOwner && row.id == HandleId && ReferenceEquals(row.parameter, handle)) return row;
            return null;
        }

        /// <summary>Adds one through Timeline's own path, which makes it for whatever is selected at that moment.</summary>
        public static Row AddHandle(Studio.ObjectCtrlInfo oci, Studio.GuideObject handle, out string error)
        {
            error = null;
            var instance = Instance;
            var model = Model(instance, HandleOwner, HandleId);
            var selected = Singleton<Studio.GuideObjectManager>.IsInstance() ? Selection?.GetValue(Singleton<Studio.GuideObjectManager>.Instance) as HashSet<Studio.GuideObject> : null;
            if (model == null || SelectedOci == null || AddRow == null || selected == null || handle == null) { error = "Timeline's handle rows can't be reached"; return null; }

            var was = selected.ToArray();
            object wasOci = SelectedOci.GetValue(instance);
            try { selected.Clear(); selected.Add(handle); SelectedOci.SetValue(instance, oci); AddRow.Invoke(instance, new object[] { model }); }
            finally { SelectedOci.SetValue(instance, wasOci); selected.Clear(); foreach (var g in was) selected.Add(g); }

            var made = HandleRow(oci, handle);
            if (made == null) error = "Timeline did not add the row";
            return made;
        }

        public static void Remove(Row row) { if (Instance != null) RemoveRow?.Invoke(Instance, new object[] { row }); }

        private static Timeline.InterpolableModel Model(Timeline.Timeline instance, string owner, string id)
        {
            if (instance != null && Models?.GetValue(instance) is IDictionary dict)
                foreach (DictionaryEntry entry in dict)
                    if (entry.Value is IEnumerable list)
                        foreach (var m in list)
                            if (m is Timeline.InterpolableModel mm && mm.owner == owner && mm.id == id) return mm;
            return null;
        }

        /// <summary>One fitted key with its easing.</summary>
        public static void Put(Row row, CurveFit.Key key, object value)
            => row.keyframes[key.Time] = new Timeline.Keyframe(value, row, Curve(key.Ease));

        /// <summary>Writes a fitted take. <paramref name="value"/> gives the key's value for a recorded frame.</summary>
        public static void Write(Row row, List<CurveFit.Key> keys, Func<int, object> value)
        {
            foreach (var key in keys)
                Put(row, key, value(key.Sample));
        }

        private static AnimationCurve Curve(CurveFit.Knot[] ease)
            => ease == null
                ? AnimationCurve.Linear(0f, 0f, 1f, 1f)
                : new AnimationCurve(ease.Select(k => new UnityEngine.Keyframe((float)k.X, (float)k.Y, (float)k.M, (float)k.M)).ToArray());

        public static void Refresh()
        {
            var instance = Instance;
            if (instance == null) return;
            UpdateView?.Invoke(instance, null);
            Timeline.Timeline.RefreshInterpolablesList();
        }
    }
}
