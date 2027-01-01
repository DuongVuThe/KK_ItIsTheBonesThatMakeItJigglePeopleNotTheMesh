// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using BakeShared;
using KKAPI.Studio.SaveLoad;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// The force from outside: what a thrust or a slap does to the body it hits.
    ///
    /// This pushes, tips, turns and flattens the butt, thighs, waist and belly at each contact found in the movement
    /// that hits her, passes the hit up her body as a wave, and rocks her through her IK. The older drives (from her
    /// own motion, or a spring kicked at each contact) stay for the scenes made with them.
    /// </summary>
    internal static class JigglePlugin
    {
        /// <summary>What scenes save it under: never change it.</summary>
        public const string DataId = "studio.body.jiggle";
        public const string Version = ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.BonesPlugin.Version;

        internal static ManualLogSource Log => ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.BonesPlugin.Log;
        public static ConfigEntry<KeyboardShortcut> WindowHotkey;
        public static ConfigEntry<bool> MirrorValues;

        internal static void Bind(ConfigFile config)
        {
            WindowHotkey = config.Bind("Jiggle", "WindowHotkey", new KeyboardShortcut(KeyCode.J, KeyCode.LeftControl, KeyCode.LeftShift),
                "Opens the window on the tab Jiggle. Pressed again there, it closes.");
            MirrorValues = config.Bind("Jiggle", "MirrorValues", true, "Editing one side of a paired body part changes the other the same way.");
        }

        internal static void Start()
        {
            BakeHub.Register("Jiggle", c => JiggleRunner.Instance?.Rigs.Find(r => r.Character == c)?.MovedBones().ToArray());
            JiggleRunner.Create();
            JiggleBake.Create();
            StudioSaveLoadApi.RegisterExtraBehaviour<JiggleSceneData>(DataId);
        }
    }
}
