// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using UnityEngine;

namespace BakeShared
{
    /// <summary>
    /// The one place that decides when bones move for drawing and when they are put back.
    ///
    /// Everything that adds to a body (the bake's hold, Jiggle, Squish, then the accessories that follow the skin) is a
    /// step. Steps go on in order after every other plugin has written its pose, and off again in reverse as soon as the
    /// cameras have drawn, so nothing else ever reads our offsets as the body's own pose.
    ///
    /// KKS: on at Camera.onPreCull; SkinHook makes the drawn mesh follow.
    /// KK:  on at the very end of LateUpdate, before Unity 5.6 skins the meshes. At onPreCull a test mesh followed, but a
    ///      real character's skin was drawn up to 3 mm behind its bones (Jiggle/test Part_pix; this way: 1 mm, the
    ///      measuring error). For another camera, or a capture later in the frame, they go on again with the same values.
    /// </summary>
    internal class DrawPass : MonoBehaviour
    {
        internal abstract class Step
        {
            /// <summary>Lower goes on earlier and comes off later.</summary>
            public abstract int Order { get; }
            /// <summary>Once a frame, with the steps before it on and nothing of its own: work out this frame's offsets.</summary>
            public virtual void NewFrame() { }
            /// <summary>For every camera. Does nothing while already on.</summary>
            public abstract void On();
            public abstract void Off();
        }

        private static readonly List<Step> Steps = new List<Step>();
        private static DrawPass _instance;

        private int _frame = -1;
        /// <summary>Cameras rendering now: one may render inside another's render (mirrors, reflections).</summary>
        private int _rendering;

        internal static void Create()
        {
            if (_instance != null) return;
            var go = new GameObject("BonesDrawPass");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<DrawPass>();
#if !KKS
            go.AddComponent<LastLateUpdate>();
#endif
        }

        internal static void Add(Step step)
        {
            if (Steps.Contains(step)) return;
            int i = 0;
            while (i < Steps.Count && Steps[i].Order <= step.Order) i++;
            Steps.Insert(i, step);
        }

        internal static void Remove(Step step)
        {
            step.Off();
            Steps.Remove(step);
        }

        private void OnEnable() { Camera.onPreCull += Before; Camera.onPostRender += After; }
        private void OnDisable() { Camera.onPreCull -= Before; Camera.onPostRender -= After; AllOff(); }

        /// <summary>Normally all off already; a camera whose render was cut short leaves them on until here.</summary>
        private void Update()
        {
            _rendering = 0;
            AllOff();
        }

        private void Before(Camera camera)
        {
            _rendering++;
            Begin();
        }

        private void After(Camera camera)
        {
            if (_rendering == 0 || --_rendering > 0) return;
            AllOff();
        }

        /// <summary>
        /// Worked out once per frame and not once per camera: several render each frame, and a video export's own camera
        /// may not be any of the ones on screen.
        /// </summary>
        private void Begin()
        {
            if (Steps.Count == 0) return;
            if (Time.frameCount != _frame)
            {
                _frame = Time.frameCount;
                AllOff();
                // One after the other, each on what the ones before it left: Squish weighs a body Jiggle has pushed.
                for (int i = 0; i < Steps.Count; i++) { Steps[i].NewFrame(); Steps[i].On(); }
                return;
            }
            for (int i = 0; i < Steps.Count; i++) Steps[i].On();
        }

        private static void AllOff()
        {
            for (int i = Steps.Count - 1; i >= 0; i--) Steps[i].Off();
        }

#if !KKS
        /// <summary>After the IK, KKPE, KKABMX and every constraint: they all run in LateUpdate with a lower order.</summary>
        [DefaultExecutionOrder(32000)]
        private class LastLateUpdate : MonoBehaviour
        {
            private void LateUpdate() { if (_instance != null && _instance.enabled) _instance.Begin(); }
        }
#endif
    }
}
