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
        [Tooltip("Cell size in metres")] public float cellSize = 0.1f;

        Apartment apartment;
        GridBuffers buffers;
        string problem;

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
            buffers?.Dispose();
            buffers = null;
            problem = null;
            try
            {
                float started = Time.realtimeSinceStartup;
                var grid = new VoxelGrid(GetComponent<ApartmentView>().Layout, apartment.furniture, cellSize);
                buffers = new GridBuffers(grid, 20f);
                slice.Show(buffers);
                Debug.Log($"[Simulator] Grid {grid.Size.x} × {grid.Size.y} × {grid.Size.z} at {cellSize * 100:F0} cm, " +
                          $"{grid.AirCells} air cells, {grid.Faces.Count} surface faces, " +
                          $"{(long)grid.Count * GridBuffers.BytesPerCell / 1e6:F1} MB, {(Time.realtimeSinceStartup - started) * 1000:F0} ms");
            }
            catch (Exception e) when (e is InvalidOperationException or LayoutException)
            {
                problem = e.Message;
            }
        }

        void OnDestroy() => buffers?.Dispose();

        void OnGUI()
        {
            float scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect(12, 12, 230, 130), GUI.skin.box);
            var slice = GetComponent<GridSliceView>();
            slice.enabled = GUILayout.Toggle(slice.enabled, " Show simulation grid");
            GUILayout.Label($"Slice height {slice.height:F2} m");
            slice.height = GUILayout.HorizontalSlider(slice.height, 0.05f, 2.65f);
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
            if (problem != null) GUILayout.Label(problem);
            GUILayout.EndArea();
            bool overPanel = new Rect(12, 12, 230, 130).Contains(Event.current.mousePosition);
            if (Event.current.type == EventType.Repaint) orbitCamera.pointerOverPanel = overPanel;
        }
    }
}
