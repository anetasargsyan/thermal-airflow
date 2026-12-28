using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// Runs the solver at its own pace. Simulated time is counted in solver steps, never taken from the clock, and the
    /// number of steps per frame follows the frame rate so the browser stays responsive.
    /// </summary>
    public sealed class SimulationRunner : IDisposable
    {
        const float TargetFrame = 1f / 30f;

        readonly AirflowSolver solver;
        readonly GridBuffers buffers;
        bool statsPending;
        float budget = 1, owed;

        public bool Running = true;
        /// <summary>Simulated seconds wanted per real second.</summary>
        public float Speed = 1;
        public double Time { get; private set; }
        public float LastStep { get; private set; }
        public int StepsLastFrame { get; private set; }
        public FieldStats Stats { get; private set; }
        /// <summary>Set when the numbers stopped making sense. The simulation pauses instead of showing nonsense.</summary>
        public bool Failed { get; private set; }

        public SimulationRunner(ComputeShader shader, VoxelGrid grid, Apartment apartment, float temperature)
        {
            var faces = new List<FixedFace>();
            foreach (Fan fan in apartment.fans) fan.AddFaces(grid, faces);
            buffers = new GridBuffers(grid, temperature);
            solver = new AirflowSolver(shader, buffers, faces);
        }

        public GridBuffers Buffers => buffers;

        public void Update(float frameTime)
        {
            StepsLastFrame = 0;
            if (!Running || Failed) return;
            // Additive increase, multiplicative decrease: settles just below what the GPU can keep up with.
            budget = frameTime > TargetFrame * 1.2f ? Mathf.Max(1, budget * 0.8f) : Mathf.Min(40, budget + 0.25f);
            owed = Mathf.Min(owed + Speed * Mathf.Min(frameTime, 0.1f), Speed * 0.25f);
            while (owed > 0 && StepsLastFrame < Mathf.FloorToInt(budget))
            {
                // Statistics arrive a few frames late, so leave room for air that has sped up since.
                LastStep = solver.TimeStep(Stats.MaxOutflow * 1.25f);
                solver.Step(LastStep);
                Time += LastStep;
                owed -= LastStep;
                StepsLastFrame++;
            }
            if (statsPending || StepsLastFrame == 0) return;
            statsPending = true;
            solver.RequestStats(stats =>
            {
                statsPending = false;
                if (stats is not { } s) return;
                Stats = s;
                Failed = s.Invalid > 0;
            });
        }

        /// <summary>One step with up-to-date statistics. Waits for the GPU, so not for browsers.</summary>
        public void Advance()
        {
            Stats = solver.ReadStats();
            Failed = Stats.Invalid > 0;
            LastStep = solver.TimeStep(Stats.MaxOutflow);
            solver.Step(LastStep);
            Time += LastStep;
        }

        public void Dispose()
        {
            solver.Dispose();
            buffers.Dispose();
        }
    }
}
