// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ExtensibleSaveFormat;
using KKAPI.Studio.SaveLoad;
using Studio;
using BakeShared;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// Saves which characters have weight, and how much, with the scene.
    ///
    /// Characters by Studio's object key and parts by bone name, for the same reason as the other
    /// plugins here: a Unity instance id means nothing after a reload, but cf_d_bust01_L is always
    /// cf_d_bust01_L.
    /// </summary>
    internal class SquishSceneData : SceneCustomFunctionController
    {
        private const string DataKey = "rigs";

        // Control characters, which cannot occur in a bone name.
        private const char RigSep = '';
        private const char FieldSep = '';
        private const char TargetSep = '';
        private const char ValueSep = '';

        protected override void OnSceneSave()
        {
            var runner = SquishRunner.Instance;
            var studio = Singleton<Studio.Studio>.Instance;
            string baked = BakeHub.Save();
            if (runner == null || studio?.dicObjectCtrl == null || runner.Rigs.Count == 0 && baked.Length == 0)
            {
                SetExtendedData(null);
                return;
            }

            var sb = new StringBuilder();
            sb.Append(runner.Enabled ? 1 : 0);

            foreach (var rig in runner.Rigs)
            {
                int key = -1;
                foreach (var kv in studio.dicObjectCtrl)
                {
                    if ((kv.Value as OCIChar)?.charInfo != rig.Character) continue;
                    key = kv.Key;
                    break;
                }
                if (key < 0) continue;

                sb.Append(RigSep).Append(key.ToString(CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Enabled ? 1 : 0)
                  .Append(FieldSep).Append(F(rig.Amount))
                  .Append(FieldSep).Append(F(rig.GravityScale))
                  .Append(FieldSep).Append(F(rig.Motion))
                  .Append(FieldSep).Append(F(rig.MaxSag))
                  .Append(FieldSep).Append(F(rig.Bounce))
                  .Append(FieldSep).Append(F(rig.Trail))
                  .Append(FieldSep).Append(F(rig.Delay))
                  .Append(FieldSep).Append(F(rig.FrequencyScale))
                  .Append(FieldSep).Append(F(rig.DampingScale));

                foreach (var t in rig.Targets)
                {
                    if (t.Bone == null) continue;
                    sb.Append(TargetSep).Append(t.Bone.name).Append(ValueSep)
                      .Append(t.Enabled ? 1 : 0).Append(ValueSep)
                      .Append(F(t.Weight)).Append(ValueSep)
                      .Append(F(t.Spread)).Append(ValueSep)
                      .Append(F(t.Frequency)).Append(ValueSep)
                      .Append(F(t.Damping)).Append(ValueSep)
                      .Append(F(t.Sensitivity)).Append(ValueSep)
                      .Append(F(t.Lean));
                }
            }

            var data = new PluginData();
            data.data[DataKey] = sb.ToString();
            data.data[BakeHub.DataKey] = baked;
            data.data[BakeHub.UndecidedKey] = BakeHub.SaveUndecided(runner.Rigs.FindAll(r => r.Undecided.Count > 0).ConvertAll(r => r.Character));
            SetExtendedData(data);
        }

        protected override void OnSceneLoad(
            SceneOperationKind operation,
            KKAPI.Utilities.ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
        {
            var runner = SquishRunner.Instance;
            if (runner == null) return;

            if (operation == SceneOperationKind.Clear) { runner.RemoveAll(); runner.Enabled = true; return; }
            if (operation == SceneOperationKind.Load) { runner.RemoveAll(); runner.Enabled = true; }

            var data = GetExtendedData();
            BakeHub.LoadFrom(data?.data, operation == SceneOperationKind.Load, key => loadedItems.TryGetValue(key, out var item) ? item : null);
            if (data == null || !data.data.TryGetValue(DataKey, out var raw) || !(raw is string text))
                return;
            if (string.IsNullOrEmpty(text)) return;

            var blocks = text.Split(RigSep);
            if (blocks[0] == "0") runner.Enabled = false;

            int restored = 0;
            for (int b = 1; b < blocks.Length; b++)
            {
                var parts = blocks[b].Split(TargetSep);
                var head = parts[0].Split(FieldSep);
                if (!int.TryParse(head[0], NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int key)) continue;
                if (!loadedItems.TryGetValue(key, out var oci)) continue;

                var character = (oci as OCIChar)?.charInfo;
                if (character == null) continue;

                var rig = runner.Add(character);
                if (rig == null) continue;
                restored++;
                rig.Legacy = BakeHub.IsLegacy(data.data, key);

                if (head.Length >= 6)
                {
                    rig.Enabled = head[1] != "0";
                    rig.Amount = P(head[2], rig.Amount);
                    rig.GravityScale = P(head[3], rig.GravityScale);
                    rig.Motion = P(head[4], rig.Motion);
                    rig.MaxSag = P(head[5], rig.MaxSag);
                }
                if (head.Length >= 7) rig.Bounce = P(head[6], rig.Bounce);
                if (head.Length >= 8) rig.Trail = P(head[7], rig.Trail);
                if (head.Length >= 9) rig.Delay = P(head[8], rig.Delay);
                if (head.Length >= 11)
                {
                    rig.FrequencyScale = P(head[9], rig.FrequencyScale);
                    rig.DampingScale = P(head[10], rig.DampingScale);
                }

                // Which parts this scene actually knew about. The saver writes EVERY target
                // regardless of whether it is on, so a bone name missing from here means exactly
                // one thing: it did not exist in the table when this scene was saved.
                var seen = new HashSet<string>();

                for (int i = 1; i < parts.Length; i++)
                {
                    var v = parts[i].Split(ValueSep);
                    if (v.Length < 5) continue;
                    seen.Add(v[0]);

                    foreach (var t in rig.Targets)
                    {
                        if (t.Bone == null || t.Bone.name != v[0]) continue;
                        t.Enabled = v[1] != "0";
                        t.Weight = P(v[2], t.Weight);
                        t.Spread = P(v[3], t.Spread);

                        // Six values only. A scene saved before the spring holds a settle time in
                        // slot four, and reading that as a frequency would give every part a
                        // third of a hertz - so an old scene keeps the table's defaults instead.
                        if (v.Length >= 6)
                        {
                            t.Frequency = P(v[4], t.Frequency);
                            t.Damping = P(v[5], t.Damping);
                        }
                        if (v.Length >= 7) t.Sensitivity = P(v[6], t.Sensitivity);
                        if (v.Length >= 8) t.Lean = P(v[7], t.Lean);
                        break;
                    }
                }

                // Anything the scene never mentioned is switched OFF, whatever the table says.
                //
                // This is the rule the jiggle plugin learned the expensive way, in the shape that
                // needs no version number. A scene was authored, watched and approved under the
                // parts that existed then; letting a later table quietly add a sagging head, neck
                // and shoulders to it re-tunes finished work, and the person who opens it has no
                // reason to connect what they are seeing to a plugin update.
                //
                // Because it keys off what the file contains rather than off a format version, it
                // also keeps working the next time this table grows, with nothing to remember.
                foreach (var t in rig.Targets)
                    if (t.Bone != null && !seen.Contains(t.Bone.name))
                        t.Enabled = false;
            }

            SquishPlugin.Log.LogInfo("Restored squish for " + restored + " character(s).");
        }

        private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static float P(string s, float fallback)
            => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
                ? v : fallback;
    }
}
