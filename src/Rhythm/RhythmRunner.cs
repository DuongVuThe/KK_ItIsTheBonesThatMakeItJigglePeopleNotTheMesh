// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using RootMotion.FinalIK;
using Studio;
using UnityEngine;

namespace Rhythm
{
    /// <summary>
    /// Holds the pairs and shows the preview.
    ///
    /// The preview never touches Studio's handles. It moves the IK solver's own copy of them between reading and
    /// solving, and puts it back, so the pose stays exactly what the user made: it can be dragged, saved or changed
    /// while the preview runs, and nothing has to be restored.
    /// </summary>
    internal class RhythmRunner : MonoBehaviour
    {
        public static RhythmRunner Instance { get; private set; }

        public readonly List<Pair> Pairs = new List<Pair>();
        public bool Preview;
        /// <summary>The section shown while the timeline stands still.</summary>
        public Section Shown;

        internal static void Create()
        {
            if (Instance != null) return;
            var go = new GameObject("RhythmRunner");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<RhythmRunner>();
        }

        /// <summary>Whether this body's handles are moved from here, by the preview or by keys. Jiggle's body rock stays off then.</summary>
        public static bool Drives(ChaControl cha)
        {
            if (Instance == null) return false;
            foreach (var p in Instance.Pairs) if ((Instance.Preview || p.Keys != null) && p.Has(cha)) return true;
            return false;
        }

        public Pair Add(OCIChar a, OCIChar b)
        {
            var pair = new Pair();
            pair.Who[0] = a; pair.Who[1] = b;
            var s = new Section();
            pair.Sections.Add(s);
            pair.TakePose(s, RhythmClock.Now);
            Pairs.Add(pair);
            Check(pair);
            return pair;
        }

        public void RemoveAll() { Pairs.Clear(); Preview = false; Shown = null; }

        // --- a slow look at what could keep it from working ---

        private float _nextLook;

        private void Update()
        {
            if (Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.5f;
            if (Pairs.Count == 0) { if (_hooks.Count > 0) Follow(); return; }
            Pairs.RemoveAll(p => p.Who.Any(w => w?.charInfo == null));
            foreach (var p in Pairs)
            {
                Follow(p);
                // Only for the window, and never in the middle of a playback or an export.
                if (ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.MainWindow.Shows(RhythmTab.Instance) && !RhythmClock.Playing) Check(p);
            }
            Follow();
        }

        /// <summary>
        /// Until keys are written the pose is wherever the user has the handles, so there is no button to forget. With
        /// keys on them, somebody's or ours, the handles move by themselves and only Take pose reads them.
        /// </summary>
        public void Follow(Pair p)
        {
            if (p.Keys != null || RhythmClock.Playing || KeyWriter.Keyed(p)) return;
            foreach (var s in p.Sections) if (s.Linked) p.TakePose(s, RhythmClock.Now);
        }

        public void Check(Pair p)
        {
            p.Problem = Handles.Problem(p.Who[0]) ?? Handles.Problem(p.Who[1]) ?? "";
            int print = KeyWriter.Look(p, out p.Others);
            p.Edited = p.Keys != null && print != p.Keys.Print;
        }

        // --- the preview ---

        private readonly List<Hook> _hooks = new List<Hook>();

        private void LateUpdate() { if (Preview) Follow(); }

        /// <summary>One hook for each character's IK; a changed character brings a new one.</summary>
        private void Follow()
        {
            for (int i = _hooks.Count - 1; i >= 0; i--)
                if (!Preview || _hooks[i].Stale || !Pairs.Any(p => p.Who.Contains(_hooks[i].Oci))) { _hooks[i].Release(); _hooks.RemoveAt(i); }
            if (!Preview) return;
            foreach (var p in Pairs)
                foreach (var oci in p.Who)
                    if (oci?.finalIK != null && !_hooks.Any(h => h.Oci == oci)) _hooks.Add(new Hook(oci));
        }

        public void SetPreview(bool on)
        {
            Preview = on;
            _from = Time.time;
            Follow();
        }

        private float _from;

        /// <summary>Where a handle belongs now, in its own space.</summary>
        internal bool Now(OCIChar oci, int handle, out Vector3 value)
        {
            value = Vector3.zero;
            var pair = Pairs.Find(p => p.Who.Contains(oci));
            if (!Preview || pair == null || pair.Sections.Count == 0) return false;
            int who = pair.Who[0] == oci ? 0 : 1;
            if (RhythmClock.Playing) return pair.At(who, handle, RhythmClock.Now, out value, out _);

            // Standing still: the chosen section over and over, so it can be tuned without playing anything.
            var s = pair.Sections.Contains(Shown) ? Shown : pair.Sections[pair.IndexAt(RhythmClock.Now)];
            if (s.Style == Style.None) return false;
            int i = pair.Sections.IndexOf(s);
            float period = pair.Period(i);
            value = pair.Value(s, who, handle, (Time.time - _from) / period, pair.Count(i), period, out _);
            // A handle being dragged is the new pose at once, as long as no keys hold it.
            if (!pair.Mine(who, handle)) value += Handles.Of(oci, handle).changeAmount.pos - s.Rest[who][handle];
            return true;
        }

        private class Hook
        {
            public readonly OCIChar Oci;
            private readonly FullBodyBipedIK _ik;
            private readonly IKSolverFullBodyBiped _solver;
            private readonly Vector3[] _was = new Vector3[5];
            private readonly bool[] _moved = new bool[5];
            private bool _in;

            public Hook(OCIChar oci)
            {
                Oci = oci;
                _ik = oci.finalIK;
                _solver = _ik.solver;
                _solver.OnPreSolve += Before;
                _solver.OnPostSolve += After;
            }

            public bool Stale => _ik == null || Oci.finalIK != _ik;

            public void Release()
            {
                After();
                _solver.OnPreSolve -= Before;
                _solver.OnPostSolve -= After;
            }

            private void Before()
            {
                if (_in || Instance == null || !Instance.Preview) return;
                _in = true;
                for (int i = 0; i < 5; i++)
                {
                    _moved[i] = false;
                    var space = Handles.Of(Oci, i)?.transformTarget.parent;
                    if (space == null || !Instance.Now(Oci, i, out var value)) continue;
                    var e = Handles.Effector(_solver, i);
                    _was[i] = e.position;
                    _moved[i] = true;
                    e.position = space.TransformPoint(value);
                }
            }

            private void After()
            {
                if (!_in) return;
                _in = false;
                for (int i = 0; i < 5; i++) if (_moved[i]) Handles.Effector(_solver, i).position = _was[i];
            }
        }
    }
}
