using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace FuckAllCheatersMenu
{
    // Local visual indicator only. A report is an observation, not proof of cheating.
    // Generate silhouette edges instead of painting the entire avatar red.
    internal sealed class FlaggedPlayerOutline : IDisposable
    {
        private const int MaxVertices = 24000;
        private const int MaxIndices = 120000;
        private const int MaxSegments = 4096;
        private static readonly FieldInfo? MainSkin = typeof(VRRig).GetField("mainSkin",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private readonly SkinnedMeshRenderer _source;
        private readonly GameObject _root;
        private readonly Mesh _baked;
        private readonly Mesh _mesh;
        private readonly int[] _triangles;
        private readonly Edge[] _edges;
        private readonly bool[] _frontFaces;
        private readonly Vector3[] _worldVertices;
        private readonly List<Vector3> _localVertices = new();
        private readonly List<Vector3> _vertices = new();
        private readonly List<int> _indices = new();
        private readonly List<Color32> _colors = new();
        private float _nextUpdate;
        private bool _failed;

        private struct Edge
        {
            public int A;
            public int B;
            public int First;
            public int Second;
        }

        private FlaggedPlayerOutline(SkinnedMeshRenderer source, Mesh baked, Material material)
        {
            _source = source;
            _baked = baked;
            _triangles = baked.triangles;
            Vector3[] vertices = baked.vertices;
            _edges = BuildEdges(vertices, _triangles);
            _worldVertices = new Vector3[vertices.Length];
            _frontFaces = new bool[_triangles.Length / 3];

            _mesh = new Mesh { name = "FACM AC outline" };
            _mesh.MarkDynamic();
            _root = new GameObject("FACM AC report outline", typeof(MeshFilter), typeof(MeshRenderer));
            _root.SetActive(false);
            _root.GetComponent<MeshFilter>().sharedMesh = _mesh;
            var renderer = _root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.allowOcclusionWhenDynamic = false;
        }

        public static Material? CreateMaterial()
        {
            var shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null || !shader.isSupported)
            {
                return null;
            }

            var material = new Material(shader)
            {
                name = "FACM AC report red outline",
                renderQueue = 5000
            };

            material.SetColor("_Color", Color.white);
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_Cull", (int)CullMode.Off);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_ZTest", (int)CompareFunction.Always);
            return material;
        }

        public static FlaggedPlayerOutline? TryCreate(VRRig rig, Material material)
        {
            Mesh? baked = null;
            try
            {
                var source = MainSkin?.GetValue(rig) as SkinnedMeshRenderer;
                if (source == null)
                {
                    // Use just the main body, not a separate outline on every cosmetic.
                    float largest = 0f;
                    foreach (var candidate in rig.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        if (candidate.sharedMesh == null || !candidate.enabled)
                        {
                            continue;
                        }

                        float size = candidate.bounds.size.sqrMagnitude;
                        if (size > largest)
                        {
                            largest = size;
                            source = candidate;
                        }
                    }
                }

                if (source == null || source.sharedMesh == null ||
                    source.sharedMesh.vertexCount > MaxVertices || source.sharedMesh.vertexCount < 3)
                {
                    return null;
                }

                long indexCount = 0;
                for (int i = 0; i < source.sharedMesh.subMeshCount; i++)
                {
                    indexCount += source.sharedMesh.GetIndexCount(i);
                    if (indexCount > MaxIndices)
                    {
                        return null;
                    }
                }

                baked = new Mesh { name = "FACM baked body" };
                baked.MarkDynamic();
                source.BakeMesh(baked);
                if (baked.vertexCount < 3 || baked.vertexCount > MaxVertices)
                {
                    UnityEngine.Object.Destroy(baked);
                    return null;
                }

                return new FlaggedPlayerOutline(source, baked, material);
            }
            catch (Exception)
            {
                if (baked != null)
                {
                    UnityEngine.Object.Destroy(baked);
                }
                return null;
            }
        }

        private static Edge[] BuildEdges(Vector3[] vertices, int[] triangles)
        {
            var welded = new Dictionary<Vector3, int>();
            var remap = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!welded.TryGetValue(vertices[i], out int id))
                {
                    id = i;
                    welded.Add(vertices[i], id);
                }
                remap[i] = id;
            }

            var edges = new Dictionary<ulong, Edge>();
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int a = remap[triangles[i]];
                int b = remap[triangles[i + 1]];
                int c = remap[triangles[i + 2]];
                AddEdge(a, b, i / 3, edges);
                AddEdge(b, c, i / 3, edges);
                AddEdge(c, a, i / 3, edges);
            }

            var result = new Edge[edges.Count];
            edges.Values.CopyTo(result, 0);
            return result;
        }

        private static void AddEdge(int a, int b, int face, Dictionary<ulong, Edge> edges)
        {
            if (a == b)
            {
                return;
            }

            int low = Math.Min(a, b);
            int high = Math.Max(a, b);
            ulong key = ((ulong)(uint)low << 32) | (uint)high;
            if (edges.TryGetValue(key, out var edge))
            {
                if (edge.Second < 0)
                {
                    edge.Second = face;
                    edges[key] = edge;
                }
            }
            else
            {
                edges.Add(key, new Edge { A = a, B = b, First = face, Second = -1 });
            }
        }

        public void Tick(Camera camera)
        {
            if (_failed || _source == null || !_source.enabled || !_source.gameObject.activeInHierarchy)
            {
                _root.SetActive(false);
                return;
            }

            // Keep the outline moving with the rig between mesh refreshes.
            _root.transform.position = _source.transform.position;
            if (Time.unscaledTime < _nextUpdate)
            {
                return;
            }

            _nextUpdate = Time.unscaledTime + 0.05f;
            try
            {
                _source.BakeMesh(_baked);
                _baked.GetVertices(_localVertices);
                if (_localVertices.Count != _worldVertices.Length)
                {
                    _failed = true;
                    _root.SetActive(false);
                    return;
                }

                Vector3 origin = _root.transform.position;
                Vector3 view = camera.transform.position - origin;
                for (int i = 0; i < _worldVertices.Length; i++)
                {
                    _worldVertices[i] = _source.transform.TransformPoint(_localVertices[i]) - origin;
                }

                for (int i = 0; i < _triangles.Length; i += 3)
                {
                    Vector3 a = _worldVertices[_triangles[i]];
                    Vector3 b = _worldVertices[_triangles[i + 1]];
                    Vector3 c = _worldVertices[_triangles[i + 2]];
                    _frontFaces[i / 3] = Vector3.Dot(Vector3.Cross(b - a, c - a), view - a) > 0f;
                }

                _vertices.Clear();
                _indices.Clear();
                _colors.Clear();
                float width = Mathf.Clamp(view.magnitude * 0.0018f, 0.004f, 0.09f);

                foreach (Edge edge in _edges)
                {
                    bool first = _frontFaces[edge.First];
                    bool second = edge.Second >= 0 && _frontFaces[edge.Second];
                    if (first == second)
                    {
                        continue;
                    }

                    Vector3 a = _worldVertices[edge.A];
                    Vector3 b = _worldVertices[edge.B];
                    Vector3 side = Vector3.Cross(b - a, view - (a + b) * 0.5f).normalized * width;
                    if (side.sqrMagnitude <= 0.00000001f)
                    {
                        continue;
                    }

                    int start = _vertices.Count;
                    _vertices.Add(a - side);
                    _vertices.Add(a + side);
                    _vertices.Add(b + side);
                    _vertices.Add(b - side);
                    for (int i = 0; i < 4; i++)
                    {
                        _colors.Add(new Color32(255, 25, 35, 255));
                    }
                    _indices.Add(start);
                    _indices.Add(start + 1);
                    _indices.Add(start + 2);
                    _indices.Add(start);
                    _indices.Add(start + 2);
                    _indices.Add(start + 3);
                    if (_vertices.Count >= MaxSegments * 4)
                    {
                        break;
                    }
                }

                _mesh.Clear(false);
                _mesh.SetVertices(_vertices);
                _mesh.SetColors(_colors);
                _mesh.SetTriangles(_indices, 0, true);
                _root.SetActive(_vertices.Count > 0);
            }
            catch (Exception)
            {
                // A failed optional visual must not disrupt the game or repeat every frame.
                _failed = true;
                _root.SetActive(false);
            }
        }

        public void Dispose()
        {
            if (_root != null)
            {
                _root.SetActive(false);
                UnityEngine.Object.Destroy(_root);
            }
            UnityEngine.Object.Destroy(_mesh);
            UnityEngine.Object.Destroy(_baked);
        }
    }
}
