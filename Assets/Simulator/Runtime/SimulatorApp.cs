using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    public enum AppMode { Simulate, Edit, Compare }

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
        AppMode mode;
        bool finishing;
        string remembered = "";
        float nextRemember;

        public EditSession Session { get; private set; }
        public ScenarioStore Store { get; } = new();
        public Comparison Comparison { get; private set; }
        ComparisonCase RunningCase => Comparison is { Finished: false } ? Comparison.Cases[Comparison.Current] : null;
        /// <summary>What is on screen: the apartment being edited, or the case being compared.</summary>
        public Apartment Apartment => RunningCase?.Apartment ?? Session?.Apartment;
        public IReadOnlyList<LayoutRoom> Layout => GetComponent<ApartmentView>().Layout;
        public double SimulatedTime => simulation?.Time ?? 0;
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
        public event Action ComparisonChanged;
        /// <summary>Raised when an opened file changed the view, so the controls can follow.</summary>
        public event Action ViewChanged;

        public AppMode Mode
        {
            get => mode;
            set
            {
                if (mode == value) return;
                StopComparison();
                mode = value;
                if (mode == AppMode.Edit) StopSimulation();
                else if (simulation == null) Restart();
                Remember();
            }
        }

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

        HeatedFloorStatus[] floors = Array.Empty<HeatedFloorStatus>();
        public HeatedFloorStatus? HeatedFloor(int index) => index < floors.Length ? floors[index] : null;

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

        void Start()
        {
            ScenarioFile last = LastOpen();
            Load(last?.apartment ?? SampleApartment.Create());
            if (last != null) UseView(last.view);
        }

        ScenarioFile LastOpen()
        {
            string json = Store.Current;
            if (json == "") return null;
            try
            {
                ScenarioFile file = ScenarioFile.Read(json);
                cellSize = file.cellSize;
                return file;
            }
            catch (LayoutException e)
            {
                Debug.LogWarning($"[Simulator] The last apartment can't be opened: {e.Message}");
                return null;
            }
        }

        /// <summary>Keeps the apartment for the next visit.</summary>
        void Remember()
        {
            nextRemember = Time.unscaledTime + 2;
            if (!Application.isPlaying) return;
            string json = Write(false);
            if (json == remembered) return;
            Store.Current = remembered = json;
        }

        ViewSettings View => ViewSettings.From(GetComponent<GridSliceView>(), GetComponent<FlowView>(), orbitCamera, speed);

        /// <summary>The open apartment with its devices, voxel size and view.</summary>
        public ScenarioFile File => new() { apartment = Session.Apartment, cellSize = cellSize, view = View };
        public string Write(bool readable) => JsonUtility.ToJson(File, readable);

        /// <summary>Opens a made-up apartment instead of a saved one. Returns the name the old one was kept under, or null.</summary>
        public string Begin(Apartment apartment)
        {
            string kept = Store.Keep(File);
            Session.Replace(apartment);
            FrameCamera();
            return kept;
        }

        /// <summary>
        /// Opens a saved apartment the way it was left. It can be undone. Returns the name the old one was kept under, or null.
        /// </summary>
        public string Open(ScenarioFile file)
        {
            string kept = Store.Keep(File);
            cellSize = file.cellSize;
            Session.Replace(file.apartment);
            if (file.view.known) UseView(file.view);
            else FrameCamera();
            ViewChanged?.Invoke();
            Remember();
            return kept;
        }

        void UseView(ViewSettings view)
        {
            if (!view.known) return;
            view.Apply(GetComponent<GridSliceView>(), GetComponent<FlowView>(), orbitCamera);
            Speed = view.speed;
            ViewChanged?.Invoke();
        }

        public void Load(Apartment source)
        {
            Session = new EditSession(source);
            Session.Changed += Edited;
            ShowApartment();
            FrameCamera();
            Debug.Log($"[Simulator] {source.name}: " + string.Join(", ", Layout.Select(r => $"{r.Source.name} {r.FloorArea:F1} m²")));
        }

        void Edited()
        {
            Remember();
            ShowApartment();
        }

        /// <summary>Builds the visible apartment and, unless it is being edited, its simulation.</summary>
        void ShowApartment()
        {
            GetComponent<ApartmentView>().Show(Apartment);
            if (mode == AppMode.Edit) StopSimulation();
            else Restart();
            Loaded?.Invoke();
        }

        public void FrameCamera()
        {
            Renderer[] renderers = GetComponent<ApartmentView>().GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            orbitCamera.Frame(bounds);
        }

        // ---- Comparing ----

        public void Compare(Comparison comparison)
        {
            Comparison = comparison;
            StartCase();
        }

        public void StopComparison()
        {
            if (Comparison is not { Finished: false }) return;
            Comparison.Stop();
            StartCase();
        }

        void StartCase()
        {
            finishing = false;
            ShowApartment();
            if (RunningCase is { } next)
            {
                if (simulation == null) next.Problem = Problem;
                else
                {
                    simulation.StopAt = Comparison.Seconds;
                    simulation.Running = true;
                    simulation.Speed = 1000;
                }
            }
            ComparisonChanged?.Invoke();
        }

        void WatchCase()
        {
            ComparisonCase item = RunningCase;
            if (item == null || finishing) return;
            if (simulation == null || simulation.Failed)
            {
                item.Problem ??= "Became unstable";
                Comparison.Next();
                StartCase();
                return;
            }
            if (!simulation.Stopped) return;
            finishing = true;
            SimulationRunner current = simulation;
            var result = new ComparisonResult { Time = current.Time, RoomNames = item.Apartment.rooms.Select(r => r.name).ToArray() };
            int waiting = 3;
            void Done(bool worked)
            {
                if (simulation != current) return;
                if (!worked) item.Problem = "Couldn't read the results";
                if (--waiting > 0) return;
                if (item.Problem == null) item.Result = result;
                Comparison.Next();
                StartCase();
            }
            current.Measurements.Request(new List<Vector3>(), current.Time, r => { result.Rooms = r?.Rooms; Done(r != null); });
            current.Devices.RequestStatus(r => { if (r != null) result.Delivered += r.Sum(d => (double)d.Delivered); Done(r != null); });
            current.Walls.RequestLosses((r, heated) =>
            {
                if (r != null) (result.HeatLoss, result.Delivered) = (Lost(r, heated), result.Delivered + heated.Sum(f => f.Delivered));
                Done(r != null);
            });
        }

        /// <summary>What leaves the air, without the heat that heated floors give it.</summary>
        static float Lost(float[] surfaces, HeatedFloorStatus[] heated) => surfaces.Sum() + heated.Sum(f => f.IntoAir);

        public void SetCellSize(float size)
        {
            StopComparison();
            cellSize = size;
            Restart();
            Remember();
        }

        /// <summary>The user's restart. It ends a comparison, whose cases need their own stopping time.</summary>
        public void StartOver()
        {
            StopComparison();
            Restart();
        }

        void StopSimulation()
        {
            GetComponent<GridSliceView>().Show(null);
            GetComponent<FlowView>().Show(null);
            simulation?.Dispose();
            simulation = null;
            status = Array.Empty<DeviceStatus>();
            floors = Array.Empty<HeatedFloorStatus>();
            Problem = null;
            Latest = null;
            ProbeReading = null;
            History = new History();
            HeatLoss = 0;
            (paceTime, paceStart, pace) = (0, Time.unscaledTime, 0);
        }

        /// <summary>Starts again from the starting temperature with the current settings.</summary>
        public void Restart()
        {
            StopSimulation();
            var slice = GetComponent<GridSliceView>();
            var flow = GetComponent<FlowView>();
            try
            {
                float started = Time.realtimeSinceStartup;
                CheckSize();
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
                StopSimulation();
                Problem = e.Message;
            }
        }

        /// <summary>Browsers limit one buffer to 128 MB, and a cell's speeds and temperature take 16 bytes.</summary>
        void CheckSize()
        {
            const double most = 5_000_000;
            Vector3 size = InnerBounds.size + new Vector3(1.2f, 0, 1.2f);
            if ((double)size.x * size.y * size.z / Math.Pow(cellSize, 3) > most)
                throw new LayoutException($"This apartment is too large for {cellSize * 100:F0} cm voxels. Choose larger ones.");
        }

        public void ApplySettings() => simulation?.ApplySettings();

        public void AddSensor(Vector3 position)
        {
            int number = 1;
            while (Apartment.sensors.Any(s => s.name == $"Sensor {number}")) number++;
            Session.Apartment.sensors.Add(new Sensor { name = $"Sensor {number}", position = position });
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
            Remember();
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
            // Sliders and the camera change all the time, so they are kept every few seconds instead of at once.
            if (Session != null && Time.unscaledTime > nextRemember) Remember();
            WatchCase();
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
                simulation.Walls.RequestLosses((losses, heated) =>
                {
                    lossPending = false;
                    if (losses != null && simulation == current) (HeatLoss, floors) = (Lost(losses, heated), heated);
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
