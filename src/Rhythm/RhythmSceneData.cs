// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ExtensibleSaveFormat;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using Studio;
using UnityEngine;

namespace Rhythm
{
    /// <summary>Saves the pairs, their sections and what was in Timeline before, so keys can be changed or taken out later.</summary>
    internal class RhythmSceneData : SceneCustomFunctionController
    {
        private const string Key = "pairs";

        private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static float P(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;

        private static string Text(Vector3[] list)
        {
            var sb = new StringBuilder();
            foreach (var v in list) sb.Append(sb.Length > 0 ? "," : "").Append(F(v.x)).Append(',').Append(F(v.y)).Append(',').Append(F(v.z));
            return sb.ToString();
        }

        private static void Read(string text, Vector3[] into)
        {
            var p = text.Split(',');
            for (int i = 0; i < into.Length && i * 3 + 2 < p.Length; i++) into[i] = new Vector3(P(p[i * 3]), P(p[i * 3 + 1]), P(p[i * 3 + 2]));
        }

        protected override void OnSceneSave()
        {
            var runner = RhythmRunner.Instance;
            if (runner == null || runner.Pairs.Count == 0) { SetExtendedData(null); return; }
            var sb = new StringBuilder();
            foreach (var p in runner.Pairs)
            {
                sb.Append("pair ").Append(KeyOf(p.Who[0])).Append(' ').Append(KeyOf(p.Who[1])).Append('\n');
                foreach (var s in p.Sections)
                {
                    sb.Append("section ").Append(F(s.Start)).Append(' ').Append(RhythmPresets.Text(s)).Append('\n');
                    for (int w = 0; w < 2; w++) sb.Append("rest ").Append(w).Append(' ').Append(Text(s.Rest[w])).Append('\n').Append("axes ").Append(w).Append(' ').Append(Text(s.Axes[w])).Append('\n');
                }
                if (p.Keys == null) continue;
                sb.Append("keys ").Append(p.Keys.Print).Append('\n');
                foreach (var r in p.Keys.Ranges) sb.Append("range ").Append(F(r.x)).Append(' ').Append(F(r.y)).Append('\n');
                foreach (var kv in p.Keys.Before) sb.Append("was ").Append(kv.Key).Append(' ').Append(kv.Value.Existed ? 1 : 0).Append(' ').Append(kv.Value.Keys).Append('\n');
            }
            var data = new PluginData { version = 1 };
            data.data[Key] = sb.ToString();
            SetExtendedData(data);
        }

        protected override void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> loaded)
        {
            var runner = RhythmRunner.Instance;
            if (runner == null) return;
            // An import adds to the scene, so what is there stays.
            if (operation != SceneOperationKind.Import) runner.RemoveAll();
            if (operation == SceneOperationKind.Clear) return;
            var data = GetExtendedData();
            if (data == null || !data.data.TryGetValue(Key, out var raw) || !(raw is string text)) return;

            Pair pair = null;
            Section section = null;
            foreach (var line in text.Split('\n'))
            {
                var p = line.Split(new[] { ' ' }, 2);
                if (p.Length < 2) continue;
                var q = p[1].Split(new[] { ' ' }, 2);
                switch (p[0])
                {
                    case "pair":
                        pair = null;
                        section = null;
                        if (q.Length < 2 || !Find(loaded, q[0], out var a) || !Find(loaded, q[1], out var b)) break;
                        pair = new Pair();
                        pair.Who[0] = a; pair.Who[1] = b;
                        runner.Pairs.Add(pair);
                        break;
                    case "section":
                        if (pair == null || q.Length < 2) break;
                        section = new Section { Start = P(q[0]) };
                        RhythmPresets.Apply(q[1], section, false);
                        pair.Sections.Add(section);
                        break;
                    case "rest": if (section != null && q.Length > 1) Read(q[1], section.Rest[q[0] == "1" ? 1 : 0]); break;
                    case "axes": if (section != null && q.Length > 1) Read(q[1], section.Axes[q[0] == "1" ? 1 : 0]); break;
                    case "keys": if (pair != null && int.TryParse(p[1], out int print)) pair.Keys = new Written { Print = print }; break;
                    case "range": if (pair?.Keys != null && q.Length > 1) pair.Keys.Ranges.Add(new Vector2(P(q[0]), P(q[1]))); break;
                    case "was":
                        if (pair?.Keys == null || q.Length < 2 || !int.TryParse(q[0], out int at)) break;
                        pair.Keys.Before[at] = new Written.Was { Existed = q[1].StartsWith("1"), Keys = q[1].Length > 2 ? q[1].Substring(2) : "" };
                        break;
                }
            }
            runner.Pairs.RemoveAll(x => x.Sections.Count == 0);
        }

        private static bool Find(ReadOnlyDictionary<int, ObjectCtrlInfo> loaded, string key, out OCIChar oci)
        {
            oci = int.TryParse(key, out int k) && loaded.TryGetValue(k, out var item) ? item as OCIChar : null;
            return oci != null;
        }

        private static int KeyOf(ObjectCtrlInfo oci)
        {
            foreach (var kv in Singleton<Studio.Studio>.Instance.dicObjectCtrl) if (kv.Value == oci) return kv.Key;
            return -1;
        }
    }
}
