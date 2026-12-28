using System;
using UnityEngine;

namespace ThermalAirflow
{
    [Serializable]
    public struct SimulationShaders
    {
        public ComputeShader airflow, temperature, walls, devices, measure;
    }

    /// <summary>
    /// Runs the solver at its own pace. Simulated time is counted in solver steps, never taken from the clock, and the
    /// number of steps per frame follows the frame rate so the browser stays responsive.
    /// </summary>
    public sealed class SimulationRunner : IDisposable
    {
        const float TargetFrame = 1f / 30f;

        readonly AirflowSolver solver;
        readonly TemperatureSolver temperature;
        readonly WallSolver walls;
        readonly DeviceSolver devices;
        readonly Apartment apartment;
        readonly Measurements measurements;
        readonly GridBuffers buffers;
        bool statsPending;
        float budget = 1, owed;

        public bool Running = true;
        /// <summary>Simulated seconds wanted per real second.</summary>
        public float Speed = 1;
        /// <summary>Simulated time to stop at exactly, for fair comparisons.</summary>
        public double StopAt = double.PositiveInfinity;
        public bool Stopped => Time >= StopAt - 1e-6;
        public double Time { get; private set; }
        public float LastStep { get; private set; }
        public int StepsLastFrame { get; private set; }
        public FieldStats Stats { get; private set; }
        /// <summary>Set when the numbers stopped making sense. The simulation pauses instead of showing nonsense.</summary>
        public bool Failed { get; private set; }

        public SimulationRunner(SimulationShaders shaders, VoxelGrid grid, Apartment apartment)
        {
            this.apartment = apartment;
            float start = apartment.startTemperature, outdoors = apartment.outdoorTemperature;
            float reference = grid.OpenToOutside ? outdoors : start;
            buffers = new GridBuffers(grid, start, outdoors, TemperatureSolver.Expansion(reference) * (start - reference));
            devices = new DeviceSolver(shaders.devices, buffers, apartment);
            solver = new AirflowSolver(shaders.airflow, buffers, devices.Faces());
            temperature = new TemperatureSolver(shaders.temperature, buffers, reference)
                { AirChangesPerHour = apartment.airChangesPerHour, Outdoors = outdoors };
            walls = new WallSolver(shaders.walls, buffers, apartment);
            measurements = new Measurements(shaders.measure, buffers, apartment.rooms.Count);
        }

        /// <summary>Takes changed device settings and surrounding temperatures without starting over.</summary>
        public void ApplySettings()
        {
            devices.ApplySettings();
            solver.SetFaces(devices.Faces());
            walls.SetTemperatures(apartment);
            temperature.AirChangesPerHour = apartment.airChangesPerHour;
        }

        void Step(float dt)
        {
            devices.Step(dt);
            temperature.MoveHeat(dt);
            walls.Step(dt);
            solver.Step(dt, temperature.LiftWarmAir);
            LastStep = dt;
            Time += dt;
            Stepped?.Invoke(dt);
        }

        public GridBuffers Buffers => buffers;
        public WallSolver Walls => walls;
        public DeviceSolver Devices => devices;
        public Measurements Measurements => measurements;
        /// <summary>Raised after every solver step with its length in seconds.</summary>
        public event Action<float> Stepped;

        public void Update(float frameTime)
        {
            StepsLastFrame = 0;
            if (!Running || Failed || Stopped) return;
            // Additive increase, multiplicative decrease: settles just below what the GPU can keep up with.
            budget = frameTime > TargetFrame * 1.2f ? Mathf.Max(1, budget * 0.8f) : Mathf.Min(40, budget + 0.25f);
            owed = Mathf.Min(owed + Speed * Mathf.Min(frameTime, 0.1f), Speed * 0.25f);
            while (owed > 0 && !Stopped && StepsLastFrame < Mathf.FloorToInt(budget))
            {
                // Statistics arrive a few frames late, so leave room for air that has sped up since.
                Step((float)Math.Min(solver.TimeStep(Stats.MaxOutflow * 1.25f), StopAt - Time));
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
        public void Advance(float longest = float.MaxValue)
        {
            ReadStats();
            Step(Mathf.Min(longest, solver.TimeStep(Stats.MaxOutflow)));
        }

        public FieldStats ReadStats()
        {
            Stats = solver.ReadStats();
            Failed = Stats.Invalid > 0;
            return Stats;
        }

        public float MaxDeviceSpeed => solver.MaxDeviceSpeed;
        /// <summary>Red and black pass pairs of the pressure solve in each step.</summary>
        public int PressureIterations { get => solver.Iterations; set => solver.Iterations = value; }

        public void Dispose()
        {
            solver.Dispose();
            devices.Dispose();
            walls.Dispose();
            measurements.Dispose();
            buffers.Dispose();
        }
    }
}
