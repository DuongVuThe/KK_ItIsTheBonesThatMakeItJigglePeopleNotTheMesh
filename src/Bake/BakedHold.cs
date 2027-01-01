// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BakeShared
{
    /// <summary>
    /// Keeps a bake on the bones the game writes after KKPE.
    ///
    /// KKPE puts its values on once, right after the IK. The game's thigh twist runs later and writes over the
    /// thighs' rotation, so those keys play but never show. This puts
    /// KKPE's value back just before drawing and takes it off again after, for baked bones only.
    /// </summary>
    internal class BakedHold : MonoBehaviour
    {
        private class Held
        {
            public Transform Bone;
            public object Data;
            /// <summary>Channels somebody else was seen writing. The rest are only looked at now and then.</summary>
            public readonly bool[] Lost = new bool[3];
            public readonly bool[] On = new bool[3];
            public Vector3 Position, Scale;
            public Quaternion Rotation;
        }

        private readonly Dictionary<ChaControl, List<Held>> _held = new Dictionary<ChaControl, List<Held>>();
        private readonly Dictionary<ChaControl, SkinHook> _skins = new Dictionary<ChaControl, SkinHook>();
        private readonly List<Transform> _moved = new List<Transform>();
        private float _next;
        private int _count = -1, _fresh;
        private bool _first, _all;
        private Step _step;

        internal static void Create(string name)
        {
            var go = new GameObject(name);
            DontDestroyOnLoad(go);
            go.AddComponent<BakedHold>();
        }

        private void OnEnable() => DrawPass.Add(_step ?? (_step = new Step { Hold = this }));

        private void OnDisable()
        {
            if (_step != null) DrawPass.Remove(_step);
            foreach (var s in _skins.Values) s.Release();
            _skins.Clear();
            _held.Clear();
            _count = -1;
        }

        private void Update()
        {
            Off();
            int count = KkpeBridge.CanRelease ? BakeHub.BakedCount : 0;
            if (count == _count && (count == 0 || Time.unscaledTime < _next)) return;
            _next = Time.unscaledTime + 0.5f;
            if (count != _count) _fresh = 60;
            _count = count;
            Find();
        }

        private void Find()
        {
            var was = _held.Values.SelectMany(l => l).Where(h => h.Bone != null).ToDictionary(h => h.Bone);
            _held.Clear();
            var studio = Singleton<Studio.Studio>.Instance;
            if (_count > 0 && studio?.dicObjectCtrl != null)
                foreach (var oci in studio.dicObjectCtrl.Values.OfType<Studio.OCIChar>())
                {
                    if (oci.charInfo == null) continue;
                    var list = new List<Held>();
                    foreach (var bone in BakeHub.BakedOn(oci.charInfo))
                    {
                        var data = KkpeBridge.DataOf(oci, bone);
                        if (data == null) continue;
                        if (!was.TryGetValue(bone, out var h)) { h = new Held { Bone = bone }; _fresh = 60; }
                        h.Data = data;
                        list.Add(h);
                    }
                    if (list.Count > 0) _held[oci.charInfo] = list;
                }
            foreach (var gone in _skins.Keys.Where(c => c == null || !_held.ContainsKey(c)).ToList()) { _skins[gone].Release(); _skins.Remove(gone); }
        }

        private class Step : DrawPass.Step
        {
            public BakedHold Hold;
            public override int Order => 0;
            public override void NewFrame() => Hold.NewFrame();
            public override void On() => Hold.PutAll();
            public override void Off() => Hold.Off();
        }

        private void NewFrame()
        {
            _first = true;
            _all = _fresh > 0 || Time.frameCount % 20 == 0;
            if (_fresh > 0) _fresh--;
        }

        private void PutAll()
        {
            if (_held.Count == 0) return;
            bool first = _first, all = _all;
            _first = _all = false;

            foreach (var kv in _held)
            {
                if (kv.Key == null) continue;
                _moved.Clear();
                foreach (var h in kv.Value)
                {
                    if (!BakeHub.IsBaked(h.Bone)) continue;
                    for (int c = 0; c < 3; c++)
                        if ((all || h.Lost[c]) && !h.On[c] && KkpeBridge.Value(h.Data, c, out object value)) Put(h, c, value);
                    if (h.Lost[0] || h.Lost[1] || h.Lost[2]) _moved.Add(h.Bone);
                }
                if (!first) continue;
                if (!_skins.TryGetValue(kv.Key, out var skin))
                {
                    if (_moved.Count == 0) continue;
                    _skins[kv.Key] = skin = new SkinHook();
                }
                skin.Tick(kv.Key, _moved);
            }
        }

        private static void Put(Held h, int c, object value)
        {
            var t = h.Bone;
            if (c == 1)
            {
                var q = (Quaternion)value;
                if (!h.Lost[1] && Quaternion.Angle(q, t.localRotation) < 0.05f) return;
                h.Rotation = t.localRotation;
                t.localRotation = q;
            }
            else
            {
                var v = (Vector3)value;
                var now = c == 0 ? t.localPosition : t.localScale;
                if (!h.Lost[c] && (v - now).sqrMagnitude < 1e-10f) return;
                if (c == 0) { h.Position = now; t.localPosition = v; } else { h.Scale = now; t.localScale = v; }
            }
            h.Lost[c] = h.On[c] = true;
        }

        private void Off()
        {
            foreach (var list in _held.Values)
                foreach (var h in list)
                {
                    if (h.Bone != null)
                    {
                        if (h.On[0]) h.Bone.localPosition = h.Position;
                        if (h.On[1]) h.Bone.localRotation = h.Rotation;
                        if (h.On[2]) h.Bone.localScale = h.Scale;
                    }
                    h.On[0] = h.On[1] = h.On[2] = false;
                }
        }
    }
}
