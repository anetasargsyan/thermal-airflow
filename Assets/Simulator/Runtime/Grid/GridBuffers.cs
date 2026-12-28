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

        public GridBuffers(VoxelGrid grid, float temperature)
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
            Reset(temperature);
        }

        public void Reset(float temperature)
        {
            var state = new Vector4[Grid.Count];
            Array.Fill(state, new Vector4(0, 0, 0, temperature));
            State.SetData(state);
            StateNext.SetData(state);
            Scratch.SetData(state);
            var zero = new float[Grid.Count];
            Pressure.SetData(zero);
            Divergence.SetData(zero);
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
