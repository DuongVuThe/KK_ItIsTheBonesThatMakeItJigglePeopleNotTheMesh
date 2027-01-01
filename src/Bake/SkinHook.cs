// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using UnityEngine;

namespace BakeShared
{
    /// <summary>
    /// Makes the drawn mesh follow bones moved at Camera.onPreCull.
    ///
    /// Unity uploads the bone matrices before onPreCull, so a bone written there moves without anything on screen
    /// following, unless the renderer re-gathers them per render. Jiggle, Squish and BubbleBody all need that on
    /// the same renderers, so nobody may switch it off while another still wants it: our two plugins count their
    /// uses together, and with BubbleBody installed (which sets it once, when a body is set up) it is left on.
    /// </summary>
    internal class SkinHook
    {
        private static Dictionary<SkinnedMeshRenderer, int> Uses
        {
            get
            {
                const string slot = "hidrone.SkinHook.1";
                if (AppDomain.CurrentDomain.GetData(slot) is Dictionary<SkinnedMeshRenderer, int> have) return have;
                var made = new Dictionary<SkinnedMeshRenderer, int>();
                AppDomain.CurrentDomain.SetData(slot, made);
                return made;
            }
        }

        private readonly List<SkinnedMeshRenderer> _mine = new List<SkinnedMeshRenderer>();
        private readonly HashSet<SkinnedMeshRenderer> _seen = new HashSet<SkinnedMeshRenderer>();
        private readonly HashSet<Transform> _under = new HashSet<Transform>();
        public int Count => _mine.Count;
        private int _mask;
        private float _next;

        /// <param name="moved">The bones the rig moves now.</param>
        public void Tick(ChaControl character, List<Transform> moved)
        {
            // KK has no such switch (Unity 5.6): there the bones move before the meshes are skinned, see DrawPass.
#if KKS
            // A scene load takes the body away in the middle of a frame.
            if (character == null) return;
            int mask = 17;
            foreach (var b in moved) mask = mask * 31 + (b != null ? b.GetInstanceID() : 0);
            bool changed = mask != _mask;
            if (changed)
            {
                Release();
                _mask = mask;
                foreach (var b in moved)
                    if (b != null)
                        foreach (var t in b.GetComponentsInChildren<Transform>(true)) _under.Add(t);
            }

            // Clothes put on later need it too: once a second, and only renderers not looked at yet.
            if (_under.Count > 0 && (changed || Time.unscaledTime >= _next))
            {
                _next = Time.unscaledTime + 1f;
                foreach (var smr in character.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!_seen.Add(smr)) continue;
                    foreach (var bone in smr.bones)
                    {
                        if (bone == null || !_under.Contains(bone)) continue;
                        Uses.TryGetValue(smr, out int n);
                        Uses[smr] = n + 1;
                        _mine.Add(smr);
                        break;
                    }
                }
            }

            foreach (var smr in _mine) if (smr != null) smr.forceMatrixRecalculationPerRender = true;
#endif
        }

        public void Release()
        {
            bool keep = Chainloader.PluginInfos.ContainsKey("bubblebody");
            foreach (var smr in _mine)
            {
                Uses.TryGetValue(smr, out int n);
                if (n > 1) { Uses[smr] = n - 1; continue; }
                Uses.Remove(smr);
#if KKS
                if (smr != null && !keep) smr.forceMatrixRecalculationPerRender = false;
#endif
            }
            _mine.Clear();
            _seen.Clear();
            _under.Clear();
            _mask = 0;
        }
    }
}
