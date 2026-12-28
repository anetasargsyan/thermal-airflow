using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// Fits a window or door model to another size. Frames and sashes get longer but not thicker, and handles, hinges
    /// and locks keep their shape.
    /// </summary>
    public static class OpeningFit
    {
        /// <summary>Metres of profile kept along each edge, and either side of the middle of a two-sash window.</summary>
        const float Edge = 0.12f, Mullion = 0.09f;

        /// <summary>The model must stand unposed at the origin of its frame. New meshes are added to the list.</summary>
        public static void Fit(Transform model, Transform frame, OpeningType type, float width, float height, List<Mesh> made)
        {
            if (Mathf.Approximately(width, type.Width) && Mathf.Approximately(height, type.Height)) return;
            (float[] from, float[] to) x = Knots(type.Width, width, type.Sashes == 2), y = Knots(type.Height, height, false);
            Vector3 Map(Vector3 p) => new(Along(p.x, x.from, x.to), Along(p.y, y.from, y.to), p.z);

            // Everything is read in frame space before anything moves, because the parts sit below moving pivots.
            Transform[] parts = model.GetComponentsInChildren<Transform>().Where(t => t != model).ToArray();
            var pivots = parts.Select(t => frame.InverseTransformPoint(t.position)).ToArray();
            var points = new Vector3[parts.Length][];
            var handles = new Dictionary<Transform, Bounds>();
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].TryGetComponent(out MeshFilter filter)) continue;
                Matrix4x4 matrix = frame.worldToLocalMatrix * parts[i].localToWorldMatrix;
                points[i] = filter.sharedMesh.vertices.Select(v => matrix.MultiplyPoint3x4(v)).ToArray();
                if (!IsHandle(parts[i])) continue;
                Bounds bounds = Around(points[i]);
                if (handles.TryGetValue(parts[i].parent, out Bounds other)) bounds.Encapsulate(other);
                handles[parts[i].parent] = bounds;
            }

            for (int i = 0; i < parts.Length; i++)
            {
                Transform part = parts[i];
                Vector3 pivot = Map(pivots[i]);
                if (points[i] != null)
                {
                    bool handle = IsHandle(part), rigid = handle || part.name.Contains("Hinge");
                    if (rigid)
                    {
                        Vector3 centre = handle ? handles[part.parent].center : Around(points[i]).center;
                        Vector3 move = Map(centre) - centre;
                        // Door handles stay at hand height unless the door is too low for that.
                        if (handle && type.Kind == OpeningKind.Door) move.y = Mathf.Min(0, height - 0.6f - centre.y);
                        for (int v = 0; v < points[i].Length; v++) points[i][v] += move;
                    }
                    else for (int v = 0; v < points[i].Length; v++) points[i][v] = Map(points[i][v]);
                }
                part.position = frame.TransformPoint(pivot);
            }
            for (int i = 0; i < parts.Length; i++)
            {
                if (points[i] == null) continue;
                var filter = parts[i].GetComponent<MeshFilter>();
                Matrix4x4 matrix = parts[i].worldToLocalMatrix * frame.localToWorldMatrix;
                Mesh mesh = Object.Instantiate(filter.sharedMesh);
                mesh.vertices = points[i].Select(p => matrix.MultiplyPoint3x4(p)).ToArray();
                mesh.RecalculateBounds();
                filter.sharedMesh = mesh;
                made.Add(mesh);
            }
        }

        static bool IsHandle(Transform part) => part.name.Contains("Handle") || part.name.Contains("Lock_") || part.name.Contains("Lens");

        static Bounds Around(Vector3[] points)
        {
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 p in points) bounds.Encapsulate(p);
            return bounds;
        }

        /// <summary>Places along the old and new length that belong together. Between them, everything stretches evenly.</summary>
        static (float[], float[]) Knots(float old, float size, bool middle)
        {
            float edge = Mathf.Min(Edge, size * (middle ? 0.2f : 0.3f)), centre = Mathf.Min(Mullion, size * 0.15f);
            return middle
                ? (new[] { 0, Edge, old / 2 - Mullion, old / 2 + Mullion, old - Edge, old },
                    new[] { 0, edge, size / 2 - centre, size / 2 + centre, size - edge, size })
                : (new[] { 0, Edge, old - Edge, old }, new[] { 0, edge, size - edge, size });
        }

        static float Along(float value, float[] from, float[] to)
        {
            int i = 0;
            while (i < from.Length - 2 && value > from[i + 1]) i++;
            return to[i] + (value - from[i]) / (from[i + 1] - from[i]) * (to[i + 1] - to[i]);
        }
    }
}
