using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    public enum DeviceMode { Off, Heat, Cool }

    /// <summary>
    /// A split unit on a wall. It takes room air in through its top and blows the same volume out at the bottom front,
    /// so it never adds air to the room, and the heat it moves is limited by its capacity.
    /// </summary>
    [Serializable]
    public sealed class AirConditioner
    {
        public string name = "Air conditioner";
        /// <summary>Centre of the back, against the wall, in metres.</summary>
        public Vector3 position = new(1, 2.2f, 0);
        /// <summary>Away from the wall. Snaps to the nearest horizontal grid axis.</summary>
        public Vector3 direction = Vector3.forward;
        public float width = 0.8f, height = 0.3f, depth = 0.2f;
        public DeviceMode mode = DeviceMode.Cool;
        /// <summary>°C at the intake, where real units measure it too.</summary>
        public float target = 24;
        /// <summary>W at the rating points: 35 °C outdoors for cooling, 7 °C for heating.</summary>
        public float coolingCapacity = 2500, heatingCapacity = 3200;
        /// <summary>Share of capacity gained per °C of warmer outdoor air. 0 until the maker's data is known.</summary>
        public float coolingPerDegree, heatingPerDegree;
        /// <summary>m³/h.</summary>
        public float flow = 550;
        /// <summary>Angle of the outgoing air below horizontal, in degrees.</summary>
        public float louver = 30;
        /// <summary>Seconds the unit takes to change its power.</summary>
        public float response = 20;

        /// <summary>Metres. Sets how fast the air leaves, whatever the voxel size.</summary>
        const float OutletHeight = 0.1f;
        public const float WattsPerBtuPerHour = 0.293071f;

        public float Capacity(float outdoors) => mode switch
        {
            DeviceMode.Heat => heatingCapacity * Mathf.Max(0, 1 + heatingPerDegree * (outdoors - 7)),
            DeviceMode.Cool => coolingCapacity * Mathf.Max(0, 1 + coolingPerDegree * (outdoors - 35)),
            _ => 0
        };

        int Axis => Mathf.Abs(direction.x) > Mathf.Abs(direction.z) ? 0 : 2;
        bool Forward => direction[Axis] > 0;

        /// <summary>The cells the unit fills, always at least one each way and touching the wall.</summary>
        public BoundsInt Cells(VoxelGrid grid)
        {
            int axis = Axis;
            Vector3 size = Vector3.zero;
            size[axis] = depth;
            size[2 - axis] = width;
            size.y = height;
            var low = new Vector3Int();
            var count = new Vector3Int();
            for (int i = 0; i < 3; i++)
            {
                count[i] = Mathf.Max(1, Mathf.RoundToInt(size[i] / grid.CellSize));
                float start = i == axis ? position[i] : position[i] - size[i] / 2;
                low[i] = Mathf.RoundToInt((start - grid.Origin[i]) / grid.CellSize);
            }
            if (!Forward) low[axis] -= count[axis];
            return new BoundsInt(low, count);
        }

        /// <summary>Adds the faces air crosses, and lists the air cells it is drawn from and the unit's outlet cells.</summary>
        public void AddFaces(VoxelGrid grid, List<FixedFace> faces, List<int> intake, List<int> outlet)
        {
            BoundsInt box = Cells(grid);
            int axis = Axis, across = 2 - axis;
            int front = Forward ? box.max[axis] - 1 : box.min[axis];
            var ahead = new List<int>();
            bool IsAir(Vector3Int c) => grid.Contains(c) && grid.Kind(grid.Index(c.x, c.y, c.z)) == CellKind.Air;

            for (int x = box.xMin; x < box.xMax; x++)
            for (int z = box.zMin; z < box.zMax; z++)
            {
                var above = new Vector3Int(x, box.yMax, z);
                if (IsAir(above)) intake.Add(grid.Index(above.x, above.y, above.z));
            }
            // The outlet takes up the lower front edge, as many cells high and deep as the real one is.
            int rows = Mathf.Clamp(Mathf.RoundToInt(OutletHeight / grid.CellSize), 1, Mathf.Min(box.size.y, box.size[axis]));
            int inward = Forward ? -1 : 1;
            var under = new List<int>();
            for (int i = box.min[across]; i < box.max[across]; i++)
            {
                Vector3Int At(int up, int back) => new(0, box.yMin + up, 0) { [axis] = front + back * inward, [across] = i };
                if (Enumerable.Range(0, rows).Any(k => !IsAir(At(k, -1)) || !IsAir(At(-1, k)))) continue;
                int Index(Vector3Int c) => grid.Index(c.x, c.y, c.z);
                for (int up = 0; up < rows; up++)
                {
                    ahead.Add(Index(At(up, Forward ? -1 : 0)));
                    under.Add(Index(At(0, up)));
                    for (int back = 0; back < rows; back++) outlet.Add(Index(At(up, back)));
                }
            }
            if (intake.Count == 0 || outlet.Count == 0) throw new LayoutException($"{name} needs free air above, below and in front of it.");

            float area = grid.CellSize * grid.CellSize, total = flow / 3600f;
            foreach (int cell in intake) faces.Add(new FixedFace { Cell = cell, Axis = 1, Speed = -total / (intake.Count * area) });
            // Splitting the flow between the front and the underside sends the jet off at the louver's angle.
            float angle = Mathf.Clamp(louver, 0, 90) * Mathf.Deg2Rad;
            float down = Mathf.Sin(angle) / (Mathf.Sin(angle) + Mathf.Cos(angle));
            float speed = total / (ahead.Count * area), missing = Mathf.Max(0, rows * grid.CellSize / OutletHeight - 1);
            void Blow(int cell, int along, float v) => faces.Add(new FixedFace
                { Cell = cell, Axis = along, Speed = v, Push = v * v * missing / grid.CellSize });
            foreach (int cell in ahead) Blow(cell, axis, speed * (1 - down) * (Forward ? 1 : -1));
            foreach (int cell in under) Blow(cell, 1, -speed * down);
        }
    }
}
