// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Globalization;
using System.Text;
using ExtensibleSaveFormat;
using KKAPI.Studio.SaveLoad;
using Studio;
using BakeShared;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// Saves which characters jiggle, and how, with the scene.
    ///
    /// Characters are stored by Studio's own object key and bones by name: between them those
    /// survive a reload, where a Unity instance id would not. Bone names are stable in a way the
    /// objects driving them are not - a scene renames and re-rigs its constraint spheres freely,
    /// but cf_s_waist02 is always cf_s_waist02.
    /// </summary>
    internal class JiggleSceneData : SceneCustomFunctionController
    {
        private const string DataKey = "rigs";

        /// <summary>Beside the first key rather than in it: a scene without this one was made with the older drives.</summary>
        private const string HitsKey = "hits";

        // Control characters, which cannot occur in a bone name.
        private const char RigSep = '';
        private const char FieldSep = '';
        private const char TargetSep = '';
        private const char ValueSep = '';

        protected override void OnSceneSave()
        {
            var runner = JiggleRunner.Instance;
            var studio = Singleton<Studio.Studio>.Instance;
            string baked = BakeHub.Save();
            if (runner == null || studio?.dicObjectCtrl == null || runner.Rigs.Count == 0 && baked.Length == 0)
            {
                SetExtendedData(null);
                return;
            }

            var sb = new StringBuilder();
            var hits = new StringBuilder();
            sb.Append(runner.Enabled ? 1 : 0).Append(FieldSep)
              .Append(runner.MasterScale.ToString("R", CultureInfo.InvariantCulture));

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

                // "\\u0001key", a line per setting, a line per source: read by LoadHits.
                hits.Append('\u0001').Append(key.ToString(CultureInfo.InvariantCulture)).Append('\n');
                foreach (var kv in JigglePresets.Capture(rig)) hits.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
                hits.Append("on=").Append(rig.Enabled ? 1 : 0).Append('\n');
                if (rig.Slaps.InBake != null) hits.Append("slapBake=").Append(rig.Slaps.InBake).Append('\n');
                hits.Append("amount=").Append(rig.Scale.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                foreach (var source in rig.Sources) hits.Append("source=").Append(source.Save().Replace("\n", " ")).Append('\n');

                // The drive setup travels with the rig: a reference curve and an impact keyframe
                // belong to this scene's animation and mean nothing outside it.
                sb.Append(RigSep).Append(key.ToString(CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append((int)rig.Drive.DriveMode)
                  .Append(FieldSep).Append(rig.Drive.ReferenceObjectKey.ToString(CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Drive.ReferenceLabel ?? "")
                  .Append(FieldSep).Append(rig.Drive.ApexTime.ToString("R", CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Drive.MinPushIn.ToString("R", CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Drive.MinPullOut.ToString("R", CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Drive.Offset.ToString("R", CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Drive.ImpulseStrength.ToString("R", CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Smoothing.ToString("R", CultureInfo.InvariantCulture))
                  .Append(FieldSep).Append(rig.Drive.ReferenceOwner ?? "")
                  .Append(FieldSep).Append(rig.Drive.ReferenceId ?? "")
                  .Append(FieldSep).Append(rig.FollowMotion.ToString("R", CultureInfo.InvariantCulture));

                foreach (var t in rig.Targets)
                {
                    if (t.Bone == null) continue;
                    sb.Append(TargetSep).Append(t.Bone.name).Append(ValueSep)
                      .Append(t.Enabled ? 1 : 0).Append(ValueSep)
                      .Append(t.Gain.ToString("R", CultureInfo.InvariantCulture)).Append(ValueSep)
                      .Append(t.Frequency.ToString("R", CultureInfo.InvariantCulture)).Append(ValueSep)
                      .Append(t.Damping.ToString("R", CultureInfo.InvariantCulture)).Append(ValueSep)
                      .Append(t.Squash.ToString("R", CultureInfo.InvariantCulture)).Append(ValueSep)
                      .Append(t.Twist.ToString("R", CultureInfo.InvariantCulture));
                }
            }

            var data = new PluginData();
            data.data[DataKey] = sb.ToString();
            data.data[HitsKey] = hits.ToString();
            data.data[BakeHub.DataKey] = baked;
            data.data[BakeHub.UndecidedKey] = BakeHub.SaveUndecided(runner.Rigs.FindAll(r => r.Undecided.Count > 0).ConvertAll(r => r.Character));
            SetExtendedData(data);

            foreach (var rig in runner.Rigs)
            {
                if (rig.Drive.DriveMode == JiggleDrive.Mode.Motion || rig.Hitting) continue;
                JigglePlugin.Log.LogInfo(
                    $"Saved jiggle drive for '{rig.Name}': apex {rig.Drive.ApexTime:0.####}s on " +
                    $"'{rig.Drive.ReferenceLabel}' ({rig.Drive.ReferenceOwner}/{rig.Drive.ReferenceId}).");
            }
        }

        protected override void OnSceneLoad(
            SceneOperationKind operation,
            KKAPI.Utilities.ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
        {
            var runner = JiggleRunner.Instance;
            if (runner == null) return;

            if (operation == SceneOperationKind.Clear)
            {
                runner.RemoveAll();
                runner.Enabled = true;
                runner.MasterScale = 1f;
                return;
            }

            // Cleared before the data is read, so loading a scene with no jiggle in it still drops
            // the previous scene's rigs rather than leaving them attached to nothing.
            if (operation == SceneOperationKind.Load) { runner.RemoveAll(); runner.Enabled = true; runner.MasterScale = 1f; }

            var data = GetExtendedData();
            BakeHub.LoadFrom(data?.data, operation == SceneOperationKind.Load, key => loadedItems.TryGetValue(key, out var item) ? item : null);
            if (data == null || !data.data.TryGetValue(DataKey, out var raw) || !(raw is string text))
                return;
            if (string.IsNullOrEmpty(text)) return;

            var blocks = text.Split(RigSep);

            var head = blocks[0].Split(FieldSep);
            if (head.Length >= 2)
            {
                runner.Enabled = head[0] != "0";
                if (float.TryParse(head[1], NumberStyles.Float, CultureInfo.InvariantCulture,
                        out float scale)) runner.MasterScale = scale;
            }

            int restored = 0;
            for (int b = 1; b < blocks.Length; b++)
            {
                var parts = blocks[b].Split(TargetSep);
                var head2 = parts[0].Split(FieldSep);
                if (!int.TryParse(head2[0], NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int key)) continue;
                if (!loadedItems.TryGetValue(key, out var oci)) continue;

                var character = (oci as OCIChar)?.charInfo;
                if (character == null) continue;

                var rig = runner.Add(character);
                if (rig == null) continue;
                restored++;
                rig.Legacy = BakeHub.IsLegacy(data.data, key);
                // A scene from before hits existed keeps the drive it was made with, and follows nobody.
                rig.Sources.Clear();
                if (!data.data.ContainsKey(HitsKey)) rig.Drive.DriveMode = JiggleDrive.Mode.Motion;
                rig.Old = !data.data.ContainsKey(HitsKey);

                if (head2.Length >= 9)
                {
                    if (int.TryParse(head2[1], out int mode))
                        rig.Drive.DriveMode = (JiggleDrive.Mode)Mathf.Clamp(mode, 0, 3);
                    rig.Old |= !rig.Hitting;
                    if (int.TryParse(head2[2], NumberStyles.Integer, CultureInfo.InvariantCulture,
                            out int refObject))
                    {
                        // Translated through the scene's own load table: Import renumbers every
                        // object, so the key written at save time names something else afterwards.
                        rig.Drive.ReferenceObjectKey =
                            loadedItems.TryGetValue(refObject, out var refOci)
                                ? CurrentKeyOf(refOci)
                                : refObject;
                    }
                    rig.Drive.ReferenceLabel = head2[3];
                    rig.Drive.ApexTime = Parse(head2[4], rig.Drive.ApexTime);
                    rig.Drive.MinPushIn = Parse(head2[5], rig.Drive.MinPushIn);
                    rig.Drive.MinPullOut = Parse(head2[6], rig.Drive.MinPullOut);
                    rig.Drive.Offset = Parse(head2[7], rig.Drive.Offset);
                    rig.Drive.ImpulseStrength = Parse(head2[8], rig.Drive.ImpulseStrength);

                    // Contacts are derived, so they are recomputed rather than stored - the curve
                    // may well have been edited since the save.
                    if (head2.Length > 9) rig.Smoothing = Parse(head2[9], rig.Smoothing);
                    if (head2.Length > 11)
                    {
                        rig.Drive.ReferenceOwner = head2[10];
                        rig.Drive.ReferenceId = head2[11];
                    }

                    // Added after the first release, so older scenes still load - and, crucially,
                    // load with it OFF rather than with today's default.
                    //
                    // A scene saved before this field existed was authored, watched and approved
                    // under the old behaviour. Letting it inherit the current default silently
                    // re-tunes finished work: at FollowMotion 1 a slow scene has its smoothing
                    // stretched about fourfold and its acceleration ceiling dropped to 3 m/s2,
                    // which is enough to flatten a gentle take to nothing. That is exactly what it
                    // did - old saves came back with the jiggle apparently gone, while every rig,
                    // bone and setting reported itself healthy, because the damping is invisible
                    // in every readout except the motion itself.
                    //
                    // A new field defaults to whatever the scene was saved with. It has no saved
                    // value here, so the honest reading is the behaviour that existed then: none.
                    rig.FollowMotion = head2.Length > 12 ? Parse(head2[12], rig.FollowMotion) : 0f;

                    JigglePlugin.Log.LogInfo(
                        $"Loaded jiggle drive for '{rig.Name}': {head2.Length} field(s), " +
                        $"apex field '{(head2.Length > 4 ? head2[4] : "-")}' -> " +
                        $"{rig.Drive.ApexTime:0.####}s.");

                    // Timeline restores its own interpolables on its own schedule, so the curve
                    // may not exist yet. Reacquiring is retried for a few seconds rather than
                    // attempted once and given up on.
                    if (rig.Drive.DriveMode != JiggleDrive.Mode.Motion && !rig.Hitting)
                        runner.StartCoroutine(ReacquireLater(rig));
                }

                for (int i = 1; i < parts.Length; i++)
                {
                    var v = parts[i].Split(ValueSep);
                    if (v.Length < 5) continue;

                    foreach (var t in rig.Targets)
                    {
                        if (t.Bone == null || t.Bone.name != v[0]) continue;
                        t.Enabled = v[1] != "0";
                        t.Gain = Parse(v[2], t.Gain);
                        t.Frequency = Parse(v[3], t.Frequency);
                        t.Damping = Parse(v[4], t.Damping);
                        // Added after the first release, so scenes saved before it still load.
                        if (v.Length > 5) t.Squash = Parse(v[5], t.Squash);
                        if (v.Length > 6) t.Twist = Parse(v[6], t.Twist);
                        break;
                    }
                }
            }

            if (data.data.TryGetValue(HitsKey, out var h)) LoadHits(h as string ?? "", loadedItems, runner);

            JigglePlugin.Log.LogInfo($"Restored jiggle for {restored} character(s).");
        }

        private static void LoadHits(string text, KKAPI.Utilities.ReadOnlyDictionary<int, ObjectCtrlInfo> loaded, JiggleRunner runner)
        {
            // Import renumbers every object, so the keys saved are looked up in the scene's own load table.
            int Now(int key) => loaded.TryGetValue(key, out var item) ? CurrentKeyOf(item) : -1;

            foreach (var block in text.Split('\u0001'))
            {
                var lines = block.Split('\n');
                if (!int.TryParse(lines[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) || !loaded.TryGetValue(key, out var oci)) continue;
                var rig = runner.Rigs.Find(r => r.Character == (oci as OCIChar)?.charInfo);
                if (rig == null) continue;

                var values = new System.Collections.Generic.Dictionary<string, string>();
                rig.Sources.Clear();
                foreach (var line in lines)
                {
                    int split = line.IndexOf('=');
                    if (split <= 0) continue;
                    if (line.StartsWith("source=")) { var s = HitSource.Load(line.Substring(7), Now); if (s != null) rig.Sources.Add(s); }
                    else values[line.Substring(0, split)] = line.Substring(split + 1);
                }
                JigglePresets.Apply(values, rig);
                if (values.TryGetValue("amount", out var a)) rig.Scale = Parse(a, rig.Scale);
                if (values.TryGetValue("on", out var on)) rig.Enabled = on != "0";
                if (values.TryGetValue("slapBake", out var bake)) rig.Slaps.InBake = bake;
            }
        }

        /// <summary>
        /// Keeps trying to find the reference curve while Timeline finishes loading.
        ///
        /// The saved object key is remapped through the scene's own load table before this runs,
        /// but the interpolables themselves appear later - so a single attempt at load time finds
        /// nothing and silently leaves the drive with no reference.
        /// </summary>
        private static System.Collections.IEnumerator ReacquireLater(JiggleRig rig)
        {
            // Waited in UNSCALED time, and that is the whole point of this comment.
            //
            // This retry used to wait with WaitForSeconds, which is scaled by Time.timeScale. A
            // Studio scene sitting paused has a timeScale of zero, so the very first wait never
            // came back: attempt one ran at load time - before Timeline had restored its own
            // interpolables, so it correctly found nothing - and then the loop stopped forever.
            // No success line, no failure line, no reference, no contacts. In impact mode the
            // impulses are the ONLY source of motion, so the whole plugin went quiet while every
            // rig, bone and setting reported itself perfectly healthy.
            //
            // A retry that is allowed to be silent is a retry that will eventually lie to you.
            string why = "not attempted";

            for (int attempt = 0; attempt < 40; attempt++)
            {
                if (rig.Drive.Reacquire(out why))
                {
                    JigglePlugin.Log.LogInfo(
                        $"Jiggle drive reacquired '{rig.Drive.ReferenceLabel}' for " +
                        $"'{rig.Name}' after {attempt + 1} attempt(s) " +
                        $"({rig.Drive.Contacts.Count} impacts).");
                    yield break;
                }
                yield return new UnityEngine.WaitForSecondsRealtime(0.25f);
            }

            JigglePlugin.Log.LogWarning(
                $"Jiggle drive for '{rig.Name}' could not find its reference curve again: {why}. " +
                $"Open the Jiggle window and press Reacquire, or pick the movement again.");
        }

        private static int CurrentKeyOf(ObjectCtrlInfo oci)
        {
            var studio = Singleton<Studio.Studio>.Instance;
            if (oci == null || studio?.dicObjectCtrl == null) return -1;
            foreach (var kv in studio.dicObjectCtrl)
                if (kv.Value == oci) return kv.Key;
            return -1;
        }

        private static float Parse(string s, float fallback)
            => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
                ? v : fallback;
    }
}
