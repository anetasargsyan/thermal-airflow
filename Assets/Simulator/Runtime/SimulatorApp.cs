using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Entry point in the Main scene: owns the apartment, its simulation and what is measured from it.</summary>
    [RequireComponent(typeof(ApartmentView), typeof(GridSliceView), typeof(FlowView))]
    public sealed class SimulatorApp : MonoBehaviour
    {
        public static readonly float[] CellSizes = { 0.2f, 0.1f, 0.05f };

        public OrbitCamera orbitCamera;
        public SimulationShaders shaders;
        [Tooltip("Cell size in metres")] public float cellSize = 0.1f;

        SimulationRunner simulation;
        DeviceStatus[] status = Array.Empty<DeviceStatus>();
        bool lossPending, statusPending, readingPending;
        bool running = true;
        float speed = 1, pace;
        double paceTime;
        float paceStart;

        public Apartment Apartment { get; private set; }
        /// <summary>Why the simulation can't run, or null.</summary>
        public string Problem { get; private set; }
        /// <summary>W leaving the indoor air through every surface.</summary>
        public float HeatLoss { get; private set; }
        public Reading Latest { get; private set; }
        public History History { get; private set; } = new();
        /// <summary>A place to measure besides the sensors, such as the one under the pointer.</summary>
        public Vector3? Probe { get; set; }
        public PointReading? ProbeReading { get; private set; }
        /// <summary>Raised when the apartment or its list of sensors changed.</summary>
        public event Action Loaded;

        public bool Running
        {
            get => running;
            set { running = value; if (simulation != null) simulation.Running = value; }
        }

        /// <summary>Simulated seconds wanted per real second. The GPU may not keep up.</summary>
        public float Speed
        {
            get => speed;
            set { speed = value; if (simulation != null) simulation.Speed = value; }
        }

        /// <summary>Inside of all rooms together.</summary>
        public Bounds InnerBounds
        {
            get
            {
                IReadOnlyList<LayoutRoom> layout = GetComponent<ApartmentView>().Layout;
                if (layout == null || layout.Count == 0) return new Bounds(Vector3.one * 1.35f, Vector3.one * 2.7f);
                var bounds = new Bounds(new Vector3(layout[0].Sides[0].Start.x, 0, layout[0].Sides[0].Start.y), Vector3.zero);
                foreach (LayoutRoom room in layout)
                    foreach (LayoutSide side in room.Sides)
                        bounds.Encapsulate(new Vector3(side.Start.x, room.Source.ceilingHeight, side.Start.y));
                return bounds;
            }
        }

        public DeviceStatus? Device(int index) => index < status.Length ? status[index] : null;

        public string Status
        {
            get
            {
                if (simulation == null) return "";
                FieldStats stats = simulation.Stats;
                string failed = simulation.Failed ? "The simulation became unstable and stopped.\n" : "";
                return $"{failed}Simulated {HistoryGraph.Clock(simulation.Time)}, running at {pace:F1}× real time\n" +
                       $"Step {simulation.LastStep * 1000:F0} ms, {simulation.StepsLastFrame} per frame, {1 / Mathf.Max(1e-4f, Time.smoothDeltaTime):F0} fps\n" +
                       $"{simulation.Buffers.Grid.AirCells:N0} air cells, error {stats.RmsDivergence:E1} 1/s\n" +
                       $"Air {stats.MinTemperature:F1} to {stats.MaxTemperature:F1} °C, fastest {stats.MaxSpeed:F2} m/s";
            }
        }

        void Start() => Load(SampleApartment.Create());

        public void Load(Apartment source)
        {
            Apartment = source;
            var view = GetComponent<ApartmentView>();
            view.Show(source);
            Renderer[] renderers = view.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            orbitCamera.Frame(bounds);
            Debug.Log($"[Simulator] {source.name}: " + string.Join(", ",
                view.Layout.Select(r => $"{r.Source.name} {r.FloorArea:F1} m²")));
            Restart();
            Loaded?.Invoke();
        }

        public void SetCellSize(float size)
        {
            cellSize = size;
            Restart();
        }

        /// <summary>Starts again from the starting temperature with the current settings.</summary>
        public void Restart()
        {
            var slice = GetComponent<GridSliceView>();
            var flow = GetComponent<FlowView>();
            slice.Show(null);
            flow.Show(null);
            simulation?.Dispose();
            simulation = null;
            status = Array.Empty<DeviceStatus>();
            Problem = null;
            Latest = null;
            ProbeReading = null;
            History = new History();
            (paceTime, paceStart, pace) = (0, Time.unscaledTime, 0);
            try
            {
                float started = Time.realtimeSinceStartup;
                var grid = new VoxelGrid(GetComponent<ApartmentView>().Layout, Apartment.furniture, cellSize, Apartment.airConditioners);
                simulation = new SimulationRunner(shaders, grid, Apartment) { Running = running, Speed = speed };
                simulation.Stepped += flow.Advance;
                slice.Show(simulation.Buffers);
                flow.Show(simulation.Buffers);
                Debug.Log($"[Simulator] Grid {grid.Size.x} × {grid.Size.y} × {grid.Size.z} at {cellSize * 100:F0} cm, " +
                          $"{grid.AirCells} air cells, {grid.Faces.Count} surface faces, " +
                          $"{(long)grid.Count * GridBuffers.BytesPerCell / 1e6:F1} MB, {(Time.realtimeSinceStartup - started) * 1000:F0} ms");
            }
            catch (Exception e) when (e is InvalidOperationException or LayoutException)
            {
                Problem = e.Message;
            }
        }

        public void ApplySettings() => simulation?.ApplySettings();

        public void AddSensor(Vector3 position)
        {
            int number = 1;
            while (Apartment.sensors.Any(s => s.name == $"Sensor {number}")) number++;
            Apartment.sensors.Add(new Sensor { name = $"Sensor {number}", position = position });
            SensorsChanged();
        }

        public void RemoveSensor(Sensor sensor)
        {
            Apartment.sensors.Remove(sensor);
            SensorsChanged();
        }

        void SensorsChanged()
        {
            // Lines in the history belong to a position in the list, so they start again with it.
            History = new History();
            Latest = null;
            Loaded?.Invoke();
        }

        /// <summary>Runs ahead without waiting for frames, for previews in the Editor.</summary>
        public void Simulate(float seconds)
        {
            double end = simulation.Time + seconds;
            while (simulation.Time < end && !simulation.Failed) simulation.Advance();
        }

        void Update()
        {
            if (simulation == null) return;
            SimulationRunner current = simulation;
            simulation.Update(Time.unscaledDeltaTime);
            if (simulation.Stats.Air > 0) GetComponent<GridSliceView>().ordinary = simulation.Stats.MeanTemperature;
            if (Time.unscaledTime > paceStart + 1)
            {
                pace = (float)(simulation.Time - paceTime) / (Time.unscaledTime - paceStart);
                (paceTime, paceStart) = (simulation.Time, Time.unscaledTime);
            }

            // Answers arrive a few frames later. By then a restart may have replaced the simulation.
            if (!statusPending && Time.frameCount % 10 == 0)
            {
                statusPending = true;
                simulation.Devices.RequestStatus(result =>
                {
                    statusPending = false;
                    if (result != null && simulation == current) status = result;
                });
            }
            if (!lossPending && Time.frameCount % 30 == 0)
            {
                lossPending = true;
                simulation.Walls.RequestLosses(losses =>
                {
                    lossPending = false;
                    if (losses != null && simulation == current) HeatLoss = losses.Sum();
                });
            }
            if (!readingPending && Time.frameCount % 6 == 0) Measure(current);
        }

        void Measure(SimulationRunner current)
        {
            readingPending = true;
            List<Vector3> places = Apartment.sensors.Select(s => s.position).ToList();
            int sensors = places.Count;
            if (Probe is { } probe) places.Add(probe);
            History history = History;
            current.Measurements.Request(places, current.Time, reading =>
            {
                readingPending = false;
                if (reading == null || simulation != current || history != History) return;
                ProbeReading = reading.Points.Length > sensors ? reading.Points[sensors] : null;
                Latest = reading;
                history.Add(reading.Time, reading.Rooms.Select(r => r.Mean)
                    .Concat(reading.Points.Take(sensors).Select(p => p.Valid ? p.Temperature : float.NaN)).ToArray());
            });
        }

        void OnDestroy() => simulation?.Dispose();
    }
}
