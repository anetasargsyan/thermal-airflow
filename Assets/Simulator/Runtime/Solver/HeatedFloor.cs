using System;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// Pipes or a heating mat in a rectangle of floor. The heat goes into the floor's own layers at the bottom of the
    /// screed, so it warms up slowly and part of the heat leaves downward.
    /// </summary>
    [Serializable]
    public sealed class HeatedFloor
    {
        public const float Smallest = 0.3f;

        public string name = "Heated floor";
        public bool on = true;
        /// <summary>Lowest corner and size in metres, as x and z.</summary>
        public Vector2 position, size = new(2, 1.5f);
        public float wattsPerSquareMetre = 100;
        /// <summary>°C at the thermostat, averaged 1.2 m above the corners, because warm air rises above the middle.</summary>
        public float target = 21;
        /// <summary>°C the surface may reach. 29 °C is the usual comfort limit where people stay, as in EN 1264.</summary>
        public float hottest = 29;
        /// <summary>Starts as warm as after hours of heating, if the room is colder than the target. Otherwise it starts cold.</summary>
        public bool warmAtStart = true;

        public Rect Area
        {
            get => new(position, size);
            set => (position, size) = (value.position, value.size);
        }

        public bool Covers(Vector3 p) => p.x >= position.x && p.z >= position.y && p.x < position.x + size.x && p.z < position.y + size.y;

        /// <summary>The air 1.2 m above a corner, or higher if something stands there.</summary>
        public static int SensorCell(VoxelGrid grid, Vector2 corner, int otherwise)
        {
            for (float height = 1.2f; ; height += grid.CellSize)
            {
                Vector3Int c = grid.WorldToCell(new Vector3(corner.x, height, corner.y));
                if (!grid.Contains(c)) return otherwise;
                int index = grid.Index(c.x, c.y, c.z);
                if (grid.Kind(index) == CellKind.Air) return index;
            }
        }
    }

    /// <summary>What a heated floor is doing right now.</summary>
    public struct HeatedFloorStatus
    {
        /// <summary>W of heating, W reaching the air above, and J of heating since the start.</summary>
        public float Power, IntoAir;
        public double Delivered;
    }
}
