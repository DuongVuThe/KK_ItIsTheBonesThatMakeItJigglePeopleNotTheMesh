// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// Named body setups, saved beside the plugin's config so they outlive the scene.
    ///
    /// The same plain-text shape as the goo presets: one [name] header, then key=value lines, so a
    /// preset can be hand-edited or handed to someone else. Masters get a key each; parts get one
    /// line each, keyed by bone name for the reason the scene data gives - cf_d_bust01_L is the
    /// same bone on every character, so a preset made on one body loads onto another.
    ///
    /// What is deliberately left out: Simulate and the bake settings. Those are about the take
    /// being worked on, not about how the body is built, and a preset that switched the solver off
    /// or changed the bake rate would be a surprise rather than a convenience.
    /// </summary>
    internal static class SquishPresets
    {
        public const string DefaultsName = "Defaults";
        private const string PartPrefix = "part.";

        private static string FilePath =>
            Path.Combine(BepInEx.Paths.ConfigPath, "Squish.presets.txt");

        private static List<string> _names;

        /// <summary>Saved preset names, alphabetical. Cached; the window asks every frame.</summary>
        public static List<string> Names()
        {
            if (_names == null) _names = Sorted(ReadAll().Keys);
            return _names;
        }

        /// <summary>Forgets the cached list, so a hand-edited file is picked up.</summary>
        public static void Refresh() => _names = null;

        private static List<string> Sorted(IEnumerable<string> names)
        {
            var list = new List<string>(names);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static bool Exists(string name)
        {
            name = (name ?? "").Trim();
            foreach (var n in Names())
                if (n == name) return true;
            return false;
        }

        /// <summary>Why a name cannot be used, or null when it can.</summary>
        public static string Problem(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Type a name first.";
            if (name.IndexOfAny(new[] { '[', ']', '\r', '\n' }) >= 0)
                return "A name can't contain [ ] or line breaks.";
            if (string.Equals(name, DefaultsName, StringComparison.OrdinalIgnoreCase))
                return "'" + DefaultsName + "' is built in - pick another name.";
            return null;
        }

        public static bool Save(string name, SquishRig rig)
        {
            if (rig == null || Problem(name) != null) return false;
            name = name.Trim();

            var all = ReadAll();
            all[name] = Capture(rig);
            if (!WriteAll(all)) return false;

            SquishPlugin.Log.LogInfo("Saved squish preset '" + name + "'.");
            return true;
        }

        public static bool Load(string name, SquishRig rig)
        {
            if (rig == null) return false;
            if (name == DefaultsName) { ApplyDefaults(rig); return true; }

            if (!ReadAll().TryGetValue(name, out var values)) return false;
            Apply(values, rig);
            SquishPlugin.Log.LogInfo("Loaded squish preset '" + name + "' onto " + rig.Name + ".");
            return true;
        }

        public static void Delete(string name)
        {
            var all = ReadAll();
            if (all.Remove(name)) WriteAll(all);
        }

        /// <summary>Back to what a freshly added character gets.</summary>
        public static void ApplyDefaults(SquishRig rig)
        {
            if (rig == null) return;

            // A blank rig's field initialisers ARE the defaults; reading them here rather than
            // repeating the numbers keeps one source of truth.
            var fresh = new SquishRig();
            rig.Amount = fresh.Amount;
            rig.GravityScale = fresh.GravityScale;
            rig.Motion = fresh.Motion;
            rig.MaxSag = fresh.MaxSag;
            rig.Bounce = fresh.Bounce;
            rig.Trail = fresh.Trail;
            rig.Delay = fresh.Delay;
            rig.FrequencyScale = fresh.FrequencyScale;
            rig.DampingScale = fresh.DampingScale;

            foreach (var row in SquishBones.Table)
            {
                var t = rig.TargetByBone(row.Bone);
                if (t == null) continue;
                t.Enabled = row.DefaultOn;
                t.Weight = row.Weight;
                t.Spread = row.Spread;
                t.Frequency = row.Frequency;
                t.Damping = row.Damping;
                t.Sensitivity = row.Sensitivity;
                t.Lean = row.Lean;
            }
        }

        private static Dictionary<string, string> Capture(SquishRig rig)
        {
            var v = new Dictionary<string, string>
            {
                { "amount", F(rig.Amount) },
                { "gravity", F(rig.GravityScale) },
                { "sens", F(rig.Motion) },
                { "limit", F(rig.MaxSag) },
                { "bounce", F(rig.Bounce) },
                { "trail", F(rig.Trail) },
                { "delay", F(rig.Delay) },
                { "freqScale", F(rig.FrequencyScale) },
                { "dampScale", F(rig.DampingScale) },
            };

            foreach (var t in rig.Targets)
            {
                if (t.Bone == null) continue;
                v[PartPrefix + t.Bone.name] =
                    (t.Enabled ? "1" : "0") + "," + F(t.Weight) + "," + F(t.Spread) + "," +
                    F(t.Frequency) + "," + F(t.Damping) + "," + F(t.Sensitivity) + "," +
                    F(t.Lean);
            }
            return v;
        }

        /// <summary>
        /// Writes a preset onto a rig, clamped to the window's slider ranges.
        ///
        /// Clamped because the file is meant to be hand-edited, and a typo that makes a frequency
        /// 60 rather than 6.0 should arrive as the slider's top rather than as an unstable spring.
        /// Parts the preset does not mention are left alone.
        /// </summary>
        private static void Apply(Dictionary<string, string> v, SquishRig rig)
        {
            rig.Amount = Get(v, "amount", rig.Amount, 0f, 3f);
            rig.GravityScale = Get(v, "gravity", rig.GravityScale, 0f, 3f);
            rig.Motion = Get(v, "sens", rig.Motion, 0f, 3f);
            rig.MaxSag = Get(v, "limit", rig.MaxSag, 0.005f, 0.15f);
            rig.Bounce = Get(v, "bounce", rig.Bounce, 0f, 1f);
            rig.Trail = Get(v, "trail", rig.Trail, 0f, 1f);
            rig.Delay = Get(v, "delay", rig.Delay, 0f, 0.4f);
            rig.FrequencyScale = Get(v, "freqScale", rig.FrequencyScale, 0.2f, 2f);
            rig.DampingScale = Get(v, "dampScale", rig.DampingScale, 0.15f, 2f);

            foreach (var kv in v)
            {
                if (!kv.Key.StartsWith(PartPrefix, StringComparison.Ordinal)) continue;
                var t = rig.TargetByBone(kv.Key.Substring(PartPrefix.Length));
                if (t == null) continue;

                var f = kv.Value.Split(',');
                if (f.Length < 7) continue;
                t.Enabled = f[0].Trim() != "0";
                t.Weight = P(f[1], t.Weight, 0f, 0.06f);
                t.Spread = P(f[2], t.Spread, 0f, 1.5f);
                t.Frequency = P(f[3], t.Frequency, 0.3f, 6f);
                t.Damping = P(f[4], t.Damping, 0.05f, 1f);
                t.Sensitivity = P(f[5], t.Sensitivity, 0f, 3f);
                t.Lean = P(f[6], t.Lean, 0f, 1f);
            }
        }

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static float P(string s, float fallback, float min, float max)
            => float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                   out float value)
                ? Mathf.Clamp(value, min, max)
                : fallback;

        private static float Get(Dictionary<string, string> v, string key, float fallback,
                                 float min, float max)
            => v.TryGetValue(key, out var raw) ? P(raw, fallback, min, max) : fallback;

        private static Dictionary<string, Dictionary<string, string>> ReadAll()
        {
            var all = new Dictionary<string, Dictionary<string, string>>();
            if (!File.Exists(FilePath)) return all;

            Dictionary<string, string> current = null;
            try
            {
                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;

                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        current = new Dictionary<string, string>();
                        all[line.Substring(1, line.Length - 2).Trim()] = current;
                        continue;
                    }

                    if (current == null) continue;
                    int split = line.IndexOf('=');
                    if (split <= 0) continue;
                    current[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
                }
            }
            catch (Exception e)
            {
                SquishPlugin.Log.LogWarning("Could not read squish presets: " + e.Message);
            }
            return all;
        }

        private static bool WriteAll(Dictionary<string, Dictionary<string, string>> all)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Squish presets. One [name] block per preset; safe to hand-edit.");
            sb.AppendLine("# part.<bone>=enabled,weight,spread,freq,damp,sens,lean");

            foreach (var preset in all)
            {
                sb.AppendLine();
                sb.Append('[').Append(preset.Key).AppendLine("]");
                foreach (var entry in preset.Value)
                    sb.Append(entry.Key).Append('=').AppendLine(entry.Value);
            }

            try
            {
                File.WriteAllText(FilePath, sb.ToString());
                _names = Sorted(all.Keys);
                return true;
            }
            catch (Exception e)
            {
                SquishPlugin.Log.LogWarning("Could not write squish presets: " + e.Message);
                _names = null;          // re-read next time, so the list shows what is on disk
                return false;
            }
        }
    }
}
