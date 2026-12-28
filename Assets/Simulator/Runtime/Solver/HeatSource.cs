using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// A radiator or heater. All its heat goes into the free air inside a box; heat it radiates straight to walls and
    /// people is not modelled separately. Negative power cools.
    /// </summary>
    [Serializable]
    public sealed class HeatSource
    {
        public string name = "Heater";
        public bool on = true;
        /// <summary>Lowest corner and size in metres.</summary>
        public Vector3 position, size = new(0.4f, 0.4f, 0.4f);
        public float watts = 1000;
        public bool thermostat;
        /// <summary>°C at the thermostat, which hangs at <see cref="sensor"/>.</summary>
        public float target = 21;
        public Vector3 sensor;
        /// <summary>
        /// °C of the water in a radiator, midway between flow and return. Its watts are then the rated output for water
        /// 50 °C warmer than the room, as in EN 442. 0 for an electric heater.
        /// </summary>
        public float water;
        /// <summary>Seconds it takes to warm up or cool down.</summary>
        public float response;

        public List<int> FreeCells(VoxelGrid grid)
        {
            var cells = new List<int>();
            Vector3Int low = grid.WorldToCell(position), high = grid.WorldToCell(position + size);
            for (int z = low.z; z <= high.z; z++)
            for (int y = low.y; y <= high.y; y++)
            for (int x = low.x; x <= high.x; x++)
            {
                if (!grid.Contains(new Vector3Int(x, y, z))) continue;
                Vector3 offset = grid.Centre(x, y, z) - position;
                bool inside = offset.x >= 0 && offset.y >= 0 && offset.z >= 0 &&
                              offset.x < size.x && offset.y < size.y && offset.z < size.z;
                int index = grid.Index(x, y, z);
                if (inside && grid.Kind(index) == CellKind.Air) cells.Add(index);
            }
            if (cells.Count > 0) return cells;
            // Thinner than a cell: use the cell its centre falls in.
            Vector3Int centre = grid.WorldToCell(position + size / 2);
            if (!IsAir(grid, centre)) throw new LayoutException($"{name} has no free air inside it.");
            cells.Add(grid.Index(centre.x, centre.y, centre.z));
            return cells;
        }

        public int SensorCell(VoxelGrid grid)
        {
            Vector3Int c = grid.WorldToCell(sensor);
            if (!IsAir(grid, c)) throw new LayoutException($"The thermostat of {name} is not in free air.");
            return grid.Index(c.x, c.y, c.z);
        }

        static bool IsAir(VoxelGrid grid, Vector3Int c) =>
            grid.Contains(c) && grid.Kind(grid.Index(c.x, c.y, c.z)) == CellKind.Air;
    }
}
