// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System;
using System.Collections.Generic;
using UnityEngine;

namespace BakeShared
{
    /// <summary>
    /// Keeps accessories on the crotch and waist with the skin they sit on.
    ///
    /// The game hangs an accessory on one bone, but the skin there answers to several: next to the crotch half of it
    /// follows cf_s_waist02, which Squish and Jiggle move, while the accessory hangs on cf_j_kokan, which they mostly
    /// leave alone. So the skin moved and the accessory stayed. Here the attach point is moved the way the skin under
    /// the accessory moves, from the same bone weights the mesh is drawn with. No bone of the body is touched.
    /// </summary>
    internal class AttachFollow : DrawPass.Step
    {
        /// <summary>The points that hang beside the bones we move. a_n_dan moves with the penis itself and is left out.</summary>
        private static readonly string[] Names = { "a_n_kokan", "a_n_ana", "a_n_waist", "a_n_waist_f", "a_n_waist_b", "a_n_waist_L", "a_n_waist_R" };

        /// <summary>For a body mesh that can't be read: measured on the game's own body, the same in both games.</summary>
        private static readonly string[] Fallback =
        {
            "cf_s_waist02 0.55 cf_j_kokan 0.45", "cf_s_ana 0.64 cf_j_ana 0.24 cf_s_waist02 0.12",
            "cf_s_spine01 0.57 cf_s_waist01 0.35 cf_s_spine02 0.08", "cf_s_spine01 0.54 cf_s_waist01 0.46",
            "cf_s_waist01 0.55 cf_s_waist02 0.34 cf_s_spine01 0.11", "cf_s_waist01 0.54 cf_s_spine01 0.35 cf_s_waist02 0.11",
            "cf_s_waist01 0.54 cf_s_spine01 0.35 cf_s_waist02 0.11",
        };

        /// <summary>One bone the skin under some accessory follows, as it was before our offsets.</summary>
        private class Bone
        {
            public Transform T;
            public Quaternion Clean, Turn;
        }

        private class Point
        {
            public Transform T;
            public int Name;
            public readonly List<Bone> Bones = new List<Bone>();
            public readonly List<float> Weights = new List<float>();
            /// <summary>For each bone, the middle of the skin it carries here, in the bone's own space.</summary>
            public readonly List<Vector3> Spots = new List<Vector3>();
            /// <summary>Middle of its accessories, in the point's own space, when the weights were read.</summary>
            public Vector3 At = new Vector3(9e9f, 0f, 0f);
            public bool Used, On;

            public Vector3 World, Skin, LocalPosition, LocalScale, Size;
            public Quaternion Turned, LocalRotation;
        }

        private class Body
        {
            public ChaControl Character;
            public SkinnedMeshRenderer Skin;
            public Mesh Mesh;
            public Transform[] MeshBones;
            public Vector3[] Vertices;
            public int[] Triangles;
            public BoneWeight[] Weights;
            public Matrix4x4[] Bind;
            public readonly List<Bone> Bones = new List<Bone>();
            public readonly List<Point> Points = new List<Point>();
            /// <summary>The skin as it stands now, in the world, for finding what is near an accessory.</summary>
            public Vector3[] Posed;
            public int PosedAt = -1;
            public float Next;
            public bool Any;
        }

        private static AttachFollow _instance;
        private static readonly List<Body> Bodies = new List<Body>();
        private static readonly List<ChaControl> Wanted = new List<ChaControl>();
        /// <summary>Fills in the characters that have a rig.</summary>
        private static Action<List<ChaControl>> _collect;
        /// <summary>For tests: off, everything hangs as the game has it.</summary>
        internal static bool Enabled = true;

        /// <summary>The first half looks at the clean bones before any offset is on; the second moves the points after all are.</summary>
        internal static void Create(Action<List<ChaControl>> collect)
        {
            if (_instance != null) return;
            _collect = collect;
            DrawPass.Add(new Look());
            DrawPass.Add(_instance = new AttachFollow());
        }

        private class Look : DrawPass.Step
        {
            public override int Order => 10;
            public override void NewFrame() => FindBodies();
            public override void On() => LookAtClean();
            public override void Off() => _looked = false;
        }

        private static bool _looked;
        private bool _on;
        public override int Order => 40;

        /// <summary>The attach points of this character that carry something, for a KKPE bake.</summary>
        public static void AddUsed(ChaControl character, List<Transform> into)
        {
            if (!Enabled || character == null) return;
            foreach (var body in Bodies)
                if (body.Character == character)
                    foreach (var p in body.Points)
                        if (p.T != null && HasItem(p.T) && !into.Contains(p.T)) into.Add(p.T);
        }

        private static bool HasItem(Transform point)
        {
            for (int i = 0; i < point.childCount; i++) if (point.GetChild(i).gameObject.activeSelf) return true;
            return false;
        }

        // --- who, and which bones ---

        private static void FindBodies()
        {
            Wanted.Clear();
            if (Enabled && _collect != null) _collect(Wanted);
            for (int i = Bodies.Count - 1; i >= 0; i--)
                if (Bodies[i].Character == null || !Wanted.Contains(Bodies[i].Character)) Bodies.RemoveAt(i);
            foreach (var c in Wanted)
            {
                if (c == null) continue;
                Body body = null;
                foreach (var b in Bodies) if (b.Character == c) body = b;
                if (body == null) Bodies.Add(body = new Body { Character = c });
                Refresh(body);
            }
        }

        /// <summary>Accessories change, move and come off; the body can be another one after a character change.</summary>
        private static void Refresh(Body body)
        {
            bool gone = body.Points.Count == 0 || body.Skin == null || body.Skin.sharedMesh != body.Mesh;
            foreach (var p in body.Points) if (p.T == null) gone = true;
            if (!gone && Time.unscaledTime < body.Next) return;
            body.Next = Time.unscaledTime + 0.5f;
            if (gone && !Find(body)) return;

            body.Any = false;
            foreach (var p in body.Points)
            {
                p.Used = !BakeHub.IsBaked(p.T) && HasItem(p.T);
                if (!p.Used) continue;
                body.Any = true;
                var at = Middle(p.T);
                if ((at - p.At).sqrMagnitude < 4e-6f) continue;      // 2 mm
                p.At = at;
                ReadWeights(body, p);
            }
        }

        private static bool Find(Body body)
        {
            body.Points.Clear();
            body.Bones.Clear();
            body.Vertices = null;
            body.Any = false;
            body.Skin = null;
            foreach (var smr in body.Character.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.name == "o_body_a" && smr.sharedMesh != null) { body.Skin = smr; break; }
            if (body.Skin == null) return false;
            body.Mesh = body.Skin.sharedMesh;
            body.MeshBones = body.Skin.bones;
            // From the skeleton, not from the character: the body prefab carries attach points of the same names.
            var top = body.Character.objBodyBone != null ? body.Character.objBodyBone.transform : body.Character.transform;
            foreach (var t in top.GetComponentsInChildren<Transform>(true))
            {
                int name = Array.IndexOf(Names, t.name);
                if (name >= 0 && !body.Points.Exists(p => p.Name == name)) body.Points.Add(new Point { T = t, Name = name });
            }
            return body.Points.Count > 0;
        }

        /// <summary>Where the accessories on a point really are: they can be shifted a long way from it.</summary>
        private static Vector3 Middle(Transform point)
        {
            var sum = Vector3.zero;
            int n = 0;
            for (int i = 0; i < point.childCount; i++)
            {
                var item = point.GetChild(i);
                if (!item.gameObject.activeSelf) continue;
                var move = item.Find("N_move");
                sum += point.InverseTransformPoint((move != null ? move : item).position);
                n++;
            }
            return n > 0 ? sum / n : Vector3.zero;
        }

        /// <summary>Per bone: xyz = its skin's places times their weights, w = the weights together.</summary>
        private static readonly Dictionary<int, Vector4> Sum = new Dictionary<int, Vector4>();

        /// <summary>
        /// Skins the body once, by hand. On the character's own shape and pose, not the mesh's rest pose: on a body with
        /// other proportions a different piece of skin is nearest.
        /// </summary>
        private static bool Pose(Body body)
        {
            if (body.PosedAt == Time.frameCount) return true;
            var v = body.Vertices;
            int bones = Mathf.Min(body.Bind.Length, body.MeshBones.Length);
            var m = new Matrix4x4[bones];
            for (int i = 0; i < bones; i++) m[i] = body.MeshBones[i] != null ? body.MeshBones[i].localToWorldMatrix * body.Bind[i] : Matrix4x4.zero;
            if (body.Posed == null || body.Posed.Length != v.Length) body.Posed = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var w = body.Weights[i];
                if (w.boneIndex0 >= bones || w.boneIndex1 >= bones || w.boneIndex2 >= bones || w.boneIndex3 >= bones) return false;
                var sum = m[w.boneIndex0].MultiplyPoint3x4(v[i]) * w.weight0;
                if (w.weight1 > 0f) sum += m[w.boneIndex1].MultiplyPoint3x4(v[i]) * w.weight1;
                if (w.weight2 > 0f) sum += m[w.boneIndex2].MultiplyPoint3x4(v[i]) * w.weight2;
                if (w.weight3 > 0f) sum += m[w.boneIndex3].MultiplyPoint3x4(v[i]) * w.weight3;
                body.Posed[i] = sum;
            }
            body.PosedAt = Time.frameCount;
            return true;
        }

        /// <summary>The bones the skin nearest to the accessory follows.</summary>
        private static void ReadWeights(Body body, Point p)
        {
            p.Bones.Clear();
            p.Weights.Clear();
            p.Spots.Clear();
            if (body.Vertices == null)
            {
                body.Vertices = new Vector3[0];
                if (body.Mesh.isReadable) { body.Vertices = body.Mesh.vertices; body.Triangles = body.Mesh.triangles; body.Weights = body.Mesh.boneWeights; body.Bind = body.Mesh.bindposes; }
            }
            var v = body.Vertices;
            if (v.Length > 0 && body.Weights.Length == v.Length && Pose(body))
            {
                var now = body.Posed;
                var at = p.T.TransformPoint(p.At);
                float near = float.MaxValue;
                for (int i = 0; i < v.Length; i++) near = Mathf.Min(near, (now[i] - at).sqrMagnitude);
                near = Mathf.Sqrt(near);
                float all = 0f;
                Sum.Clear();
                // On the skin: the very spot under it, for the skin next to an opening moves quite differently a few
                // millimetres on. Around the waist an item's middle is inside the body: there the skin around it counts,
                // the more of it the further away. Between the two one goes over into the other.
                float wide = Mathf.InverseLerp(0.015f, 0.03f, near);
                if (wide < 1f)
                {
                    float best = float.MaxValue, u = 0f, w = 0f, reach = near + 0.03f;
                    reach *= reach;
                    int from = -1;
                    var tris = body.Triangles;
                    for (int i = 0; i + 2 < tris.Length; i += 3)
                    {
                        Vector3 a = now[tris[i]], b = now[tris[i + 1]], c = now[tris[i + 2]];
                        if ((a - at).sqrMagnitude > reach && (b - at).sqrMagnitude > reach && (c - at).sqrMagnitude > reach) continue;
                        float d = (Nearest(at, a, b, c, out float bu, out float bw) - at).sqrMagnitude;
                        if (d >= best) continue;
                        best = d; from = i; u = bu; w = bw;
                    }
                    if (from >= 0)
                    {
                        Skin(body, tris[from], (1f - u - w) * (1f - wide));
                        Skin(body, tris[from + 1], u * (1f - wide));
                        Skin(body, tris[from + 2], w * (1f - wide));
                        all += 1f - wide;
                    }
                }
                if (wide > 0f || all <= 0f)
                {
                    float soft = Mathf.Max(0.007f, near * 0.5f), sum = 0f;
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < v.Length; i++)
                        {
                            float d = ((now[i] - at).magnitude - near) / soft;
                            if (d > 3f) continue;
                            float k = Mathf.Exp(-d * d);
                            if (pass == 0) sum += k; else Skin(body, i, k / sum * (all <= 0f ? 1f : wide));
                        }
                    all = 1f;
                }
                float kept = 0f;
                foreach (var kv in Sum)
                {
                    if (kv.Value.w < 0.005f * all || kv.Key >= body.MeshBones.Length || body.MeshBones[kv.Key] == null) continue;
                    p.Bones.Add(BoneOf(body, body.MeshBones[kv.Key]));
                    p.Weights.Add(kv.Value.w);
                    p.Spots.Add(body.Bind[kv.Key].MultiplyPoint3x4((Vector3)kv.Value / kv.Value.w));
                    kept += kv.Value.w;
                }
                for (int i = 0; i < p.Weights.Count; i++) p.Weights[i] /= kept;
            }
            if (p.Bones.Count > 0) return;

            var parts = Fallback[p.Name].Split(' ');
            for (int i = 0; i + 1 < parts.Length; i += 2)
            {
                var bone = Array.Find(body.MeshBones, b => b != null && b.name == parts[i]);
                if (bone == null) continue;
                p.Bones.Add(BoneOf(body, bone));
                p.Weights.Add(float.Parse(parts[i + 1], System.Globalization.CultureInfo.InvariantCulture));
                p.Spots.Add(bone.InverseTransformPoint(p.T.TransformPoint(p.At)));
            }
        }

        private static void Skin(Body body, int i, float k)
        {
            var w = body.Weights[i];
            var at = body.Vertices[i];
            Count(w.boneIndex0, w.weight0 * k, at); Count(w.boneIndex1, w.weight1 * k, at);
            Count(w.boneIndex2, w.weight2 * k, at); Count(w.boneIndex3, w.weight3 * k, at);
        }

        /// <summary>The nearest place on a triangle, as shares u of b and w of c.</summary>
        private static Vector3 Nearest(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out float u, out float w)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) { u = 0f; w = 0f; return a; }
            var bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) { u = 1f; w = 0f; return b; }
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) { u = d1 > d3 ? d1 / (d1 - d3) : 0f; w = 0f; return a + ab * u; }
            var cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) { u = 0f; w = 1f; return c; }
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) { u = 0f; w = d2 > d6 ? d2 / (d2 - d6) : 0f; return a + ac * w; }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            {
                float all = d4 - d3 + (d5 - d6);
                w = all > 0f ? (d4 - d3) / all : 0f;
                u = 1f - w;
                return b + (c - b) * w;
            }
            float sum = va + vb + vc;
            if (sum <= 0f) { u = 0f; w = 0f; return a; }
            u = vb / sum;
            w = vc / sum;
            return a + ab * u + ac * w;
        }

        private static void Count(int bone, float weight, Vector3 at)
        {
            if (weight <= 0f) return;
            Sum.TryGetValue(bone, out Vector4 had);
            Sum[bone] = had + new Vector4(at.x * weight, at.y * weight, at.z * weight, weight);
        }

        /// <summary>The middle of that patch of skin with the bones as they are now, exactly as the mesh is skinned.</summary>
        private static Vector3 Patch(Point p)
        {
            var sum = Vector3.zero;
            float all = 0f;
            for (int i = 0; i < p.Bones.Count; i++)
            {
                var t = p.Bones[i].T;
                if (t == null) continue;
                sum += t.TransformPoint(p.Spots[i]) * p.Weights[i];
                all += p.Weights[i];
            }
            return all > 0.5f ? sum / all : p.T.position;
        }

        private static Bone BoneOf(Body body, Transform t)
        {
            foreach (var b in body.Bones) if (b.T == t) return b;
            var made = new Bone { T = t };
            body.Bones.Add(made);
            return made;
        }

        // --- every frame ---

        private static void LookAtClean()
        {
            if (_looked) return;
            _looked = true;
            foreach (var body in Bodies)
            {
                if (!body.Any || body.Character == null) continue;
                foreach (var b in body.Bones) if (b.T != null) b.Clean = b.T.rotation;
                foreach (var p in body.Points)
                {
                    if (!p.Used || p.T == null) continue;
                    p.World = p.T.position;
                    p.Turned = p.T.rotation;
                    p.Size = p.T.lossyScale;
                    p.Skin = Patch(p);
                }
            }
        }

        public override void On()
        {
            if (_on || !_looked) return;
            _on = true;
            foreach (var body in Bodies)
            {
                if (!body.Any || body.Character == null) continue;
                foreach (var b in body.Bones) if (b.T != null) b.Turn = b.T.rotation * Quaternion.Inverse(b.Clean);
                foreach (var p in body.Points) if (p.Used && p.T != null) Move(p);
            }
        }

        private static void Move(Point p)
        {
            float x = 0f, y = 0f, z = 0f, w = 0f, all = 0f;
            for (int i = 0; i < p.Bones.Count; i++)
            {
                var b = p.Bones[i];
                if (b.T == null) continue;
                float k = p.Weights[i];
                all += k;
                if (b.Turn.w < 0f) k = -k;       // small turns: all on the side of no turn
                x += b.Turn.x * k; y += b.Turn.y * k; z += b.Turn.z * k; w += b.Turn.w * k;
            }
            float size = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            if (all < 0.5f || size < 1e-3f) return;
            var to = Patch(p);
            var turn = new Quaternion(x / size, y / size, z / size, w / size);

            p.LocalPosition = p.T.localPosition;
            p.LocalRotation = p.T.localRotation;
            p.LocalScale = p.T.localScale;
            p.On = true;
            p.T.position = to + turn * (p.World - p.Skin);
            p.T.rotation = turn * p.Turned;
            // The flesh flattens and bulges; a ring or a tail doesn't.
            var now = p.T.lossyScale;
            if (now.x > 1e-4f && now.y > 1e-4f && now.z > 1e-4f)
                p.T.localScale = new Vector3(p.LocalScale.x * p.Size.x / now.x, p.LocalScale.y * p.Size.y / now.y, p.LocalScale.z * p.Size.z / now.z);
        }

        public override void Off()
        {
            if (!_on) return;
            _on = false;
            foreach (var body in Bodies)
                foreach (var p in body.Points)
                {
                    if (!p.On) continue;
                    p.On = false;
                    if (p.T == null) continue;
                    p.T.localPosition = p.LocalPosition;
                    p.T.localRotation = p.LocalRotation;
                    p.T.localScale = p.LocalScale;
                }
        }
    }
}
