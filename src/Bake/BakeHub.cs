// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace BakeShared
{
    /// <summary>
    /// What Jiggle and Squish have to agree on when both sit on one body: which bones are baked, and which
    /// parts each of them moves.
    ///
    /// Kept in AppDomain slots made of plain .NET and Unity types, so each plugin carries its own copy of this
    /// file and still sees the other's data, and each works alone when the other is not installed.
    /// </summary>
    internal static class BakeHub
    {
        private const string BakedSlot = "hidrone.BakedBones.1";
        private const string PartsSlot = "hidrone.BakeParts.1";
        private const string BusySlot = "hidrone.BakeBusy.1";

        /// <summary>
        /// Baked bones, with the KKPE edit the bone had before its bake ("" for none).
        ///
        /// Both plugins stand aside for exactly these. "Every bone KKPE holds" would be the wrong rule: a breast
        /// resized by hand in KKPE, or a bone a scene's creator keyed, still wants its live motion on top.
        /// </summary>
        private static Dictionary<Transform, string> Baked
            => Slot(BakedSlot, () => new Dictionary<Transform, string>());

        private static Dictionary<string, Func<ChaControl, Transform[]>> Parts
            => Slot(PartsSlot, () => new Dictionary<string, Func<ChaControl, Transform[]>>());

        /// <summary>Timeline row -> its keys, and whether it was on, before a bake (see BodyBake).</summary>
        internal static Dictionary<object, object> Stash
            => Slot("hidrone.BakeStash.1", () => new Dictionary<object, object>());

        private static T Slot<T>(string name, Func<T> make) where T : class
        {
            if (AppDomain.CurrentDomain.GetData(name) is T have) return have;
            var made = make();
            AppDomain.CurrentDomain.SetData(name, made);
            return made;
        }

        /// <summary>One bake at a time, whichever plugin started it.</summary>
        public static bool Busy
        {
            get => AppDomain.CurrentDomain.GetData(BusySlot) is bool b && b;
            set => AppDomain.CurrentDomain.SetData(BusySlot, value);
        }

        /// <summary>Tells the other plugin which bones this one moves on a character right now.</summary>
        public static void Register(string plugin, Func<ChaControl, Transform[]> partsOn) => Parts[plugin] = partsOn;

        public static Transform[] PartsOf(string plugin, ChaControl character)
            => character != null && Parts.TryGetValue(plugin, out var f) ? f(character) ?? new Transform[0] : new Transform[0];

        public static int BakedCount => Baked.Count;
        public static bool IsBaked(Transform bone) => bone != null && Baked.ContainsKey(bone);
        public static string EditBefore(Transform bone) => bone != null && Baked.TryGetValue(bone, out var e) ? e : "";
        public static void Mark(Transform bone, string editBefore) { if (bone != null) Baked[bone] = editBefore ?? ""; }
        public static void Unmark(Transform bone) { if (bone != null) Baked.Remove(bone); }

        public static List<Transform> BakedOn(ChaControl character)
        {
            foreach (var gone in Baked.Keys.Where(b => b == null).ToList()) Baked.Remove(gone);
            return character == null
                ? new List<Transform>()
                : Baked.Keys.Where(b => b.IsChildOf(character.transform)).ToList();
        }

        /// <summary>
        /// Bones with KKPE keys in a scene from before bakes were remembered: an old bake, or keys somebody made
        /// by hand. Nothing in the file tells the two apart, so the window asks.
        /// </summary>
        public static List<Transform> Undecided(Studio.ObjectCtrlInfo oci, IEnumerable<Transform> bones)
        {
            if (oci == null || !TimelineRows.Installed || !KkpeBridge.Installed) return new List<Transform>();
            var rows = TimelineRows.BoneRows(oci);
            return bones.Where(b => b != null && !IsBaked(b) && rows.TryGetValue(b, out var r) && r.Values.Any(x => x.keyframes.Count > 0)).ToList();
        }

        /// <summary>
        /// Across a character change in Studio: the new body has new bones, and KKPE plays the bake on them if it
        /// can. Those it holds are baked bones again; for the rest the bake is gone and the live motion returns.
        /// </summary>
        public static System.Collections.IEnumerator Carry(Studio.OCIChar oci)
        {
            var had = BakedOn(oci.charInfo).ToDictionary(b => b.name, EditBefore);
            if (had.Count == 0) yield break;
            for (int i = 0; i < 5; i++) yield return null;
            if (oci.charInfo == null) yield break;
            var bones = BonesOf(oci.charInfo);
            foreach (var kv in had)
                if (bones.TryGetValue(kv.Key, out var bone))
                {
                    if (KkpeBridge.Holds(oci, bone)) Mark(bone, kv.Value); else Unmark(bone);
                }
        }

        // --- with the scene: "<studio key>\t<bone>\t<edit>" a line ---

        public const string DataKey = "baked", UndecidedKey = "bakedUndecided";

        public static string SaveUndecided(List<ChaControl> characters)
        {
            var studio = Singleton<Studio.Studio>.Instance;
            return string.Join(",", studio.dicObjectCtrl
                .Where(kv => kv.Value is Studio.OCIChar c && characters.Contains(c.charInfo))
                .Select(kv => kv.Key.ToString(CultureInfo.InvariantCulture)).ToArray());
        }

        /// <summary>Whether this character came from a scene that can't say if its KKPE keys are a bake.</summary>
        public static bool IsLegacy(Dictionary<string, object> data, int key)
            => !data.ContainsKey(DataKey) ||
               data.TryGetValue(UndecidedKey, out var u) && ((u as string) ?? "").Split(',').Contains(key.ToString(CultureInfo.InvariantCulture));

        public static void LoadFrom(Dictionary<string, object> data, bool fresh, Func<int, Studio.ObjectCtrlInfo> loaded)
        {
            // Rows of the scene before are gone, and so is what they held before a bake. (Both plugins come
            // through here; neither has baked anything in the new scene yet.)
            if (fresh) Stash.Clear();
            if (data != null && data.TryGetValue(DataKey, out var text)) Load(text as string, loaded);
        }

        public static string Save()
        {
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio?.dicObjectCtrl == null) return "";
            var lines = new List<string>();
            foreach (var kv in studio.dicObjectCtrl)
                if (kv.Value is Studio.OCIChar cha)
                    foreach (var bone in BakedOn(cha.charInfo))
                        lines.Add(kv.Key.ToString(CultureInfo.InvariantCulture) + "\t" + bone.name + "\t" + EditBefore(bone));
            return string.Join("\n", lines.ToArray());
        }

        public static int Load(string text, Func<int, Studio.ObjectCtrlInfo> loaded)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int n = 0;
            var bones = new Dictionary<ChaControl, Dictionary<string, Transform>>();
            foreach (var line in text.Split('\n'))
            {
                var f = line.Split('\t');
                if (f.Length < 2 || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int key)) continue;
                var cha = (loaded(key) as Studio.OCIChar)?.charInfo;
                if (cha == null) continue;
                if (!bones.TryGetValue(cha, out var map)) bones[cha] = map = BonesOf(cha);
                if (!map.TryGetValue(f[1], out var bone)) continue;
                Mark(bone, f.Length > 2 ? f[2] : "");
                n++;
            }
            return n;
        }

        public static Dictionary<string, Transform> BonesOf(ChaControl character)
        {
            var map = new Dictionary<string, Transform>();
            if (character == null) return map;
            foreach (var t in character.GetComponentsInChildren<Transform>(true))
                if (!map.ContainsKey(t.name)) map[t.name] = t;
            return map;
        }
    }
}
