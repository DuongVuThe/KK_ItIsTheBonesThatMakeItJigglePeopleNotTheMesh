// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Rhythm
{
    /// <summary>
    /// A section's settings as text, for scenes and for named presets. The pose is not part of a preset. The built-in
    /// ones keep the movement that is chosen, except the one that is a movement of its own.
    /// </summary>
    internal static class RhythmPresets
    {
        public static readonly KeyValuePair<string, string>[] BuiltIn =
        {
            Built("Slow, deep", "speed=0.7;strength=1.1;length=110;push=0.45;sharp=0.15;waist=1.2;shoulders=0.4;answer=0.3;delay=0.2;vary=0;sway=0.5"),
            Built("Steady", "speed=2;strength=1;length=100;push=0.35;sharp=0.5;waist=1.25;shoulders=0.45;answer=0.4;delay=0.15;vary=0;sway=0.5"),
            Built("Fast", "speed=3.5;strength=0.9;length=100;push=0.42;sharp=0.5;waist=1.4;shoulders=0.35;answer=0.35;delay=0.18;vary=0;sway=0.5"),
            Built("Hard", "speed=1.7;strength=1.5;length=105;push=0.25;sharp=0.8;waist=1.35;shoulders=0.5;answer=0.55;delay=0.12;vary=0.15;sway=0.5"),
            Built("Grind", "style=Grind;speed=0.9;strength=1;length=130;push=0.5;sharp=0;waist=1.3;shoulders=0.3;answer=0.4;delay=0.2;vary=0;sway=0.5"),
        };

        private static KeyValuePair<string, string> Built(string name, string text) => new KeyValuePair<string, string>(name, text);

        private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        public static string Text(Section s)
            => "style=" + s.Style + ";speed=" + F(s.Speed) + ";strength=" + F(s.Strength) + ";length=" + F(s.Length) + ";push=" + F(s.Push) + ";sharp=" + F(s.Sharp)
             + ";waist=" + F(s.Waist) + ";shoulders=" + F(s.Shoulders) + ";answer=" + F(s.Answer) + ";delay=" + F(s.Delay) + ";vary=" + F(s.Vary) + ";sway=" + F(s.Sway)
             + ";up=" + F(s.Up) + ";side=" + F(s.Side) + ";head=" + (s.Head ? 1 : 0) + ";blend=" + F(s.Blend) + ";linked=" + (s.Linked ? 1 : 0);

        /// <summary>What a text doesn't name stays as it is.</summary>
        public static void Apply(string text, Section s, bool preset)
        {
            foreach (var part in text.Split(';'))
            {
                int at = part.IndexOf('=');
                if (at <= 0) continue;
                string key = part.Substring(0, at).Trim(), value = part.Substring(at + 1).Trim();
                if (key == "style") { try { s.Style = (Style)Enum.Parse(typeof(Style), value); } catch (ArgumentException) { } continue; }
                if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.IsNaN(v) || float.IsInfinity(v)) continue;
                switch (key)
                {
                    case "speed": s.Speed = v; break;
                    case "strength": s.Strength = v; break;
                    case "length": s.Length = v; break;
                    case "push": s.Push = v; break;
                    case "sharp": s.Sharp = v; break;
                    case "waist": s.Waist = v; break;
                    case "shoulders": s.Shoulders = v; break;
                    case "answer": s.Answer = v; break;
                    case "delay": s.Delay = v; break;
                    case "vary": s.Vary = v; break;
                    case "sway": s.Sway = v; break;
                    // The direction belongs to the pose, not to the way of moving.
                    case "up": if (!preset) s.Up = v; break;
                    case "side": if (!preset) s.Side = v; break;
                    case "head": if (!preset) s.Head = v != 0f; break;
                    case "blend": if (!preset) s.Blend = v; break;
                    case "linked": if (!preset) s.Linked = v != 0f; break;
                }
            }
        }

        // --- the user's own, one line each ---

        private static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "Rhythm.presets.txt");
        private static SortedDictionary<string, string> _own;

        public static SortedDictionary<string, string> Own
        {
            get
            {
                if (_own != null) return _own;
                _own = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (File.Exists(FilePath))
                        foreach (var line in File.ReadAllLines(FilePath))
                        {
                            int at = line.IndexOf('|');
                            if (at > 0 && !line.StartsWith("#")) _own[line.Substring(0, at).Trim()] = line.Substring(at + 1);
                        }
                }
                catch (Exception e) { RhythmPlugin.Log.LogWarning("Could not read the rhythm presets: " + e.Message); }
                return _own;
            }
        }

        /// <summary>Why a name can't be used, or null.</summary>
        public static string Problem(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Type a name first";
            if (name.IndexOfAny(new[] { '|', '#', '\r', '\n' }) >= 0) return "A name can't contain | or #";
            return BuiltIn.Any(b => string.Equals(b.Key, name, StringComparison.OrdinalIgnoreCase)) ? "That one is built in" : null;
        }

        public static void Save(string name, Section s) { Own[name.Trim()] = Text(s); Write(); }
        public static void Delete(string name) { if (Own.Remove(name)) Write(); }

        private static void Write()
        {
            var sb = new StringBuilder("# Rhythm presets: name|settings\r\n");
            foreach (var p in Own) sb.Append(p.Key).Append('|').Append(p.Value).Append("\r\n");
            try { File.WriteAllText(FilePath, sb.ToString()); }
            catch (Exception e) { RhythmPlugin.Log.LogWarning("Could not write the rhythm presets: " + e.Message); _own = null; }
        }
    }
}
