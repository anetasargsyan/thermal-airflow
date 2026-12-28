using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    public static class Air
    {
        /// <summary>kg/m³ and J/kgK near room temperature.</summary>
        public const float Density = 1.2f, SpecificHeat = 1005f;
        public const float HeatCapacity = Density * SpecificHeat;
        public const float Gravity = 9.81f;
        public const float Kelvin = 273.15f;
    }

    /// <summary>Heat released evenly into the free air inside a box. Negative power cools.</summary>
    [Serializable]
    public sealed class HeatSource
    {
        public string name = "Heat source";
        /// <summary>Lowest corner and size in metres.</summary>
        public Vector3 position, size = new(0.4f, 0.4f, 0.4f);
        public float watts = 1000;

        public void AddCells(VoxelGrid grid, IDictionary<int, float> heating)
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
            if (cells.Count == 0) throw new LayoutException($"{name} has no free air inside it.");
            float volume = cells.Count * grid.CellSize * grid.CellSize * grid.CellSize;
            foreach (int cell in cells)
            {
                heating.TryGetValue(cell, out float present);
                heating[cell] = present + watts / (volume * Air.HeatCapacity);
            }
        }
    }

    /// <summary>Moves heat with the air, adds heat sources and makes warm air rise (Boussinesq approximation).</summary>
    public sealed class TemperatureSolver : IDisposable
    {
        readonly ComputeShader shader;
        readonly GridBuffers buffers;
        readonly ComputeBuffer heated;
        readonly int heatedCount, transport, addHeat, buoyancy;
        readonly float reference;

        public float AirChangesPerHour, Outdoors;

        /// <param name="reference">
        /// Temperature of air that neither rises nor sinks, in °C. With a window open this has to be the outdoor
        /// temperature, because the pressure outside is the zero that indoor pressure is measured from.
        /// </param>
        public TemperatureSolver(ComputeShader shader, GridBuffers buffers, IDictionary<int, float> heating, float reference)
        {
            this.shader = shader;
            this.buffers = buffers;
            this.reference = reference;
            transport = shader.FindKernel("Transport");
            addHeat = shader.FindKernel("AddHeat");
            buoyancy = shader.FindKernel("Buoyancy");
            heatedCount = heating.Count;
            heated = new ComputeBuffer(Mathf.Max(1, heatedCount), 8);
            heated.SetData(heating.Count == 0
                ? new uint[2]
                : heating.SelectMany(h => new[] { (uint)h.Key, BitConverter.ToUInt32(BitConverter.GetBytes(h.Value), 0) }).ToArray());
        }

        public static float Expansion(float reference) => Air.Gravity / (reference + Air.Kelvin);

        /// <summary>Call before the air moves, while its volume still balances.</summary>
        public void MoveHeat(float dt)
        {
            Prepare(dt);
            shader.SetFloat("_LeakRate", AirChangesPerHour / 3600f);
            shader.SetFloat("_Outdoors", Outdoors);
            shader.SetBuffer(transport, "_Cells", buffers.Cells);
            shader.SetBuffer(transport, "_State", buffers.State);
            shader.SetBuffer(transport, "_Viscosity", buffers.Viscosity);
            shader.SetBuffer(transport, "_StateOut", buffers.StateNext);
            Dispatch(transport);
            buffers.SwapState();
            if (heatedCount == 0) return;
            shader.SetInt("_HeatedCellCount", heatedCount);
            shader.SetBuffer(addHeat, "_HeatedCells", heated);
            shader.SetBuffer(addHeat, "_StateInPlace", buffers.State);
            shader.Dispatch(addHeat, (heatedCount + 63) / 64, 1, 1);
        }

        /// <summary>Call between moving the air and solving the pressure.</summary>
        public void LiftWarmAir(float dt)
        {
            Prepare(dt);
            shader.SetFloat("_Expansion", Expansion(reference));
            shader.SetFloat("_Reference", reference);
            shader.SetBuffer(buoyancy, "_Cells", buffers.Cells);
            shader.SetBuffer(buoyancy, "_State", buffers.State);
            shader.SetBuffer(buoyancy, "_StateOut", buffers.StateNext);
            Dispatch(buoyancy);
            buffers.SwapState();
        }

        void Prepare(float dt)
        {
            buffers.SetGrid(shader);
            shader.SetFloat("_DeltaTime", dt);
        }

        void Dispatch(int kernel)
        {
            Vector3Int size = buffers.Grid.Size;
            shader.Dispatch(kernel, (size.x + 3) / 4, (size.y + 3) / 4, (size.z + 3) / 4);
        }

        public void Dispose() => heated.Release();
    }
}
