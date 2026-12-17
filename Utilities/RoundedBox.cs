using System.Collections.Generic;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    internal static class RoundedBox
    {
        public static Mesh Create(Vector3 size, float radius)
        {
            Vector3 half = size * 0.5f;
            radius = Mathf.Min(radius, Mathf.Min(half.x, Mathf.Min(half.y, half.z)) * 0.9f);
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();

            // Sample all six cube faces, then round their edges in physical units.
            Face(Vector3.right, Vector3.up, Vector3.forward);
            Face(Vector3.left, Vector3.up, Vector3.back);
            Face(Vector3.up, Vector3.forward, Vector3.right);
            Face(Vector3.down, Vector3.forward, Vector3.left);
            Face(Vector3.forward, Vector3.right, Vector3.up);
            Face(Vector3.back, Vector3.left, Vector3.up);

            var mesh = new Mesh { name = "FACM Rounded Primitive" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;

            void Face(Vector3 normal, Vector3 u, Vector3 v)
            {
                float hn = Extent(normal);
                float hu = Extent(u);
                float hv = Extent(v);
                float[] xs = Samples(hu);
                float[] ys = Samples(hv);
                int offset = vertices.Count;
                Vector3 inner = half - Vector3.one * radius;

                for (int y = 0; y < ys.Length; y++)
                {
                    for (int x = 0; x < xs.Length; x++)
                    {
                        Vector3 point = normal * hn + u * xs[x] + v * ys[y];
                        Vector3 center = new Vector3(
                            Mathf.Clamp(point.x, -inner.x, inner.x),
                            Mathf.Clamp(point.y, -inner.y, inner.y),
                            Mathf.Clamp(point.z, -inner.z, inner.z));
                        Vector3 n = (point - center).normalized;
                        Vector3 rounded = center + n * radius;
                        vertices.Add(new Vector3(rounded.x / size.x, rounded.y / size.y, rounded.z / size.z));
                        normals.Add(Vector3.Scale(n, size).normalized);
                        uv.Add(new Vector2((xs[x] / hu + 1f) * 0.5f, (ys[y] / hv + 1f) * 0.5f));
                    }
                }

                for (int y = 0; y < ys.Length - 1; y++)
                {
                    for (int x = 0; x < xs.Length - 1; x++)
                    {
                        int i = offset + y * xs.Length + x;
                        int j = i + xs.Length;
                        triangles.Add(i);
                        triangles.Add(i + 1);
                        triangles.Add(j);
                        triangles.Add(i + 1);
                        triangles.Add(j + 1);
                        triangles.Add(j);
                    }
                }
            }

            float Extent(Vector3 axis)
            {
                return Mathf.Abs(axis.x) * half.x + Mathf.Abs(axis.y) * half.y + Mathf.Abs(axis.z) * half.z;
            }

            float[] Samples(float extent)
            {
                return new[] { -extent, -extent + radius * 0.25f, -extent + radius * 0.5f,
                    -extent + radius * 0.75f, -extent + radius, extent - radius,
                    extent - radius * 0.75f, extent - radius * 0.5f, extent - radius * 0.25f, extent };
            }
        }
    }
}
