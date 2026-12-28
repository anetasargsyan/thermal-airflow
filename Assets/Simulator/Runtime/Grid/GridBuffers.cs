using System;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// The simulation fields on the GPU. State holds the air speed through each cell's lower x, y and z faces
    /// in m/s, and the cell's temperature in °C as the fourth value.
    /// </summary>
    public sealed class GridBuffers : IDisposable
    {
        const int StateStride = 16;
        public const int BytesPerCell = 4 + 3 * StateStride + 3 * 4;

        public readonly VoxelGrid Grid;
        public readonly ComputeBuffer Cells;
        public readonly ComputeBuffer Divergence;
        public ComputeBuffer State { get; private set; }
        public ComputeBuffer StateNext { get; private set; }
        public ComputeBuffer Scratch { get; private set; }
        public readonly ComputeBuffer Pressure;
        /// <summary>m²/s, including turbulence the grid can't resolve.</summary>
        public readonly ComputeBuffer Viscosity;

        /// <summary>Explains why a grid is too large for this device, or returns null if it fits.</summary>
        public static string Problem(long cells)
        {
            long largest = cells * StateStride;
            return largest <= SystemInfo.maxGraphicsBufferSize
                ? null
                : $"This grid needs a {largest >> 20} MB buffer, but this device allows {SystemInfo.maxGraphicsBufferSize >> 20} MB. Use larger cells.";
        }

        /// <param name="lift">Upward push on air at the starting temperature in m/s², balanced by pressure from the start.</param>
        public GridBuffers(VoxelGrid grid, float temperature, float outdoors, float lift = 0)
        {
            string problem = Problem(grid.Count);
            if (problem != null) throw new InvalidOperationException(problem);
            Grid = grid;
            Cells = new ComputeBuffer(grid.Count, 4);
            Cells.SetData(grid.Cells);
            Divergence = new ComputeBuffer(grid.Count, 4);
            State = new ComputeBuffer(grid.Count, StateStride);
            StateNext = new ComputeBuffer(grid.Count, StateStride);
            Scratch = new ComputeBuffer(grid.Count, StateStride);
            Pressure = new ComputeBuffer(grid.Count, 4);
            Viscosity = new ComputeBuffer(grid.Count, 4);
            Reset(temperature, outdoors, lift);
        }

        void Reset(float temperature, float outdoors, float lift)
        {
            var state = new Vector4[Grid.Count];
            var pressure = new float[Grid.Count];
            for (int i = 0; i < state.Length; i++)
            {
                bool outside = Grid.Kind(i) == CellKind.Outside;
                state[i].w = outside ? outdoors : temperature;
                if (!outside) pressure[i] = lift * (i / Grid.Size.x % Grid.Size.y + 0.5f);
            }
            State.SetData(state);
            StateNext.SetData(state);
            Scratch.SetData(state);
            Pressure.SetData(pressure);
            var zero = new float[Grid.Count];
            Viscosity.SetData(zero);
            Divergence.SetData(zero);
        }

        public void SetGrid(ComputeShader target)
        {
            target.SetVector("_GridSize", new Vector4(Grid.Size.x, Grid.Size.y, Grid.Size.z));
            target.SetFloat("_CellSize", Grid.CellSize);
        }

        public void SwapState() => (State, StateNext) = (StateNext, State);

        public void Dispose()
        {
            Cells.Release();
            Divergence.Release();
            State.Release();
            StateNext.Release();
            Scratch.Release();
            Pressure.Release();
            Viscosity.Release();
        }
    }
}
