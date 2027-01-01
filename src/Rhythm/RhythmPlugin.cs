// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using BepInEx.Configuration;
using BepInEx.Logging;
using KKAPI.Studio.SaveLoad;
using UnityEngine;

namespace Rhythm
{
    /// <summary>
    /// The movement itself: two characters posed together, a speed and a strength, and Rhythm works out what hips,
    /// waist and shoulders of both do. It only writes normal Timeline keys on Studio's own handles, so a finished
    /// scene doesn't need it; Jiggle and Squish then add what the bodies make of it.
    /// </summary>
    internal static class RhythmPlugin
    {
        public const string DataId = "studio.body.rhythm";

        internal static ManualLogSource Log => ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.BonesPlugin.Log;
        public static ConfigEntry<KeyboardShortcut> WindowHotkey;

        internal static void Bind(ConfigFile config)
            => WindowHotkey = config.Bind("Rhythm", "WindowHotkey", new KeyboardShortcut(KeyCode.A, KeyCode.LeftControl, KeyCode.LeftShift), "Opens the window on the tab Rhythm. Pressed again there, it closes.");

        internal static void Start()
        {
            RhythmRunner.Create();
            StudioSaveLoadApi.RegisterExtraBehaviour<RhythmSceneData>(DataId);
        }
    }
}
