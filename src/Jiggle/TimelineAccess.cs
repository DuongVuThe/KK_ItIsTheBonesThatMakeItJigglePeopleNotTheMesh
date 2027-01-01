// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Globalization;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// Everything that names a Timeline type, so the assembly is only resolved when Timeline is
    /// installed and the plugin still loads without it.
    ///
    /// Reading is entirely public API — GetAllInterpolables, and Interpolable.keyframes is a public
    /// SortedList. Only creating a NEW interpolable needs reflection, because Timeline keeps its
    /// model registry and its scene list private.
    /// </summary>
    internal static class TimelineAccess
    {
        internal const string TimelineGuid = "com.joan6694.illusionplugins.timeline";

        public static bool Installed => Chainloader.PluginInfos.ContainsKey(TimelineGuid);

        private static global::Timeline.Timeline Instance()
        {
            if (!Chainloader.PluginInfos.TryGetValue(TimelineGuid, out var info)) return null;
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
        // Reading
        // ---------------------------------------------------------------

        internal class InterpolableInfo
        {
            public global::Timeline.Interpolable Interpolable;
            public string Label;
            public int KeyframeCount;
            public bool IsVector;      // only position-like curves can drive detection
        }

        /// <summary>Interpolables in the current scene, newest listing each time.</summary>
        public static List<InterpolableInfo> ListInterpolables()
        {
            var list = new List<InterpolableInfo>();
            if (!Installed) return list;

            foreach (var i in global::Timeline.Timeline.GetAllInterpolables(false))
            {
                if (i == null) continue;
                string label = !string.IsNullOrEmpty(i.alias) ? i.alias : i.name;
                bool isVector = i.keyframes != null && i.keyframes.Count > 0 &&
                                i.keyframes.Values.First()?.value is Vector3;

                list.Add(new InterpolableInfo
                {
                    Interpolable = i,
                    Label = label,
                    KeyframeCount = i.keyframes?.Count ?? 0,
                    IsVector = isVector,
                });
            }

            list.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.Ordinal));
            return list;
        }

        /// <summary>The reference curve as time/position samples, in time order.</summary>
        public static List<ContactFinder.Sample> ReadSamples(global::Timeline.Interpolable interpolable)
        {
            var samples = new List<ContactFinder.Sample>();
            if (interpolable?.keyframes == null) return samples;

            foreach (var kv in interpolable.keyframes)
            {
                if (kv.Value?.value is Vector3 v)
                    samples.Add(new ContactFinder.Sample { Time = kv.Key, Value = v });
            }
            return samples;
        }

        /// <summary>Value at (or nearest to) a given time — the apex the user picked.</summary>
        public static bool TryValueAt(
            global::Timeline.Interpolable interpolable, float time, out Vector3 value)
        {
            value = Vector3.zero;
            if (interpolable?.keyframes == null || interpolable.keyframes.Count == 0) return false;

            float bestDelta = float.MaxValue;
            foreach (var kv in interpolable.keyframes)
            {
                if (!(kv.Value?.value is Vector3 v)) continue;
                float d = Mathf.Abs(kv.Key - time);
                if (d < bestDelta) { bestDelta = d; value = v; }
            }
            return bestDelta < float.MaxValue;
        }

        // ---------------------------------------------------------------
        // Writing
        // ---------------------------------------------------------------

        private static readonly FieldInfo ModelsField =
            AccessTools.Field(typeof(global::Timeline.Timeline), "_interpolableModelsDictionary");
        private static readonly FieldInfo InterpolablesField =
            AccessTools.Field(typeof(global::Timeline.Timeline), "_interpolables");
        private static readonly FieldInfo SelectedOciField =
            AccessTools.Field(typeof(global::Timeline.Timeline), "_selectedOCI");
        private static readonly MethodInfo AddInterpolableMethod =
            AccessTools.Method(typeof(global::Timeline.Timeline), "AddInterpolable",
                new[] { typeof(global::Timeline.InterpolableModel) });
        private static readonly MethodInfo UpdateViewMethod =
            AccessTools.Method(typeof(global::Timeline.Timeline), "UpdateInterpolablesView");

        /// <summary>
        /// The interpolable that toggles an object on and off, creating it if the item does not
        /// have one yet. This is the curve a sound item is driven by: enabling it fires the sound.
        /// </summary>
        public static global::Timeline.Interpolable GetOrCreateObjectEnabled(
            Studio.ObjectCtrlInfo oci, out string error)
            => GetOrCreate(oci, "Timeline", "objectEnabled", out error);

        /// <summary>An existing curve for this object, or null. No creation, no side effects.</summary>
        public static global::Timeline.Interpolable Find(
            Studio.ObjectCtrlInfo oci, string owner, string id)
        {
            if (!Installed || oci == null) return null;
            foreach (var i in global::Timeline.Timeline.GetAllInterpolables(false))
                if (i != null && i.oci == oci && i.owner == owner && i.id == id)
                    return i;
            return null;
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

        /// <param name="id">Null matches any id under that owner, for plugins that use one model.</param>
        public static global::Timeline.Interpolable GetOrCreate(
            Studio.ObjectCtrlInfo oci, string owner, string id, out string error)
        {
            error = null;
            if (oci == null) { error = "no object"; return null; }
            if (!Installed) { error = "Timeline not installed"; return null; }

            foreach (var i in global::Timeline.Timeline.GetAllInterpolables(false))
            {
                if (i != null && i.oci == oci && i.owner == owner && (id == null || i.id == id))
                    return i;
            }

            var model = FindModel(owner, id);
            if (model == null)
            {
                var all = ListModels();
                error = $"no '{owner}' interpolable model" + (id == null ? "" : $" with id '{id}'") +
                        $" among {all.Count} registered";
                JigglePlugin.Log.LogWarning(error + ". Registered: " +
                    string.Join(", ", all.Take(40).ToArray()));
                return null;
            }

            // Timeline's own AddInterpolable is used rather than building the Interpolable here.
            // Its sequence is _selectedOCI -> new Interpolable -> _interpolables.Add ->
            // _interpolablesTree.AddLeaf -> UpdateInterpolablesView, and the UI walks the TREE.
            // Adding only to the dictionary left the interpolable real but invisible, which is
            // exactly how this looked like "no keyframes were added".
            var instance = Instance();
            if (instance == null || SelectedOciField == null || AddInterpolableMethod == null)
            {
                error = "could not reach Timeline's add-interpolable path";
                return null;
            }

            // AddInterpolable works on whatever is selected, so the selection is pointed at this
            // item for the duration and put back afterwards.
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

            var created = global::Timeline.Timeline.GetAllInterpolables(false)
                .FirstOrDefault(i => i != null && i.oci == oci &&
                                     i.owner == owner && (id == null || i.id == id));
            if (created == null)
            {
                error = "Timeline did not create the interpolable";
                return null;
            }

            JigglePlugin.Log.LogInfo($"Added a '{owner}' interpolable via Timeline's own path.");
            return created;
        }

        private static readonly FieldInfo SelectedInterpolablesField =
            AccessTools.Field(typeof(global::Timeline.Timeline), "_selectedInterpolables");

        internal class Selection
        {
            public global::Timeline.Interpolable Interpolable;
            public float? Time;        // set when a keyframe was selected, not just a row
            public string Problem;
        }

        /// <summary>
        /// Whatever is selected in Timeline right now.
        ///
        /// Selecting the apex keyframe gives both the reference AND its exact time, which is far
        /// less error-prone than matching an interpolable by name and then typing a time - names
        /// repeat between characters, and keyframe times carry more decimals than anyone wants to
        /// transcribe.
        /// </summary>
        public static Selection GetSelection()
        {
            var result = new Selection();
            if (!Installed) { result.Problem = "Timeline not installed"; return result; }

            foreach (var kv in global::Timeline.Timeline.GetSelectedKeyframes())
            {
                if (kv.Value?.parent == null) continue;
                result.Interpolable = kv.Value.parent;
                result.Time = kv.Key;
                return result;
            }

            // No keyframe selected: fall back to a selected interpolable row, which still
            // identifies the reference even though it cannot supply a time.
            var instance = Instance();
            if (instance != null && SelectedInterpolablesField != null &&
                SelectedInterpolablesField.GetValue(instance) is IEnumerable selected)
            {
                foreach (var o in selected)
                {
                    if (o is global::Timeline.Interpolable i) { result.Interpolable = i; return result; }
                }
            }

            result.Problem = "nothing selected in Timeline";
            return result;
        }

        /// <summary>Selected keys of this character's slap rows.</summary>
        public static List<KeyValuePair<float, global::Timeline.Keyframe>> SelectedSlaps(Studio.ObjectCtrlInfo oci)
        {
            var list = new List<KeyValuePair<float, global::Timeline.Keyframe>>();
            if (!Installed || oci == null) return list;
            foreach (var kv in global::Timeline.Timeline.GetSelectedKeyframes())
                if (kv.Value?.parent != null && kv.Value.parent.oci == oci && kv.Value.value is Slap) list.Add(kv);
            return list;
        }

        /// <summary>Writes a slap at the playhead; one already there is replaced.</summary>
        public static bool AddSlap(Studio.ObjectCtrlInfo oci, bool right, Slap slap, out string error)
        {
            var row = GetOrCreate(oci, JiggleInterpolables.Owner, right ? SlapLayer.RightId : SlapLayer.LeftId, out error);
            if (row == null) return false;
            float now = global::Timeline.Timeline.playbackTime;
            foreach (var near in row.keyframes.Keys.Where(k => Mathf.Abs(k - now) < 0.001f).ToList()) row.keyframes.Remove(near);
            row.keyframes[now] = new global::Timeline.Keyframe(slap, row, AnimationCurve.Linear(0f, 0f, 1f, 1f));
            RefreshView();
            return true;
        }

        internal class SelectionGroup
        {
            public global::Timeline.Interpolable Interpolable;
            public float First;
            public float Last;
            public int Count;
        }

        /// <summary>
        /// Selected keyframes grouped per interpolable, with the span each group covers. This is
        /// how a burst is captured: select the keyframes that make up one shake and the window is
        /// read straight off them, instead of being typed in.
        /// </summary>
        public static List<SelectionGroup> GetSelectedGroups()
        {
            var groups = new List<SelectionGroup>();
            if (!Installed) return groups;

            foreach (var kv in global::Timeline.Timeline.GetSelectedKeyframes())
            {
                var parent = kv.Value?.parent;
                if (parent == null) continue;

                var group = groups.FirstOrDefault(g => g.Interpolable == parent);
                if (group == null)
                {
                    group = new SelectionGroup
                    {
                        Interpolable = parent,
                        First = kv.Key,
                        Last = kv.Key,
                    };
                    groups.Add(group);
                }

                if (kv.Key < group.First) group.First = kv.Key;
                if (kv.Key > group.Last) group.Last = kv.Key;
                group.Count++;
            }
            return groups;
        }

        public static global::Timeline.Interpolable FindByKey(int key)
        {
            if (!Installed) return null;
            foreach (var i in global::Timeline.Timeline.GetAllInterpolables(false))
                if (i != null && i.GetHashCode() == key) return i;
            return null;
        }

        /// <summary>
        /// Repeats a hand-authored group of keyframes at every contact.
        ///
        /// The window is anchored to whichever contact sits closest to its start, so the template
        /// keeps its own phase relative to the hit — a shake authored slightly before the apex
        /// stays slightly before every apex.
        /// </summary>
        /// <param name="clearOutside">
        /// Remove keyframes outside the window before stamping. Without it, regenerating stacks a
        /// second set of copies on top of the first.
        /// </param>
        public static int StampBurst(
            global::Timeline.Interpolable interpolable, float windowStart, float windowEnd,
            IList<float> contactTimes, bool clearOutside, out int overlaps, out string error)
        {
            overlaps = 0;
            error = null;
            if (interpolable?.keyframes == null) { error = "interpolable is gone"; return 0; }
            if (contactTimes == null || contactTimes.Count == 0) { error = "no contacts"; return 0; }

            const float eps = 0.0001f;

            // Snapshot first: the dictionary is written to below, and the template must not grow to
            // include the copies being made from it.
            var template = interpolable.keyframes
                .Where(kv => kv.Key >= windowStart - eps && kv.Key <= windowEnd + eps)
                .Select(kv => new KeyValuePair<float, global::Timeline.Keyframe>(kv.Key, kv.Value))
                .ToList();

            if (template.Count == 0)
            {
                error = $"no keyframes between {windowStart:0.###}s and {windowEnd:0.###}s";
                return 0;
            }

            float anchor = contactTimes.OrderBy(t => Mathf.Abs(t - windowStart)).First();

            if (clearOutside)
            {
                var stale = interpolable.keyframes.Keys
                    .Where(k => k < windowStart - eps || k > windowEnd + eps)
                    .ToList();
                foreach (var k in stale) interpolable.keyframes.Remove(k);
            }

            float length = windowEnd - windowStart;
            int written = 0;

            var sorted = contactTimes.OrderBy(t => t).ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                float contact = sorted[i];
                if (Mathf.Abs(contact - anchor) < eps) continue;   // the template already sits here

                // A burst longer than the interval will overwrite its own predecessor's tail. Worth
                // reporting rather than silently producing a mangled result.
                if (i > 0 && contact - sorted[i - 1] < length - eps) overlaps++;

                float delta = contact - anchor;
                foreach (var kv in template)
                {
                    float time = kv.Key + delta;
                    if (time < 0f) continue;
                    // Timeline's own copy constructor, so curve and parent are carried over the way
                    // a hand-duplicated keyframe would be.
                    interpolable.keyframes[time] = new global::Timeline.Keyframe(kv.Value);
                    written++;
                }
            }

            JigglePlugin.Log.LogInfo(
                $"Burst '{interpolable.name}': template of {template.Count} keyframe(s) over " +
                $"{length:0.###}s anchored at {anchor:0.###}s -> {written} copies, " +
                $"{interpolable.keyframes.Count} keyframes total.");
            return written;
        }

        /// <summary>Redraws Timeline's interpolable and keyframe views after writing.</summary>
        public static void RefreshView()
        {
            var instance = Instance();
            if (instance == null) return;
            UpdateViewMethod?.Invoke(instance, null);
            global::Timeline.Timeline.RefreshInterpolablesList();
        }

        /// <summary>
        /// Finds a registered model by its id, scanning every bucket rather than assuming what the
        /// dictionary is keyed on. Guessing the key is how this silently found nothing before.
        /// </summary>
        private static global::Timeline.InterpolableModel FindModel(string owner, string id)
        {
            var instance = Instance();
            if (instance == null || ModelsField == null) return null;
            if (!(ModelsField.GetValue(instance) is IDictionary dict)) return null;

            global::Timeline.InterpolableModel fallback = null;

            foreach (DictionaryEntry entry in dict)
            {
                if (!(entry.Value is IEnumerable models)) continue;
                foreach (var m in models)
                {
                    if (!(m is global::Timeline.InterpolableModel model)) continue;
                    if (id != null && model.id != id) continue;
                    if (model.owner == owner) return model;
                    fallback = fallback ?? model;      // right id, unexpected owner - still usable
                }
            }
            return fallback;
        }

        /// <summary>Every registered model, for diagnosing a lookup that comes back empty.</summary>
        public static List<string> ListModels()
        {
            var names = new List<string>();
            var instance = Instance();
            if (instance == null || ModelsField == null) return names;
            if (!(ModelsField.GetValue(instance) is IDictionary dict)) return names;

            foreach (DictionaryEntry entry in dict)
            {
                if (!(entry.Value is IEnumerable models)) continue;
                foreach (var m in models)
                    if (m is global::Timeline.InterpolableModel model)
                        names.Add($"{entry.Key}:{model.owner}/{model.id}");
            }
            return names;
        }

        /// <summary>
        /// Writes the trigger keyframes for one item.
        ///
        /// Each contact needs an off-then-on pair: the sound fires on the transition into enabled,
        /// so leaving it enabled would play once and stay silent for every later hit. The 'off' is
        /// placed a short moment before, close enough not to swallow the previous sound.
        /// </summary>
        public static int WriteTriggers(
            global::Timeline.Interpolable interpolable, IList<float> times, float gap,
            bool clearFirst, float cutoff)
        {
            if (interpolable?.keyframes == null) return 0;
            if (clearFirst) interpolable.keyframes.Clear();

            int before = interpolable.keyframes.Count;
            int written = 0;
            foreach (float t in times)
            {
                if (t < 0f) continue;
                float offAt = Mathf.Max(0f, t - gap);

                Set(interpolable, offAt, false);
                Set(interpolable, t, true);

                // Cutoff silences the item a fixed time after firing, for sounds whose tail runs
                // longer than the rhythm allows.
                if (cutoff > 0f) Set(interpolable, t + cutoff, false);
                written++;
            }

            JigglePlugin.Log.LogInfo(
                $"'{(string.IsNullOrEmpty(interpolable.alias) ? interpolable.name : interpolable.alias)}': " +
                $"{before} keyframes -> {interpolable.keyframes.Count} ({written} triggers).");
            return written;
        }

        /// <summary>
        /// Pregnancy+ bulge driven by the same motion: largest at contact, smallest at the
        /// furthest-out point before it.
        /// </summary>
        public static int WriteBulge(
            Studio.ObjectCtrlInfo oci, string owner, string id,
            IList<float> contactTimes, IList<float> outTimes,
            float minValue, float maxValue, bool clearFirst, out string error)
        {
            error = null;
            var interpolable = GetOrCreate(oci, owner, id, out error);
            if (interpolable == null) return 0;

            // An interpolable Timeline is not applying is indistinguishable from one with no
            // effect, and a freshly added one is not guaranteed to arrive enabled.
            interpolable.enabled = true;

            // The keyframe value has to be the type the plugin's own delegate expects. Reading the
            // live value is the only reliable way to learn it - a float written into an int-valued
            // interpolable is cast-thrown deep inside Timeline every frame, which looks exactly
            // like "keyframes are there but nothing happens".
            object live = null;
            try { live = interpolable.GetValue(); }
            catch (System.Exception e) { JigglePlugin.Log.LogWarning("Bulge: GetValue failed: " + e.Message); }

            System.Type valueType = live?.GetType() ?? typeof(float);
            if (valueType != typeof(float) && !typeof(System.IConvertible).IsAssignableFrom(valueType))
            {
                error = $"'{owner}/{interpolable.id}' holds {valueType.Name}, which is not a number";
                JigglePlugin.Log.LogWarning("Bulge: " + error);
                return 0;
            }

            JigglePlugin.Log.LogInfo(
                $"Bulge target: owner '{interpolable.owner}', id '{interpolable.id}', " +
                $"name '{interpolable.name}', value type {valueType.Name}, current {live}.");

            if (clearFirst) interpolable.keyframes.Clear();

            object min = Coerce(minValue, valueType);
            object max = Coerce(maxValue, valueType);

            int written = 0;
            for (int i = 0; i < contactTimes.Count; i++)
            {
                if (i < outTimes.Count && outTimes[i] >= 0f)
                    SetRaw(interpolable, outTimes[i], min);
                if (contactTimes[i] >= 0f)
                {
                    SetRaw(interpolable, contactTimes[i], max);
                    written++;
                }
            }

            JigglePlugin.Log.LogInfo(
                $"Bulge: wrote {interpolable.keyframes.Count} keyframes ({written} peaks) " +
                $"between {min} and {max}.");
            return written;
        }

        private static object Coerce(float value, System.Type type)
        {
            if (type == typeof(float)) return value;
            try { return System.Convert.ChangeType(value, type, CultureInfo.InvariantCulture); }
            catch { return value; }
        }

        /// <summary>Writes one keyframe, replacing any already at that time.</summary>
        public static void SetValue(global::Timeline.Interpolable interpolable, float time,
                                    Vector3 value)
            => SetRaw(interpolable, time, value);

        /// <summary>Writes one keyframe of whatever type the interpolable already holds.</summary>
        public static void SetRaw(global::Timeline.Interpolable interpolable, float time, object value)
        {
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            interpolable.keyframes[time] = new global::Timeline.Keyframe(value, interpolable, curve);
        }

        /// <summary>Registered models, for letting the user pick one rather than guessing its id.</summary>
        public static List<global::Timeline.InterpolableModel> ListModelObjects()
        {
            var found = new List<global::Timeline.InterpolableModel>();
            var instance = Instance();
            if (instance == null || ModelsField == null) return found;
            if (!(ModelsField.GetValue(instance) is IDictionary dict)) return found;

            foreach (DictionaryEntry entry in dict)
            {
                if (!(entry.Value is IEnumerable models)) continue;
                foreach (var m in models)
                    if (m is global::Timeline.InterpolableModel model)
                        found.Add(model);
            }
            return found;
        }

        private static void Set(global::Timeline.Interpolable interpolable, float time, bool value)
        {
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            var frame = new global::Timeline.Keyframe(value, interpolable, curve);
            interpolable.keyframes[time] = frame;
        }
    }
}
