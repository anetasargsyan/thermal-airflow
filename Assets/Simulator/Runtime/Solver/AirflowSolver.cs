using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    /// <summary>Whole-grid numbers, matching Stats in Airflow.compute.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FieldStats
    {
        public float MaxOutflow, MaxDivergence, SumDivergence2, SumSpeed2, MaxSpeed;
        public float SumTemperature, MinTemperature, MaxTemperature, Air, Invalid;

        public float RmsDivergence => Air > 0 ? Mathf.Sqrt(SumDivergence2 / Air) : 0;
        public float MeanTemperature => Air > 0 ? SumTemperature / Air : 0;

        public static FieldStats Combine(IEnumerable<FieldStats> parts)
        {
            var t = new FieldStats { MinTemperature = 1e9f, MaxTemperature = -1e9f };
            double temperature = 0;
            foreach (FieldStats p in parts)
            {
                t.MaxOutflow = Mathf.Max(t.MaxOutflow, p.MaxOutflow);
                t.MaxDivergence = Mathf.Max(t.MaxDivergence, p.MaxDivergence);
                t.SumDivergence2 += p.SumDivergence2;
                t.SumSpeed2 += p.SumSpeed2;
                t.MaxSpeed = Mathf.Max(t.MaxSpeed, p.MaxSpeed);
                temperature += p.SumTemperature;
                t.MinTemperature = Mathf.Min(t.MinTemperature, p.MinTemperature);
                t.MaxTemperature = Mathf.Max(t.MaxTemperature, p.MaxTemperature);
                t.Air += p.Air;
                t.Invalid += p.Invalid;
            }
            t.SumTemperature = (float)temperature;
            return t;
        }
    }

    /// <summary>Moves air: advection, turbulence and wall drag, device faces, then a pressure solve that keeps the volume of air constant.</summary>
    public sealed class AirflowSolver : IDisposable
    {
        const int ReduceGroup = 64;

        readonly ComputeShader shader;
        readonly GridBuffers buffers;
        readonly ComputeBuffer statsFirst, statsSecond;
        ComputeBuffer fixedFaces;
        int fixedCount;
        readonly int forward, correct, viscosity, friction, applyFixed, divergence, pressure, project, reduceFields, reduceStats;
        readonly int statsCount;

        /// <summary>Red and black pass pairs per step. The previous pressure is the starting point, so few are enough.</summary>
        public int Iterations = 30;
        public float MaxDeviceSpeed { get; private set; }

        public AirflowSolver(ComputeShader shader, GridBuffers buffers, IReadOnlyList<FixedFace> faces)
        {
            this.shader = shader;
            this.buffers = buffers;
            forward = shader.FindKernel("AdvectForward");
            correct = shader.FindKernel("AdvectCorrect");
            viscosity = shader.FindKernel("ComputeViscosity");
            friction = shader.FindKernel("ApplyFriction");
            applyFixed = shader.FindKernel("ApplyFixedFaces");
            divergence = shader.FindKernel("ComputeDivergence");
            pressure = shader.FindKernel("SolvePressure");
            project = shader.FindKernel("Project");
            reduceFields = shader.FindKernel("ReduceFields");
            reduceStats = shader.FindKernel("ReduceStats");

            SetFaces(faces);
            int stride = Marshal.SizeOf<FieldStats>();
            int first = (buffers.Grid.Count + ReduceGroup - 1) / ReduceGroup;
            statsCount = (first + ReduceGroup - 1) / ReduceGroup;
            statsFirst = new ComputeBuffer(first, stride);
            statsSecond = new ComputeBuffer(statsCount, stride);
        }

        /// <summary>Replaces the faces where fans and air conditioners set the speed.</summary>
        public void SetFaces(IReadOnlyList<FixedFace> faces)
        {
            fixedCount = faces.Count;
            fixedFaces?.Release();
            MaxDeviceSpeed = 0;
            fixedFaces = new ComputeBuffer(Mathf.Max(1, fixedCount), 16);
            var cells = (uint[])buffers.Grid.Cells.Clone();
            var data = new uint[Mathf.Max(1, fixedCount) * 4];
            for (int i = 0; i < fixedCount; i++)
            {
                FixedFace face = faces[i];
                cells[face.Cell] = VoxelGrid.WithFixedFace(cells[face.Cell], face.Axis);
                data[i * 4] = (uint)face.Cell;
                data[i * 4 + 1] = (uint)face.Axis;
                data[i * 4 + 2] = BitConverter.ToUInt32(BitConverter.GetBytes(face.Speed), 0);
                data[i * 4 + 3] = BitConverter.ToUInt32(BitConverter.GetBytes(face.Push), 0);
                MaxDeviceSpeed = Mathf.Max(MaxDeviceSpeed, Mathf.Abs(face.Speed));
            }
            fixedFaces.SetData(data);
            buffers.Cells.SetData(cells);
        }

        /// <summary>
        /// Advances by dt seconds. Extra forces run between moving the air and solving the pressure. Air must not
        /// cross more than one cell in a step; see <see cref="TimeStep"/>.
        /// </summary>
        public void Step(float dt, Action<float> forces = null)
        {
            buffers.SetGrid(shader);
            shader.SetFloat("_DeltaTime", dt);

            shader.SetBuffer(forward, "_Cells", buffers.Cells);
            shader.SetBuffer(forward, "_State", buffers.State);
            shader.SetBuffer(forward, "_StateOut", buffers.Scratch);
            Dispatch(forward);

            shader.SetBuffer(correct, "_Cells", buffers.Cells);
            shader.SetBuffer(correct, "_State", buffers.State);
            shader.SetBuffer(correct, "_Forward", buffers.Scratch);
            shader.SetBuffer(correct, "_StateOut", buffers.StateNext);
            Dispatch(correct);
            buffers.SwapState();

            shader.SetBuffer(viscosity, "_Cells", buffers.Cells);
            shader.SetBuffer(viscosity, "_State", buffers.State);
            shader.SetBuffer(viscosity, "_ViscosityOut", buffers.Viscosity);
            Dispatch(viscosity);
            shader.SetBuffer(friction, "_Cells", buffers.Cells);
            shader.SetBuffer(friction, "_State", buffers.State);
            shader.SetBuffer(friction, "_Viscosity", buffers.Viscosity);
            shader.SetBuffer(friction, "_StateOut", buffers.StateNext);
            Dispatch(friction);
            buffers.SwapState();

            forces?.Invoke(dt);
            if (fixedCount > 0)
            {
                shader.SetInt("_FixedFaceCount", fixedCount);
                shader.SetBuffer(applyFixed, "_Cells", buffers.Cells);
                shader.SetBuffer(applyFixed, "_FixedFaces", fixedFaces);
                shader.SetBuffer(applyFixed, "_StateInPlace", buffers.State);
                shader.Dispatch(applyFixed, 1, 1, 1);
            }
            SolvePressure();
        }

        void SolvePressure()
        {
            Vector3Int size = buffers.Grid.Size;
            shader.SetBuffer(divergence, "_Cells", buffers.Cells);
            shader.SetBuffer(divergence, "_State", buffers.State);
            shader.SetBuffer(divergence, "_DivergenceOut", buffers.Divergence);
            Dispatch(divergence);

            // The best factor for a box depends on its longest side; a little lower is safer for odd shapes.
            int longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            float relaxation = Mathf.Min(1.9f, 2f / (1f + Mathf.Sin(Mathf.PI / longest)));
            shader.SetBuffer(pressure, "_Cells", buffers.Cells);
            shader.SetBuffer(pressure, "_Divergence", buffers.Divergence);
            shader.SetBuffer(pressure, "_Pressure", buffers.Pressure);
            for (int i = 0; i < Iterations * 2; i++)
            {
                // The last pairs use no over-relaxation, which smooths out what it leaves behind.
                shader.SetFloat("_Relaxation", i >= Iterations * 2 - 4 ? 1f : relaxation);
                shader.SetInt("_Colour", i & 1);
                shader.Dispatch(pressure, Groups((size.x + 1) / 2), Groups(size.y), Groups(size.z));
            }

            shader.SetBuffer(project, "_Cells", buffers.Cells);
            shader.SetBuffer(project, "_State", buffers.State);
            shader.SetBuffer(project, "_PressureIn", buffers.Pressure);
            shader.SetBuffer(project, "_StateOut", buffers.StateNext);
            Dispatch(project);
            buffers.SwapState();
        }

        static int Groups(int cells) => (cells + 3) / 4;

        void Dispatch(int kernel)
        {
            Vector3Int size = buffers.Grid.Size;
            shader.Dispatch(kernel, Groups(size.x), Groups(size.y), Groups(size.z));
        }

        /// <summary>Largest safe step for the given outflow speed, so that no cell empties completely within it.</summary>
        public float TimeStep(float maxOutflow, float longest = 0.1f)
        {
            float speed = Mathf.Max(maxOutflow, MaxDeviceSpeed);
            return speed > 0 ? Mathf.Min(longest, 0.6f * buffers.Grid.CellSize / speed) : longest;
        }

        void DispatchStats()
        {
            buffers.SetGrid(shader);
            int count = buffers.Grid.Count, first = statsFirst.count;
            shader.SetInt("_Count", count);
            shader.SetBuffer(reduceFields, "_Cells", buffers.Cells);
            shader.SetBuffer(reduceFields, "_State", buffers.State);
            shader.SetBuffer(reduceFields, "_StatsOut", statsFirst);
            shader.Dispatch(reduceFields, (first + 63) / 64, 1, 1);
            shader.SetInt("_Count", first);
            shader.SetBuffer(reduceStats, "_StatsIn", statsFirst);
            shader.SetBuffer(reduceStats, "_StatsOut", statsSecond);
            shader.Dispatch(reduceStats, (statsCount + 63) / 64, 1, 1);
        }

        /// <summary>Reads statistics without stalling. The callback gets null if the read failed.</summary>
        public void RequestStats(Action<FieldStats?> done)
        {
            DispatchStats();
            AsyncGPUReadback.Request(statsSecond, r =>
                done(r.hasError ? null : FieldStats.Combine(r.GetData<FieldStats>().ToArray())));
        }

        /// <summary>Waits for the GPU. For tests in the Editor; browsers don't support it.</summary>
        public FieldStats ReadStats()
        {
            DispatchStats();
            var parts = new FieldStats[statsCount];
            statsSecond.GetData(parts);
            return FieldStats.Combine(parts);
        }

        public void Dispose()
        {
            fixedFaces.Release();
            statsFirst.Release();
            statsSecond.Release();
        }
    }
}
