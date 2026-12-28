using System.Collections.Generic;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Generated geometry whose textures repeat every 2 m, so bricks keep their real size on any piece.</summary>
    public static class ApartmentMeshes
    {
        const float TextureSize = 2f;

        /// <summary>
        /// A box in side space: x along the side, y up, z out of the room. Texture position follows the distance
        /// along the side and the height above the floor, so the pattern runs on into neighbouring pieces.
        /// </summary>
        public static Mesh WallBox(float along, float bottom, float width, float height, float thickness)
        {
            float x0 = along, x1 = along + width, y0 = bottom, y1 = bottom + height, z1 = thickness;
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            // Corners go clockwise as seen from outside the box, which is Unity's front face.
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, System.Func<Vector3, Vector2> uv)
            {
                int start = vertices.Count;
                foreach (Vector3 v in new[] { a, b, c, d })
                {
                    vertices.Add(v);
                    uvs.Add(uv(v) / TextureSize);
                }
                triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }

            Vector2 Front(Vector3 v) => new(v.x, v.y);
            Vector2 End(Vector3 v) => new(v.z, v.y);
            Vector2 Flat(Vector3 v) => new(v.x, v.z);
            Face(new(x0, y0, 0), new(x0, y1, 0), new(x1, y1, 0), new(x1, y0, 0), Front);
            Face(new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), new(x0, y0, z1), Front);
            Face(new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, 0), new(x0, y0, 0), End);
            Face(new(x1, y0, 0), new(x1, y1, 0), new(x1, y1, z1), new(x1, y0, z1), End);
            Face(new(x0, y1, 0), new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, 0), Flat);
            Face(new(x0, y0, z1), new(x0, y0, 0), new(x1, y0, 0), new(x1, y0, z1), Flat);
            return Finish(vertices, uvs, triangles);
        }

        /// <summary>Fills a clockwise outline at the given height, facing up for a floor or down for a ceiling.</summary>
        public static Mesh Slab(IReadOnlyList<Vector2> outline, float height, bool faceUp)
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            foreach (Vector2 p in outline)
            {
                vertices.Add(new Vector3(p.x, height, p.y));
                uvs.Add(p / TextureSize);
            }
            List<int> triangles = Triangulate(outline);
            if (!faceUp) triangles.Reverse();
            return Finish(vertices, uvs, triangles);
        }

        static Mesh Finish(List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        /// <summary>Ear clipping, which is enough for room outlines with a handful of corners.</summary>
        static List<int> Triangulate(IReadOnlyList<Vector2> points)
        {
            var left = new List<int>();
            for (int i = 0; i < points.Count; i++) left.Add(i);
            var triangles = new List<int>();
            while (left.Count > 2)
            {
                bool clipped = false;
                for (int i = 0; i < left.Count && !clipped; i++)
                {
                    int ia = left[(i + left.Count - 1) % left.Count], ib = left[i], ic = left[(i + 1) % left.Count];
                    Vector2 a = points[ia], b = points[ib], c = points[ic];
                    float turn = Cross(a, b, c);
                    if (turn > 1e-6f) continue;
                    bool ear = true;
                    foreach (int j in left)
                    {
                        if (j == ia || j == ib || j == ic) continue;
                        Vector2 p = points[j];
                        if (Cross(a, b, p) <= 0 && Cross(b, c, p) <= 0 && Cross(c, a, p) <= 0) { ear = false; break; }
                    }
                    if (!ear) continue;
                    if (turn < -1e-6f) triangles.AddRange(new[] { ia, ib, ic });
                    left.RemoveAt(i);
                    clipped = true;
                }
                if (!clipped) break;
            }
            return triangles;
        }
    }
}
