using System.Collections.Generic;
using System.Linq;

namespace ThermalAirflow
{
    /// <summary>A wall type cut into a fixed number of nodes, from the room to the far side.</summary>
    public sealed class WallModel
    {
        public const int Nodes = 8;

        /// <summary>m²K/W between neighbouring nodes. The first and last include the surface resistances.</summary>
        public readonly float[] Resistance = new float[Nodes + 1];
        /// <summary>J/m²K stored at each node.</summary>
        public readonly float[] Capacity = new float[Nodes];
        /// <summary>The lowest node of the layer next to the room, where floor heating lies.</summary>
        public readonly int HeatedNode;

        public WallModel(WallType wall)
        {
            WallLayer[] layers = wall.Layers.Reverse().ToArray();
            // Every layer gets a node. The rest go where heat needs longest to cross one node's share.
            int[] share = layers.Select(_ => 1).ToArray();
            for (int spare = Nodes - layers.Length; spare > 0; spare--)
            {
                int slowest = 0;
                float worst = 0;
                for (int i = 0; i < layers.Length; i++)
                {
                    ThermalMaterial m = layers[i].Material;
                    float size = layers[i].Thickness / share[i];
                    float time = size * size * m.Density * m.SpecificHeat / m.Conductivity;
                    if (time > worst) (worst, slowest) = (time, i);
                }
                share[slowest]++;
            }

            HeatedNode = share[0] - 1;
            int node = 0;
            float carried = wall.NearSurface;
            for (int i = 0; i < layers.Length; i++)
            {
                float half = layers[i].Resistance / share[i] / 2;
                for (int k = 0; k < share[i]; k++, node++)
                {
                    Resistance[node] = carried + half;
                    Capacity[node] = layers[i].Thickness / share[i] * layers[i].Material.Density * layers[i].Material.SpecificHeat;
                    carried = half;
                }
            }
            Resistance[Nodes] = carried + wall.FarSurface;
        }

        /// <summary>Node temperatures once a wall between two steady temperatures has settled, with W/m² of floor heating.</summary>
        public IEnumerable<float> Steady(float near, float far, float heating = 0)
        {
            float total = Resistance.Sum(), passed = 0, above = Resistance.Take(HeatedNode + 1).Sum();
            for (int i = 0; i < Nodes; i++)
            {
                passed += Resistance[i];
                float warmer = heating * System.Math.Min(passed, above) * (total - System.Math.Max(passed, above)) / total;
                yield return near + (far - near) * passed / total + warmer;
            }
        }
    }
}
