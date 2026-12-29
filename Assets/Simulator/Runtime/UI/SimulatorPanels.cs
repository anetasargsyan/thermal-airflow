using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace ThermalAirflow
{
    /// <summary>All panels on screen. Reads from the app and changes it through its public members.</summary>
    [RequireComponent(typeof(UIDocument), typeof(SimulatorApp))]
    public sealed class SimulatorPanels : MonoBehaviour
    {
        static readonly float[] Speeds = { 1, 2, 5, 20 };

        public StyleSheet style;
        public Shader highlight;

        SimulatorApp app;
        GridSliceView view;
        FlowView flow;
        EditPanel edit;
        ComparePanel compare;
        VisualElement leftPanel, simulatePanel, bottomPanel;
        VisualElement root, slicePanel, voxelPanel, hideDegrees, hideSpeed, devices, rooms, tags, legend, ticks;
        Label status, problem, probeTag, airNote;
        HistoryGraph graph;
        readonly List<(Label value, Func<string> read)> live = new();
        readonly List<Label> sensorTags = new();
        readonly List<Label[]> rows = new();
        bool placing;
        float nextRefresh;

        void OnEnable()
        {
            app = GetComponent<SimulatorApp>();
            view = GetComponent<GridSliceView>();
            flow = GetComponent<FlowView>();
            root = GetComponent<UIDocument>().rootVisualElement;
            root.Clear();
            root.styleSheets.Add(style);
            root.AddToClassList("root");
            root.pickingMode = PickingMode.Ignore;
            tags = root.Put(new VisualElement { pickingMode = PickingMode.Ignore });
            tags.StretchToParentSize();
            probeTag = tags.Text("", "tag");
            probeTag.Show(false);
            BuildLeft();
            devices = root.Put(new ScrollView(), "panel", "right");
            BuildBottom();
            app.Loaded += Rebuild;
            app.ViewChanged += BuildSimulate;
            if (app.Apartment != null) Rebuild();
        }

        void OnDisable()
        {
            app.Loaded -= Rebuild;
            app.ViewChanged -= BuildSimulate;
            edit?.Dispose();
            compare?.Dispose();
        }

        void SetMode(AppMode mode)
        {
            app.Mode = mode;
            bool simulating = mode == AppMode.Simulate;
            simulatePanel.Show(mode != AppMode.Edit);
            devices.Show(simulating);
            bottomPanel.Show(simulating);
            edit.Show(mode == AppMode.Edit);
            compare.Show(mode == AppMode.Compare);
        }

        void BuildLeft()
        {
            leftPanel = root.Put(new VisualElement(), "panel", "left");
            Action<int> mark = leftPanel.Choice(new[] { "Simulate", "Edit", "Compare" }, 0, i => SetMode((AppMode)i));
            VisualElement start = leftPanel.Put(new VisualElement(), "group");
            start.Put(new Button(() =>
            {
                mark((int)AppMode.Edit);
                SetMode(AppMode.Edit);
                edit.Begin(SampleApartment.Empty());
                edit.ShowPlan(true);
            }) { text = "Start new", focusable = false }, "choice");
            start.Put(new Button(BrowserFiles.ShowGuide) { text = "?", tooltip = "How to use the simulator", focusable = false }, "choice", "help");
            simulatePanel = leftPanel.Put(new VisualElement());
            BuildSimulate();
        }

        /// <summary>Also runs when a file was opened, because it brings its own view.</summary>
        void BuildSimulate()
        {
            VisualElement left = simulatePanel;
            left.Clear();
            left.Choice(new[] { "Hide", "Slice", "All voxels" }, (int)view.shape, i => { view.shape = (GridShape)i; Arrange(); });
            left.Choice(new[] { "Rooms", "Speed", "Heat" }, (int)view.mode, i => { view.mode = (SliceMode)i; Arrange(); });
            legend = left.Put(new VisualElement(), "legend");
            legend.generateVisualContent += PaintLegend;
            ticks = left.Put(new VisualElement(), "ticks", "block");

            slicePanel = left.Put(new VisualElement(), "block");
            voxelPanel = left.Put(new VisualElement(), "block");
            voxelPanel.Number(0.1f, 1, 0, view.cubeSize, v => $"Cube size {v * 100:F0}%", v => view.cubeSize = v);
            voxelPanel.Number(0.02f, 0.95f, 0, view.opacity, v => $"Opacity {v * 100:F0}%", v => view.opacity = v);
            hideDegrees = voxelPanel.Number(0, 5, 0.1f, view.hideDegrees,
                v => v < 0.05f ? "Every voxel shown" : $"Hide within {v:F1} °C of the average", v => view.hideDegrees = v);
            hideSpeed = voxelPanel.Number(0, 1, 0.02f, view.hideSpeed,
                v => v < 0.01f ? "Every voxel shown" : $"Hide air slower than {v:F2} m/s", v => view.hideSpeed = v);

            left.Switch("Arrows", flow.arrows, on => flow.arrows = on);
            left.Switch("Moving air", flow.tracers, on => { flow.tracers = on; Arrange(); });
            airNote = left.Text("Orange is warmer than average, blue is colder.", "quiet");

            left.Text("Detail", "quiet");
            left.Choice(new[] { "Fast 20 cm", "Normal 10 cm", "Fine 5 cm" }, Array.IndexOf(SimulatorApp.CellSizes, app.cellSize),
                i => app.SetCellSize(SimulatorApp.CellSizes[i]));
            left.Text("Speed", "quiet");
            left.Choice(new[] { "Pause", "1×", "2×", "5×", "20×" }, app.Running ? Mathf.Max(0, Array.IndexOf(Speeds, app.Speed)) + 1 : 0, i =>
            {
                app.Running = i > 0;
                if (i > 0) app.Speed = Speeds[i - 1];
            });
            var again = new Button(() => app.StartOver()) { text = "Start over", focusable = false };
            left.Put(again, "wide", "block");
            problem = left.Text("", "problem");
            status = left.Text("", "quiet");
            Arrange();
        }

        void Arrange()
        {
            bool all = view.shape == GridShape.All;
            voxelPanel.Show(all);
            hideDegrees.Show(view.mode == SliceMode.Temperature);
            hideSpeed.Show(view.mode == SliceMode.Speed);
            slicePanel.Show(!all && view.shape == GridShape.Slice);
            slicePanel.Clear();
            slicePanel.Choice(new[] { "Level", "Across", "Along" }, (int)view.direction, i => { view.direction = (SliceDirection)i; Arrange(); });
            Bounds bounds = app.InnerBounds;
            int axis = view.Axis;
            string what = axis == 1 ? "Height" : "Position";
            slicePanel.Number(bounds.min[axis] + 0.01f, bounds.max[axis] - 0.01f, 0, view.Position, v => $"{what} {v:F2} m", v =>
            {
                if (axis == 0) view.x = v;
                else if (axis == 1) view.height = v;
                else view.z = v;
            });

            airNote.Show(flow.tracers && view.mode != SliceMode.Speed);
            bool scale = view.mode != SliceMode.Rooms;
            legend.Show(scale);
            legend.MarkDirtyRepaint();
            ticks.Clear();
            if (!scale)
            {
                ticks.Text("One colour per room", "quiet");
                return;
            }
            bool speed = view.mode == SliceMode.Speed;
            float low = speed ? 0 : view.coldest, high = speed ? view.fastest : view.warmest;
            for (int i = 0; i <= 4; i++)
            {
                float value = Mathf.Lerp(low, high, i / 4f);
                string text = value.ToString("0.##") + (i < 4 ? "" : speed ? " m/s" : " °C");
                ticks.Text(text, "quiet");
            }
        }

        void PaintLegend(MeshGenerationContext context)
        {
            Rect r = legend.contentRect;
            const int steps = 32;
            MeshWriteData mesh = context.Allocate((steps + 1) * 2, steps * 6);
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                Color32 colour = ColourScale.At(view.mode, t);
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.x + t * r.width, r.yMin, Vertex.nearZ), tint = colour });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.x + t * r.width, r.yMax, Vertex.nearZ), tint = colour });
            }
            for (int i = 0; i < steps; i++)
                foreach (int offset in new[] { 0, 2, 1, 1, 2, 3 }) mesh.SetNextIndex((ushort)(i * 2 + offset));
        }

        void BuildBottom()
        {
            VisualElement bottom = bottomPanel = root.Put(new VisualElement(), "panel", "bottom");
            graph = bottom.Put(new HistoryGraph());
            rooms = bottom.Put(new ScrollView(), "readings");
        }

        /// <summary>Rebuilds what depends on the apartment: devices, rooms and sensors.</summary>
        void Rebuild()
        {
            if (edit == null)
            {
                edit = new EditPanel(app, root, leftPanel, tags, highlight, app.Store);
                compare = new ComparePanel(app, root, tags, app.Store);
                edit.Show(false);
                compare.Show(false);
            }
            Apartment apartment = app.Apartment;
            live.Clear();
            devices.Clear();
            void Live(VisualElement parent, Func<string> read) => live.Add((parent.Text(read(), "quiet"), read));
            foreach (Fan fan in apartment.fans)
            {
                VisualElement block = devices.Put(new VisualElement(), "block");
                block.Text(fan.name, "title");
                block.Switch("On", fan.on, on => { fan.on = on; app.ApplySettings(); });
                block.Number(200, 3000, 50, fan.flow, v => $"{v:F0} m³/h", v => { fan.flow = v; app.ApplySettings(); });
            }
            int index = 0;
            foreach (AirConditioner unit in apartment.airConditioners)
            {
                int device = index++;
                VisualElement block = devices.Put(new VisualElement(), "block");
                block.Text(unit.name, "title");
                block.Choice(new[] { "Off", "Heat", "Cool" }, (int)unit.mode, i => { unit.mode = (DeviceMode)i; app.ApplySettings(); });
                block.Number(16, 30, 0.5f, unit.target, v => $"Target {v:F1} °C", v => { unit.target = v; app.ApplySettings(); });
                block.Number(200, 1200, 10, unit.flow, v => $"Airflow {v:F0} m³/h", v => { unit.flow = v; app.ApplySettings(); });
                Live(block, () => app.Device(device) is { } s ? $"{s.Power:F0} W, blows {s.Supply:F1} °C\nSo far {s.Delivered / 3.6e6:F3} kWh" : "");
            }
            foreach (HeatSource source in apartment.heatSources)
            {
                int device = index++;
                VisualElement block = devices.Put(new VisualElement(), "block");
                block.Text(source.name, "title");
                block.Switch("On", source.on, on => { source.on = on; app.ApplySettings(); });
                if (source.thermostat)
                    block.Number(16, 30, 0.5f, source.target, v => $"Target {v:F1} °C", v => { source.target = v; app.ApplySettings(); });
                Live(block, () => app.Device(device) is { } s ? $"{s.Power:F0} W\nSo far {s.Delivered / 3.6e6:F3} kWh" : "");
            }
            for (int i = 0; i < apartment.heatedFloors.Count; i++)
            {
                int number = i;
                HeatedFloor floor = apartment.heatedFloors[i];
                VisualElement block = devices.Put(new VisualElement(), "block");
                block.Text(floor.name, "title");
                block.Switch("On", floor.on, on => { floor.on = on; app.ApplySettings(); });
                block.Number(16, 30, 0.5f, floor.target, v => $"Target {v:F1} °C", v => { floor.target = v; app.ApplySettings(); });
                Live(block, () => app.HeatedFloor(number) is { } s
                    ? $"Uses {s.Power:F0} W, gives the air {Mathf.Max(0, s.IntoAir):F0} W\nSo far {s.Delivered / 3.6e6:F3} kWh" : "");
            }
            VisualElement outside = devices.Put(new VisualElement(), "block");
            outside.Text("Surroundings", "title");
            outside.Number(-20, 40, 1, apartment.outdoorTemperature, v => $"Outdoors {v:F0} °C", v => { apartment.outdoorTemperature = v; app.ApplySettings(); });
            Live(outside, () => $"{Mathf.Abs(app.HeatLoss):F0} W {(app.HeatLoss < 0 ? "coming in" : "lost")} through walls, windows, floors and ceilings");

            rooms.Clear();
            rows.Clear();
            Row(-1, "", "Average", "Coldest", "Warmest", "Air speed");
            for (int i = 0; i < apartment.rooms.Count; i++) rows.Add(Row(i, apartment.rooms[i].name, "", "", "", ""));
            VisualElement bar = rooms.Put(new VisualElement(), "row");
            bar.Text("Sensors", "quiet");
            Button place = null;
            place = new Button(() =>
            {
                placing = !placing;
                place.text = placing ? "Click on a slice..." : "Add sensor";
            }) { text = "Add sensor", focusable = false };
            place.style.maxWidth = 130;
            bar.Put(place, "choice");
            placing = false;
            foreach (Label tag in sensorTags) tag.RemoveFromHierarchy();
            sensorTags.Clear();
            for (int i = 0; i < apartment.sensors.Count; i++)
            {
                Sensor sensor = apartment.sensors[i];
                rows.Add(Row(apartment.rooms.Count + i, sensor.name, "", "", "", "", () => app.RemoveSensor(sensor)));
                sensorTags.Add(tags.Text("", "tag"));
            }
            Arrange();
        }

        Label[] Row(int series, string label, string a, string b, string c, string d, Action remove = null)
        {
            VisualElement row = rooms.Put(new VisualElement(), "row");
            var swatch = row.Put(new VisualElement(), "swatch");
            if (series >= 0) swatch.style.backgroundColor = HistoryGraph.Colour(series);
            row.Text(label, "cell", "cell-name");
            Label[] cells = { row.Text(a, "cell"), row.Text(b, "cell"), row.Text(c, "cell"), row.Text(d, "cell") };
            if (remove == null) return cells;
            cells[1].RegisterCallback<ClickEvent>(_ => remove());
            cells[1].text = "Remove";
            cells[1].AddToClassList("quiet");
            return cells;
        }

        void Update()
        {
            if (app.Apartment == null || root.panel == null) return;
            Vector2 mouse = Input.mousePosition;
            Vector2 pointer = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(mouse.x, Screen.height - mouse.y));
            bool overPanel = root.panel.Pick(pointer) != null;
            bool editing = app.Mode == AppMode.Edit;
            Ray ray = Camera.main.ScreenPointToRay(mouse);
            app.orbitCamera.pointerOverPanel = overPanel | (editing && edit.Tick(ray, overPanel, root.panel, Camera.main));
            compare.Tick(ray, overPanel, root.panel, Camera.main);

            bool hit = view.Hit(ray, out Vector3 point) && !overPanel;
            app.Probe = hit ? point : null;
            PointReading? probe = hit ? app.ProbeReading : null;
            probeTag.Show(probe is { Valid: true });
            if (probe is { Valid: true } p)
            {
                probeTag.text = $"{p.Temperature:F1} °C, {p.Velocity.magnitude:F2} m/s";
                probeTag.style.left = pointer.x + 14;
                probeTag.style.top = pointer.y + 14;
            }
            if (placing && app.Mode == AppMode.Simulate && hit && Input.GetMouseButtonDown(0) && probe is { Valid: true }) app.AddSensor(point);

            Reading reading = app.Latest;
            for (int i = 0; i < sensorTags.Count; i++)
            {
                Vector3 position = app.Apartment.sensors[i].position;
                bool front = Vector3.Dot(position - Camera.main.transform.position, Camera.main.transform.forward) > 0;
                PointReading? value = reading != null && i < reading.Points.Length ? reading.Points[i] : null;
                sensorTags[i].Show(front && value is { Valid: true });
                if (!front || value is not { Valid: true } v) continue;
                Vector2 at = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, position, Camera.main);
                sensorTags[i].text = $"{v.Temperature:F1} °C";
                sensorTags[i].style.left = at.x - 24;
                sensorTags[i].style.top = at.y - 10;
            }

            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.25f;
            foreach ((Label value, Func<string> read) in live) value.text = read();
            status.text = app.Status;
            problem.text = app.Problem ?? "";
            graph.Show(app.History);
            if (reading == null || rows.Count < reading.Rooms.Length) return;
            for (int i = 0; i < reading.Rooms.Length; i++)
            {
                RoomReading room = reading.Rooms[i];
                rows[i][0].text = $"{room.Mean:F1} °C";
                rows[i][1].text = $"{room.Lowest:F1} °C";
                rows[i][2].text = $"{room.Highest:F1} °C";
                rows[i][3].text = $"{room.MeanSpeed:F2} m/s";
            }
            for (int i = 0; i < app.Apartment.sensors.Count && i < reading.Points.Length; i++)
            {
                PointReading v = reading.Points[i];
                Label[] cells = rows[reading.Rooms.Length + i];
                cells[0].text = v.Valid ? $"{v.Temperature:F1} °C" : "in a wall";
                cells[3].text = v.Valid ? $"{v.Velocity.magnitude:F2} m/s" : "";
            }
        }
    }
}
