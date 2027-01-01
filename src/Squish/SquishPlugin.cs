// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using BepInEx.Configuration;
using BepInEx.Logging;
using BakeShared;
using KKAPI.Studio.SaveLoad;
using UnityEngine;

namespace Squish
{
    /// <summary>
    /// Weight, rather than wobble.
    ///
    /// Jiggle answers what happens when something hits the body. This answers the other half. Flesh has mass, mass has
    /// a direction, and that direction is fixed in the world rather than in the character - so the sag turns as she
    /// does. Lie her on her side and everything soft falls sideways and stays there. That is the part which reads as
    /// squishy, because it is present in every frame including the still ones.
    /// </summary>
    internal static class SquishPlugin
    {
        /// <summary>What scenes save it under: never change it.</summary>
        public const string DataId = "studio.body.squish";
        public const string Version = ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.BonesPlugin.Version;

        internal static ManualLogSource Log => ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.BonesPlugin.Log;
        public static ConfigEntry<KeyboardShortcut> WindowHotkey;
        public static ConfigEntry<bool> MirrorValues;

        internal static void Bind(ConfigFile config)
        {
            WindowHotkey = config.Bind("Squish", "WindowHotkey", new KeyboardShortcut(KeyCode.S, KeyCode.LeftControl, KeyCode.LeftShift),
                "Opens the window on the tab Squish. Pressed again there, it closes.");
            MirrorValues = config.Bind("Squish", "MirrorValues", true, "Editing one side of a paired part changes the other the same way.");
        }

        internal static void Start()
        {
            BakeHub.Register("Squish", c => SquishRunner.Instance?.Rigs.Find(r => r.Character == c)?.MovedBones().ToArray());
            SquishRunner.Create();
            SquishBake.Create();
            StudioSaveLoadApi.RegisterExtraBehaviour<SquishSceneData>(DataId);
        }
    }
}
