using System;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Entry point in the Main scene.</summary>
    [RequireComponent(typeof(ApartmentView), typeof(GridSliceView))]
    public sealed class SimulatorApp : MonoBehaviour
    {
        static readonly float[] CellSizes = { 0.2f, 0.1f, 0.05f };

        public OrbitCamera orbitCamera;
        public ComputeShader airflow, temperature, walls;
        [Tooltip("Cell size in metres")] public float cellSize = 0.1f;

        static readonly Rect Panel = new(12, 12, 250, 345);

        Apartment apartment;
        SimulationRunner simulation;
        string problem;
        float heatLoss;
        bool lossPending;

        void Start() => Load(SampleApartment.Create());

        public void Load(Apartment source)
        {
            apartment = source;
            var view = GetComponent<ApartmentView>();
            view.Show(apartment);
            Renderer[] renderers = view.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            orbitCamera.Frame(bounds);
            Debug.Log($"[Simulator] {apartment.name}: " + string.Join(", ",
                view.Layout.Select(r => $"{r.Source.name} {r.FloorArea:F1} m²")));
            RebuildGrid();
        }

        void RebuildGrid()
        {
            var slice = GetComponent<GridSliceView>();
            slice.Show(null);
            simulation?.Dispose();
            simulation = null;
            problem = null;
            try
            {
                float started = Time.realtimeSinceStartup;
                var grid = new VoxelGrid(GetComponent<ApartmentView>().Layout, apartment.furniture, cellSize);
                simulation = new SimulationRunner(airflow, temperature, walls, grid, apartment);
                slice.Show(simulation.Buffers);
                Debug.Log($"[Simulator] Grid {grid.Size.x} × {grid.Size.y} × {grid.Size.z} at {cellSize * 100:F0} cm, " +
                          $"{grid.AirCells} air cells, {grid.Faces.Count} surface faces, " +
                          $"{(long)grid.Count * GridBuffers.BytesPerCell / 1e6:F1} MB, {(Time.realtimeSinceStartup - started) * 1000:F0} ms");
            }
            catch (Exception e) when (e is InvalidOperationException or LayoutException)
            {
                problem = e.Message;
            }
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
            simulation.Update(Time.unscaledDeltaTime);
            if (lossPending || Time.frameCount % 30 != 0) return;
            lossPending = true;
            simulation.Walls.RequestLosses(losses =>
            {
                lossPending = false;
                if (losses != null) heatLoss = losses.Sum();
            });
        }

        void OnDestroy() => simulation?.Dispose();

        void OnGUI()
        {
            float scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(Panel, GUI.skin.box);
            var slice = GetComponent<GridSliceView>();
            slice.shape = (GridShape)GUILayout.Toolbar((int)slice.shape, new[] { "Hide", "Slice", "All voxels" });
            if (slice.shape == GridShape.All)
            {
                GUILayout.Label($"Cube size {slice.cubeSize * 100:F0}%");
                slice.cubeSize = GUILayout.HorizontalSlider(slice.cubeSize, 0.1f, 1f);
                GUILayout.Label($"Opacity {slice.opacity * 100:F0}%");
                slice.opacity = GUILayout.HorizontalSlider(slice.opacity, 0.02f, 0.95f);
                if (slice.mode == SliceMode.Temperature)
                {
                    GUILayout.Label(slice.hideDegrees < 0.05f ? "Every voxel shown" : $"Hide within {slice.hideDegrees:F1} °C of average");
                    slice.hideDegrees = GUILayout.HorizontalSlider(slice.hideDegrees, 0, 5);
                }
                else if (slice.mode == SliceMode.Speed)
                {
                    GUILayout.Label(slice.hideSpeed < 0.01f ? "Every voxel shown" : $"Hide below {slice.hideSpeed:F2} m/s");
                    slice.hideSpeed = GUILayout.HorizontalSlider(slice.hideSpeed, 0, 1);
                }
            }
            else
            {
                GUILayout.Label($"Slice height {slice.height:F2} m");
                slice.height = GUILayout.HorizontalSlider(slice.height, 0.05f, 2.65f);
            }
            GUILayout.BeginHorizontal();
            foreach (float size in CellSizes)
            {
                bool selected = Mathf.Approximately(size, cellSize);
                if (GUILayout.Toggle(selected, $"{size * 100:F0} cm", GUI.skin.button) && !selected)
                {
                    cellSize = size;
                    RebuildGrid();
                }
            }
            GUILayout.EndHorizontal();
            slice.mode = (SliceMode)GUILayout.Toolbar((int)slice.mode, new[] { "Rooms", "Speed", "Heat" });
            GUILayout.Label(slice.mode == SliceMode.Speed ? $"Blue 0 to yellow {slice.fastest:F0} m/s"
                : slice.mode == SliceMode.Temperature ? $"Blue {slice.coldest:F0} to red {slice.warmest:F0} °C" : "One colour per room");
            if (simulation != null)
            {
                simulation.Running = GUILayout.Toggle(simulation.Running, " Run");
                FieldStats stats = simulation.Stats;
                if (stats.Air > 0) slice.ordinary = stats.MeanTemperature;
                GUILayout.Label($"Time {simulation.Time:F0} s, step {simulation.LastStep * 1000:F0} ms, {1 / Time.smoothDeltaTime:F0} fps\n" +
                                $"Fastest air {stats.MaxSpeed:F2} m/s\n" +
                                $"Air {stats.MinTemperature:F1} to {stats.MaxTemperature:F1} °C, mean {stats.MeanTemperature:F2} °C\nHeat into walls and windows {heatLoss:F0} W\nVolume error {stats.RmsDivergence:E1} 1/s");
                if (simulation.Failed) GUILayout.Label("The simulation became unstable and stopped.");
            }
            if (problem != null) GUILayout.Label(problem);
            GUILayout.EndArea();
            bool overPanel = Panel.Contains(Event.current.mousePosition);
            if (Event.current.type == EventType.Repaint) orbitCamera.pointerOverPanel = overPanel;
        }
    }
}
