// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using BepInEx;
using BepInEx.Logging;
using BakeShared;
using HarmonyLib;
using KKAPI.Studio;
using UnityEngine;

namespace ItIsTheBonesThatMakeItJigglePeopleNotTheMesh
{
    /// <summary>
    /// Jiggle, Squish and Rhythm in one plugin. They work on their own and share one window, a tab each: Squish is what a body
    /// does with its own weight and movement, Jiggle what something that hits it does. Rhythm keys the
    /// movement of two characters itself.
    ///
    /// Scenes, Timeline keys and presets are saved under the data ids, the Timeline owners "Jiggle" and "Squish" and
    /// the preset file names: never change them.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInProcess("CharaStudio")]
    [BepInDependency("com.joan6694.illusionplugins.timeline", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(KKAPI.KoikatuAPI.GUID)]
    public class BonesPlugin : BaseUnityPlugin
    {
        /// <summary>The config file is saved under it, and only one copy of the plugin may run: never change it.</summary>
        public const string Guid = "studio.body.jigglesquish";
        public const string Name = "ItIsTheBonesThatMakeItJigglePeopleNotTheMesh";
        public const string Version = "1.3.0";
        /// <summary>On top of the window.</summary>
        public const string Title = Name + " " + Version;

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            Jiggle.JigglePlugin.Bind(Config);
            Squish.SquishPlugin.Bind(Config);
            Rhythm.RhythmPlugin.Bind(Config);
            MainWindow.Place = Config.Bind("Window", "Place", "", "Where the window was last, and how big: x, y, width, height.");
            if (!StudioAPI.InsideStudio) return;

            BodyBake.LogWarning = Log.LogWarning;
            BodyBake.LogInfo = Log.LogInfo;
            DrawPass.Create();
            BakedHold.Create("BonesBakedHold");
            AttachFollow.Create(Rigged);
            Jiggle.JigglePlugin.Start();
            Squish.SquishPlugin.Start();
            Rhythm.RhythmPlugin.Start();
            MainWindow.Create(Jiggle.JiggleTab.Create(), Squish.SquishTab.Create(), Rhythm.RhythmTab.Create());

            var harmony = new Harmony(Guid);
            // Studio's own keys (W, E, R, Delete...) wait while something is typed into the window.
            harmony.Patch(AccessTools.Method(typeof(Studio.ShortcutKeyCtrl), "Update"), prefix: new HarmonyMethod(typeof(BonesPlugin), nameof(KeysPre)));
            // A character changed in Studio: both rigs off its bones before, built again after.
            harmony.Patch(AccessTools.Method(typeof(Studio.OCIChar), nameof(Studio.OCIChar.ChangeChara)),
                prefix: new HarmonyMethod(typeof(BonesPlugin), nameof(ChangeCharaPre)));

            // Registration waits a frame: KKAPI refuses Timeline calls while plugins are still loading.
            StartCoroutine(RegisterWhenReady());
            Log.LogInfo(Title + " loaded" + (TimelineRows.Installed ? "." : ", without Timeline."));
        }

        /// <summary>The characters either plugin moves.</summary>
        private static void Rigged(System.Collections.Generic.List<ChaControl> into)
        {
            if (Jiggle.JiggleRunner.Instance != null) foreach (var r in Jiggle.JiggleRunner.Instance.Rigs) into.Add(r.Character);
            if (Squish.SquishRunner.Instance != null) foreach (var r in Squish.SquishRunner.Instance.Rigs) if (!into.Contains(r.Character)) into.Add(r.Character);
        }

        private static bool KeysPre() => !MainWindow.Typing;

        private static void ChangeCharaPre(Studio.OCIChar __instance)
        {
            if (__instance?.charInfo == null || Jiggle.JiggleRunner.Instance == null || Squish.SquishRunner.Instance == null) return;
            Jiggle.JiggleRunner.Instance.StartCoroutine(BakeHub.Carry(__instance));
            Jiggle.JiggleRunner.Instance.BeforeChange(__instance.charInfo);
            Squish.SquishRunner.Instance.BeforeChange(__instance.charInfo);
        }

        private System.Collections.IEnumerator RegisterWhenReady()
        {
            yield return null;
            Jiggle.JiggleInterpolables.RegisterAll();
            Squish.SquishInterpolables.RegisterAll();
        }
    }
}
