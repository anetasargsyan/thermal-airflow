using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>A cell face where a device sets the air speed. Speed is positive towards +x, +y or +z.</summary>
    public struct FixedFace
    {
        public int Cell, Axis;
        public float Speed;
        /// <summary>
        /// m/s² given to the air just past the face, in the direction it blows. Makes up for a cell wider than the real
        /// outlet, which would let the same volume leave too gently.
        /// </summary>
        public float Push;
    }

    /// <summary>
    /// A disc that drives air straight through itself. The same volume enters behind as leaves in front, so it never adds
    /// air to a room. The direction snaps to the nearest grid axis.
    /// </summary>
    [Serializable]
    public sealed class Fan
    {
        public string name = "Fan";
        public bool on = true;
        public Vector3 position = new(1, 1, 1);
        public Vector3 direction = Vector3.forward;
        public float radius = 0.2f;
        /// <summary>m³/h.</summary>
        public float flow = 1500;

        public void AddFaces(VoxelGrid grid, List<FixedFace> faces)
        {
            int axis = 0;
            for (int i = 1; i < 3; i++) if (Mathf.Abs(direction[i]) > Mathf.Abs(direction[axis])) axis = i;
            Vector3 local = (position - grid.Origin) / grid.CellSize;
            int plane = Mathf.RoundToInt(local[axis]);
            float reach = radius / grid.CellSize;
            int span = Mathf.CeilToInt(reach) + 1;
            var found = new List<int>();
            Vector3Int nearest = Vector3Int.FloorToInt(local);
            nearest[axis] = plane;
            for (int a = -span; a <= span; a++)
            for (int b = -span; b <= span; b++)
            {
                Vector3Int c = nearest;
                c[(axis + 1) % 3] += a;
                c[(axis + 2) % 3] += b;
                Vector3 offset = c + Vector3.one * 0.5f - local;
                offset[axis] = 0;
                if (offset.magnitude > reach && !(a == 0 && b == 0)) continue;
                if (grid.Contains(c) && grid.IsOpen(c.x, c.y, c.z, axis * 2)) found.Add(grid.Index(c.x, c.y, c.z));
            }
            if (found.Count == 0) throw new LayoutException($"{name} has no free air around it.");
            float speed = flow / 3600f / (found.Count * grid.CellSize * grid.CellSize) * Mathf.Sign(direction[axis]);
            foreach (int cell in found) faces.Add(new FixedFace { Cell = cell, Axis = axis, Speed = speed });
        }
    }
}
