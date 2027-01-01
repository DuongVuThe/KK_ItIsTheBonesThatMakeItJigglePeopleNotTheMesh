// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BakeShared;

namespace Jiggle
{
    /// <summary>
    /// Named hit setups, beside the plugin's config so they outlive the scene: a [name] line, then key=value
    /// lines, safe to edit by hand (the same shape as Squish's). What hits her is left out, since that belongs to
    /// the scene.
    /// </summary>
    internal static class JigglePresets
    {
        private const string PartPrefix = "hit.";
        private static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "Jiggle.presets.txt");
        private static List<string> _names;

        /// <summary>Each starts from the default and changes what it names.</summary>
        public static readonly Dictionary<string, Action<JiggleRig>> BuiltIn = new Dictionary<string, Action<JiggleRig>>
        {
            { "Default", r => { } },
            // Her body is carried by the hit and the flesh stays behind it: waist, belly and thighs go the other way.
            { "Soft wave", r => { r.Rise = 0.1f; r.HitSpeed = 1.7f; r.Bounce = 0.4f; r.Settle = 0.25f; r.Wave = 1.5f; r.Rock = 0.8f;
                Each(r, "siri", h => { h.Push *= 1.25f; h.Squash *= 0.6f; h.Tilt *= 0.3f; h.Splay *= 0.3f; });
                Each(r, "waist", h => { h.Push = -20f; h.Tilt = h.Bone == "cf_s_waist02" ? -9f : 9f; h.Squash = 0f; });
                Each(r, "s_thigh01", h => { h.Push = -28f; h.Splay *= 0.3f; h.Squash = 0f; }); Each(r, "thigh02", h => { h.Push = -28f; h.Splay = 0f; h.Squash = 0f; });
                Each(r, "spine", h => { h.Push = -15f; h.Tilt *= 1.5f; h.Squash = 0f; }); } },
            { "Snappy", r => { r.Rise = 0.05f; r.HitSpeed = 4f; r.Settle = 0.28f; r.Wave = 0.6f; r.Rock = 0.7f; Each(r, "siri", h => h.Tilt *= 1.4f); } },
            { "Heavy butt", r => { r.HitSpeed = 2.4f; r.Settle = 0.13f; r.Rise = 0.09f; Each(r, "siri", h => { h.Push *= 1.7f; h.Squash *= 1.7f; h.Lift = 0.6f; }); Each(r, "waist", h => h.Push *= 1.3f); } },
            { "Turning thighs", r => { r.HitSpeed = 2.8f; Each(r, "thigh", h => { h.Splay *= 2.6f; h.Squash *= 1.4f; }); Each(r, "siri", h => h.Splay *= 1.6f); } },
        };

        private static void Each(JiggleRig rig, string bones, Action<HitPart> change)
        {
            foreach (var t in rig.Targets) if (t.Hit != null && t.Hit.Bone.Contains(bones)) change(t.Hit);
        }

        public static List<string> Names()
        {
            if (_names == null) _names = ReadAll().Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            return _names;
        }

        public static void Refresh() => _names = null;

        /// <summary>Why a name can't be used, or null when it can.</summary>
        public static string Problem(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Type a name first.";
            if (name.IndexOfAny(new[] { '[', ']', '\r', '\n' }) >= 0) return "A name can't contain [ ] or line breaks.";
            return BuiltIn.Keys.Any(b => string.Equals(b, name, StringComparison.OrdinalIgnoreCase)) ? "'" + name + "' is built in - pick another name." : null;
        }

        public static bool Save(string name, JiggleRig rig)
        {
            if (rig == null || Problem(name) != null) return false;
            var all = ReadAll();
            all[name.Trim()] = Capture(rig);
            return WriteAll(all);
        }

        public static void Delete(string name)
        {
            var all = ReadAll();
            if (all.Remove(name)) WriteAll(all);
        }

        public static bool Load(string name, JiggleRig rig)
        {
            if (rig == null) return false;
            if (BuiltIn.TryGetValue(name, out var change)) { Defaults(rig); change(rig); return true; }
            if (!ReadAll().TryGetValue(name, out var values)) return false;
            Defaults(rig);
            Apply(values, rig);
            return true;
        }

        private static void Defaults(JiggleRig rig)
        {
            // A blank rig's own starting values are the defaults: one place to change them.
            var fresh = new JiggleRig();
            rig.HitStrength = fresh.HitStrength; rig.Flesh = fresh.Flesh; rig.Rock = fresh.Rock; rig.Wave = fresh.Wave;
            rig.Rise = fresh.Rise; rig.HitSpeed = fresh.HitSpeed; rig.Bounce = fresh.Bounce; rig.Settle = fresh.Settle;
            rig.Slaps.Amount = fresh.Slaps.Amount; rig.Slaps.Speed = fresh.Slaps.Speed; rig.Slaps.Settle = fresh.Slaps.Settle; rig.Slaps.Spread = fresh.Slaps.Spread;
            foreach (var t in rig.Targets) if (t.Bone != null) t.Hit = HitPart.For(t.Bone.name)?.Copy();
        }

        // --- also the scene's format ---

        public static Dictionary<string, string> Capture(JiggleRig r)
        {
            var v = new Dictionary<string, string>
            {
                { "strength", F(r.HitStrength) }, { "flesh", F(r.Flesh) }, { "rock", F(r.Rock) }, { "wave", F(r.Wave) },
                { "rise", F(r.Rise) }, { "speed", F(r.HitSpeed) }, { "bounce", F(r.Bounce) }, { "settle", F(r.Settle) },
                { "slap", F(r.Slaps.Amount) }, { "slapSpeed", F(r.Slaps.Speed) }, { "slapSettle", F(r.Slaps.Settle) }, { "slapSpread", F(r.Slaps.Spread) },
            };
            foreach (var t in r.Targets)
                if (t.Bone != null && t.Hit != null)
                    v[PartPrefix + t.Bone.name] = (t.Hit.On ? "1" : "0") + "," + string.Join(",", new[] { t.Hit.Delay, t.Hit.Push, t.Hit.Lift, t.Hit.Tilt, t.Hit.Splay, t.Hit.Squash }.Select(F).ToArray());
            return v;
        }

        public static void Apply(Dictionary<string, string> v, JiggleRig r)
        {
            r.HitStrength = P(v, "strength", r.HitStrength); r.Flesh = P(v, "flesh", r.Flesh); r.Rock = P(v, "rock", r.Rock); r.Wave = P(v, "wave", r.Wave);
            r.Rise = P(v, "rise", r.Rise); r.HitSpeed = P(v, "speed", r.HitSpeed); r.Bounce = P(v, "bounce", r.Bounce); r.Settle = P(v, "settle", r.Settle);
            r.Slaps.Amount = P(v, "slap", r.Slaps.Amount); r.Slaps.Speed = P(v, "slapSpeed", r.Slaps.Speed); r.Slaps.Settle = P(v, "slapSettle", r.Slaps.Settle); r.Slaps.Spread = P(v, "slapSpread", r.Slaps.Spread);
            foreach (var kv in v)
            {
                if (!kv.Key.StartsWith(PartPrefix, StringComparison.Ordinal)) continue;
                var h = r.TargetByBone(kv.Key.Substring(PartPrefix.Length))?.Hit;
                var f = kv.Value.Split(',');
                if (h == null || f.Length < 7) continue;
                h.On = f[0].Trim() != "0";
                h.Delay = N(f[1], h.Delay); h.Push = N(f[2], h.Push); h.Lift = N(f[3], h.Lift);
                h.Tilt = N(f[4], h.Tilt); h.Splay = N(f[5], h.Splay); h.Squash = N(f[6], h.Squash);
            }
        }

        private static string F(float x) => x.ToString("R", CultureInfo.InvariantCulture);
        private static float N(string s, float fallback)
            => float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float x) && !float.IsNaN(x) && !float.IsInfinity(x) ? x : fallback;
        private static float P(Dictionary<string, string> v, string key, float fallback) => v.TryGetValue(key, out var s) ? N(s, fallback) : fallback;

        private static Dictionary<string, Dictionary<string, string>> ReadAll()
        {
            var all = new Dictionary<string, Dictionary<string, string>>();
            try
            {
                if (File.Exists(FilePath)) all = Parse(File.ReadAllLines(FilePath));
            }
            catch (Exception e) { JigglePlugin.Log.LogWarning("Could not read jiggle presets: " + e.Message); }
            return all;
        }

        private static Dictionary<string, Dictionary<string, string>> Parse(string[] lines)
        {
            var all = new Dictionary<string, Dictionary<string, string>>();
            Dictionary<string, string> current = null;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (line[0] == '[' && line[line.Length - 1] == ']') { all[line.Substring(1, line.Length - 2).Trim()] = current = new Dictionary<string, string>(); continue; }
                int split = line.IndexOf('=');
                if (current != null && split > 0) current[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
            }
            return all;
        }

        private static bool WriteAll(Dictionary<string, Dictionary<string, string>> all)
        {
            var sb = new StringBuilder("# Jiggle presets. One [name] block per preset; safe to edit by hand." + Environment.NewLine +
                                       "# hit.<bone>=on,delay s,push mm,lift,tilt deg,splay deg,squash %" + Environment.NewLine);
            foreach (var preset in all)
            {
                sb.AppendLine().Append('[').Append(preset.Key).AppendLine("]");
                foreach (var kv in preset.Value) sb.Append(kv.Key).Append('=').AppendLine(kv.Value);
            }
            _names = null;
            try { File.WriteAllText(FilePath, sb.ToString()); return true; }
            catch (Exception e) { JigglePlugin.Log.LogWarning("Could not write jiggle presets: " + e.Message); return false; }
        }
    }
}
