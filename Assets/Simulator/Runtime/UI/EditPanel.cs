using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace ThermalAirflow
{
    /// <summary>Editing by clicking in the 3D view and typing measurements: the list, the inspector and the labels.</summary>
    public sealed class EditPanel : IDisposable
    {
        const float Snap = 0.05f, ClickPixels = 5;
        static readonly string[] BehindNames = { "Outdoors", "Next room", "Neighbour", "Unheated space" };

        readonly SimulatorApp app;
        readonly VisualElement left, right, tags;
        readonly List<(Label label, Vector3 place)> labels = new();
        readonly Material highlight;
        readonly Mesh cube;
        readonly ScenarioStore store;
        Vector3 pressed, dragFrom, dragTo;
        bool pressing, dragging, sliding, plan;
        float slideFrom, slideTo;
        Vector2Int edges;
        /// <summary>Where a wall was clicked last, on the side the user looked at. New things go near it.</summary>
        Vector3? clicked;
        readonly PlanTool planTool;
        string note = "";

        EditSession Session => app.Session;

        public EditPanel(SimulatorApp app, VisualElement root, VisualElement leftParent, VisualElement tags, Shader shader, ScenarioStore store)
        {
            this.app = app;
            this.tags = tags;
            this.store = store;
            left = leftParent.Put(new VisualElement());
            right = root.Put(new ScrollView(), "panel", "right", "tall");
            highlight = new Material(shader);
            cube = ApartmentMeshes.WallBox(0, 0, 1, 1, 1);
            planTool = new PlanTool(app, tags, highlight, cube);
            Session.Changed += Build;
            Session.SelectionChanged += Build;
        }

        public void Dispose()
        {
            Session.Changed -= Build;
            Session.SelectionChanged -= Build;
            planTool.Dispose();
            UnityEngine.Object.Destroy(highlight);
            UnityEngine.Object.Destroy(cube);
        }

        bool shown;

        public void Show(bool visible)
        {
            shown = visible;
            left.Show(visible);
            right.Show(visible);
            pressing = dragging = sliding = false;
            planTool.Stop();
            app.orbitCamera.SetPlan(visible && plan, app.InnerBounds);
            Build();
        }

        /// <summary>Switches between the 3D view and the plan from above.</summary>
        public void ShowPlan(bool on)
        {
            plan = on;
            Show(shown);
        }

        void Build()
        {
            left.Clear();
            right.Clear();
            foreach ((Label label, _) in labels) label.RemoveFromHierarchy();
            labels.Clear();
            if (!shown) return;
            BuildList();
            BuildInspector();
            BuildLabels();
        }

        // ---- Left: what is in the apartment, and files ----

        void BuildList()
        {
            Apartment a = Session.Apartment;
            Selection now = Session.Selected;
            left.Choice(new[] { "3D view", "Plan" }, plan ? 1 : 0, i => ShowPlan(i == 1));
            VisualElement steps = left.Put(new VisualElement(), "group");
            Button undo = steps.Put(new Button(Session.Undo) { text = "Undo", focusable = false }, "choice");
            Button redo = steps.Put(new Button(Session.Redo) { text = "Redo", focusable = false }, "choice");
            undo.SetEnabled(Session.CanUndo);
            redo.SetEnabled(Session.CanRedo);

            var list = left.Put(new ScrollView(), "list");
            void Item(string text, bool selected, Selection target)
            {
                var button = new Button(() =>
                {
                    clicked = null;
                    Session.Selected = target;
                }) { text = text, focusable = false };
                button.AddToClassList("item");
                button.EnableInClassList("selected", selected);
                list.Add(button);
            }
            for (int i = 0; i < a.rooms.Count; i++)
                Item($"{a.rooms[i].name}, {app.Layout[i].FloorArea:F1} m²", now.InRoom && now.Room == i, Selection.OfRoom(i));
            int index = 0;
            foreach (object thing in ApartmentEdit.Things(a))
                Item(Name(thing), now.Kind == SelectionKind.Thing && now.Thing == index, Selection.OfThing(index++));

            left.Pick("Add", new[] { "Choose...", "Furniture", "Fan", "Air conditioner", "Radiator", "Electric heater", "Sensor", "Heated floor" }, 0, i => { if (i > 0) AddThing(i, null); });
            left.Text("Scenario", "quiet");
            left.TextInput("Name", a.name, name => Session.Do(x => x.name = name.Trim() == "" ? "Apartment" : name.Trim()));
            VisualElement files = left.Put(new VisualElement(), "group");
            files.Put(new Button(() =>
            {
                store.Save(a.name, app.Write(false));
                note = $"Saved '{a.name}' in this browser.";
                Build();
            }) { text = "Save", focusable = false }, "choice");
            files.Put(new Button(() => BrowserFiles.Save(a.name, app.Write(true))) { text = "Export file", focusable = false }, "choice");
            files.Put(new Button(() => BrowserFiles.Open(Open)) { text = "Import file", focusable = false }, "choice");
            left.Press("Export everything", ExportAll);
            IReadOnlyList<string> names = store.Names;
            var choices = new List<string> { "Choose...", "Sample apartment", "Empty room" };
            choices.AddRange(names);
            left.Pick("Open", choices, 0, i =>
            {
                if (i == 1) Begin(SampleApartment.Create());
                else if (i == 2) Begin(SampleApartment.Empty());
                else if (i > 2) Open(store.Read(names[i - 3]));
            });
            if (names.Count > 0)
                left.Pick("Delete", names.Prepend("Choose..."), 0, i =>
                {
                    if (i == 0) return;
                    store.Delete(names[i - 1]);
                    note = $"Deleted the saved scenario '{names[i - 1]}'.";
                    Build();
                });
            if (note != "") left.Text(note, "quiet");
            note = "";
        }

        /// <summary>Leaves what was open in the list of saved scenarios, unless it is there already or was never changed.</summary>
        public void Begin(Apartment apartment) => Say(app.Begin(apartment));

        void Say(string kept)
        {
            if (kept != null) note = $"{note} Your last apartment is saved as '{kept}'. Find it under Open.".Trim();
            Build();
        }

        void ExportAll()
        {
            BrowserFiles.Save("Thermal airflow project", ProjectFile.Write(app.File, store, out List<string> unreadable));
            note = $"Exported this apartment and {store.Names.Count - unreadable.Count} saved scenarios.";
            if (unreadable.Count > 0) note += $" Left out because they are damaged: {string.Join(", ", unreadable)}.";
            Build();
        }

        void Open(string json)
        {
            try
            {
                if (!ProjectFile.IsProject(json))
                {
                    Say(app.Open(ScenarioFile.Read(json)));
                    return;
                }
                ProjectFile project = ProjectFile.Read(json);
                project.AddTo(store);
                note = $"Opened '{project.current.apartment.name}' and added {project.saved.Count} saved scenarios.";
                string message = note;
                string kept = app.Open(project.current);
                note = message;
                Say(kept);
            }
            catch (LayoutException e)
            {
                note = e.Message;
                Build();
            }
        }

        static string Name(object thing) => thing switch
        {
            Furniture item => item.name, Fan fan => fan.name, AirConditioner unit => unit.name, HeatSource source => source.name,
            Sensor sensor => $"Sensor: {sensor.name}", HeatedFloor floor => floor.name, _ => ""
        };

        /// <param name="wall">Where to hang it, or null for the middle of the room.</param>
        void AddThing(int kind, Vector3? wall)
        {
            Selection now = Session.Selected;
            int home = now.InRoom ? now.Room : 0;
            Vector2 middle = Middle(app.Layout[home]);
            var at = new Vector3(middle.x, 0, middle.y);
            object added = null;
            bool done = Session.Do(a =>
            {
                switch (kind)
                {
                    case 1: a.furniture.Add((Furniture)(added = new Furniture { position = at - new Vector3(0.5f, 0, 0.3f), size = new Vector3(1, 0.8f, 0.6f) })); break;
                    case 2: a.fans.Add((Fan)(added = new Fan { position = at + Vector3.up })); break;
                    case 3:
                        AirConditioner unit = AcPlaces.Hang(a, AcPlaces.Model(a, int.MaxValue), wall ?? at);
                        a.airConditioners.Add(unit);
                        added = unit;
                        break;
                    case 4:
                    case 5:
                        HeatSource source = kind == 4
                            ? new HeatSource { name = "Radiator", size = new Vector3(1, 0.6f, 0.1f), watts = 1500, water = 70, response = 120 }
                            : new HeatSource { name = "Electric heater", size = new Vector3(0.6f, 0.4f, 0.2f), watts = 1500 };
                        source.position = new Vector3(0, 0.1f, 0);
                        source.thermostat = true;
                        source.sensor = at + Vector3.up * 1.2f;
                        ApartmentEdit.PutOnWall(a, source, wall ?? at);
                        a.heatSources.Add(source);
                        added = source;
                        break;
                    case 7: added = ApartmentEdit.AddHeatedFloor(a, home, middle); break;
                    case 6: a.sensors.Add((Sensor)(added = new Sensor { name = $"Sensor {a.sensors.Count + 1}", position = at + Vector3.up * 1.2f })); break;
                }
            });
            if (done) Session.Selected = Selection.OfThing(ApartmentEdit.Things(Session.Apartment).ToList().IndexOf(added));
        }

        /// <summary>A choice of everything that can go on this wall. It goes near the last click, or else in the middle.</summary>
        void AddToWall(Selection s)
        {
            LayoutSide side = app.Layout[s.Room].Sides[s.Side];
            Piece piece = s.Kind == SelectionKind.Piece ? side.Source.pieces[s.Piece] : null;
            float along = piece == null ? side.Length / 2 : side.Source.pieces.TakeWhile(p => p != piece).Sum(p => p.width) + piece.width / 2;
            Vector2 middle = side.Start + side.Direction * along - side.Outward * 0.1f;
            var place = new Vector3(middle.x, 0, middle.y);
            if (clicked is { } spot)
            {
                Vector2 from = new Vector2(spot.x, spot.z) - side.Start;
                float there = Vector2.Dot(from, side.Direction), away = Vector2.Dot(from, side.Outward);
                float thickness = side.Pieces.Count == 0 ? 0.5f : side.Pieces.Max(p => p.Wall.Thickness);
                if (there >= 0 && there <= side.Length && away > -0.2f && away < thickness + 0.2f) (along, place) = (there, spot);
            }
            string[] devices = side.Source.ownedByOtherRoom ? new[] { "Air conditioner", "Radiator" }
                : Library.Openings.Select(o => o.Name).Append("Air conditioner").Append("Radiator").ToArray();
            int openings = devices.Length - 2;
            right.Pick("Add here", devices.Prepend("Choose..."), 0, i =>
            {
                if (i == 0) return;
                if (i > openings)
                {
                    AddThing(i - openings + 2, place);
                    return;
                }
                int added = -1;
                if (Session.Do(a => added = ApartmentEdit.AddOpeningNear(a, s.Room, s.Side, Library.Openings[i - 1].Id, along)))
                    Session.Selected = Selection.OfPiece(s.Room, s.Side, added);
            });
        }

        static Vector2 Middle(LayoutRoom room)
        {
            // The middle of the bounding box can fall outside an L shape, so step through the box for the most central inside point.
            var one = new[] { room };
            Vector2 low = room.Sides[0].Start, high = low;
            foreach (LayoutSide s in room.Sides) (low, high) = (Vector2.Min(low, s.Start), Vector2.Max(high, s.Start));
            Vector2 centre = (low + high) / 2, best = centre;
            float distance = float.MaxValue;
            for (int x = 1; x < 12; x++)
                for (int y = 1; y < 12; y++)
                {
                    Vector2 p = low + new Vector2((high.x - low.x) * x / 12, (high.y - low.y) * y / 12);
                    if (ApartmentEdit.RoomAt(one, p) < 0 || (p - centre).sqrMagnitude >= distance) continue;
                    (best, distance) = (p, (p - centre).sqrMagnitude);
                }
            return best;
        }

        // ---- Right: measurements of what is selected ----

        void BuildInspector()
        {
            if (Session.Problem != null) right.Text(Session.Problem, "problem", "block");
            Selection s = Session.Selected;
            Apartment a = Session.Apartment;
            switch (s.Kind)
            {
                case SelectionKind.Room: RoomFields(a.rooms[s.Room], s.Room); break;
                case SelectionKind.Side: SideFields(a.rooms[s.Room], s); break;
                case SelectionKind.Piece: PieceFields(a.rooms[s.Room], s); break;
                case SelectionKind.Thing: ThingFields(Session.SelectedThing); break;
                default:
                    right.Text(a.name, "title");
                    right.Text(plan ? "Drag on empty ground to draw a room. Drag walls, windows, rooms and devices to move them. Click one to type its size."
                        : "Click a room, wall, window or device to change it. Drag devices and furniture to move them.", "quiet", "block");
                    right.Field("Starting temperature (°C)", a.startTemperature, v => Session.Do(x => x.startTemperature = Mathf.Clamp(v, -50, 60)));
                    right.Field("Outdoors (°C)", a.outdoorTemperature, v => Session.Do(x => x.outdoorTemperature = Mathf.Clamp(v, -50, 60)));
                    right.Field("Neighbours (°C)", a.neighbourTemperature, v => Session.Do(x => x.neighbourTemperature = Mathf.Clamp(v, -50, 60)));
                    right.Field("Unheated spaces (°C)", a.unheatedTemperature, v => Session.Do(x => x.unheatedTemperature = Mathf.Clamp(v, -50, 60)));
                    right.Field("Air leaks (room volumes per hour)", a.airChangesPerHour, v => Session.Do(x => x.airChangesPerHour = Mathf.Clamp(v, 0, 20)));
                    break;
            }
        }

        void RoomFields(Room room, int index)
        {
            right.Text(room.name, "title");
            right.Text($"{app.Layout[index].FloorArea:F2} m², {app.Layout[index].Volume:F1} m³", "quiet", "block");
            right.TextInput("Name", room.name, v => { if (v.Trim() != "") Session.Do(x => x.rooms[index].name = v.Trim()); });
            right.Field("Ceiling height (m)", room.ceilingHeight, v => Session.Do(x => ApartmentEdit.SetCeiling(x, index, v)));
            right.Text("Sides", "quiet");
            for (int i = 0; i < room.sides.Count; i++)
            {
                int side = i;
                right.Press($"Side {i + 1}: {room.sides[i].Length:0.00} m{(room.sides[i].ownedByOtherRoom ? ", shared" : "")}",
                    () => Session.Selected = Selection.OfSide(index, side));
            }
            SlabField("Floor", "F", room.floor, (x, id) => x.rooms[index].floor = id);
            BehindField("Below", room.below, (x, v) => x.rooms[index].below = v);
            SlabField("Ceiling", "C", room.ceiling, (x, id) => x.rooms[index].ceiling = id);
            BehindField("Above", room.above, (x, v) => x.rooms[index].above = v);
            right.Field("Position x (m)", room.origin.x, v => Session.Do(x => ApartmentEdit.MoveRoom(x, index, new Vector2(v, x.rooms[index].origin.y))));
            right.Field("Position z (m)", room.origin.y, v => Session.Do(x => ApartmentEdit.MoveRoom(x, index, new Vector2(x.rooms[index].origin.x, v))));
            right.Press("Remove room", () => Session.Do(x => ApartmentEdit.RemoveRoom(x, index)));
        }

        void SlabField(string label, string prefix, string id, Action<Apartment, string> set)
        {
            List<WallType> types = Library.Slabs.Where(t => t.Id.StartsWith(prefix)).ToList();
            right.Pick(label, types.Select(t => t.Name), types.FindIndex(t => t.Id == id), i => Session.Do(a => set(a, types[i].Id)));
        }

        void BehindField(string label, OtherSide value, Action<Apartment, OtherSide> set)
        {
            // "Next room" follows from where the rooms are, so it can't be chosen.
            OtherSide[] options = { OtherSide.Outdoors, OtherSide.Neighbour, OtherSide.Unheated };
            if (value == OtherSide.Room)
            {
                right.Text($"{label}: the next room", "quiet", "block");
                return;
            }
            right.Pick(label, options.Select(o => BehindNames[(int)o]), Array.IndexOf(options, value), i => Session.Do(a => set(a, options[i])));
        }

        void WallField(string id, Selection s, int piece)
        {
            List<WallType> types = Library.Walls.ToList();
            right.Pick("Wall type", types.Select(t => $"{t.Name}, U {t.UValue:F2}"), types.FindIndex(t => t.Id == id),
                i => Session.Do(a => ApartmentEdit.SetWallType(a, s.Room, s.Side, piece, types[i].Id)));
        }

        void SideFields(Room room, Selection s)
        {
            Side side = room.sides[s.Side];
            right.Text($"{room.name}, side {s.Side + 1}", "title");
            right.Field("Total length (m)", side.Length, v => Session.Do(a => ApartmentEdit.SetLength(a, s.Room, s.Side, v)));
            if (side.ownedByOtherRoom)
            {
                AddToWall(s);
                right.Text("This wall belongs to the room next door. Click the wall there to change its pieces.", "quiet", "block");
                return;
            }
            AddToWall(s);
            right.Text("Pieces, left to right from inside", "quiet");
            for (int i = 0; i < side.pieces.Count; i++)
            {
                int piece = i;
                Piece p = side.pieces[i];
                right.Press($"{(p.IsOpening ? Library.Opening(p.opening).Name : "Wall")}: {p.width:0.00} m",
                    () => Session.Selected = Selection.OfPiece(s.Room, s.Side, piece));
            }
            Piece wall = side.pieces.FirstOrDefault(p => !p.IsOpening) ?? side.pieces[0];
            WallField(wall.wall, s, -1);
            BehindField("Behind it", wall.otherSide, (a, v) => { foreach (Piece p in a.rooms[s.Room].sides[s.Side].pieces) p.otherSide = v; });
            float loss = app.Layout[s.Room].Sides[s.Side].Pieces.Sum(p => p.UValue * p.Area);
            bool open = side.pieces.Any(p => p.IsGap);
            right.Text($"Heat loss {loss:F1} W for each °C of difference{(open ? ", plus the air that passes through the open part" : "")}", "quiet", "block");
            if (open) right.Press("Put the wall back", () => Session.Do(a => ApartmentEdit.CloseWall(a, s.Room, s.Side)));
            if (!side.pieces.All(p => p.IsGap)) right.Press("Remove this wall", () => Session.Do(a => ApartmentEdit.OpenWall(a, s.Room, s.Side)));
            right.Press("Make it all windows", () => Session.Do(a => ApartmentEdit.GlassWall(a, s.Room, s.Side)));
            right.Press("Add a room behind this wall", () =>
            {
                int added = -1;
                if (Session.Do(a => added = ApartmentEdit.AddRoom(a, s.Room, s.Side, 3, "E2"))) Session.Selected = Selection.OfRoom(added);
            });
            right.Press("Cut the corner at its right end", () => Session.Do(a => ApartmentEdit.CutCorner(a, s.Room, s.Side, 1, 1)));
        }

        void PieceFields(Room room, Selection s)
        {
            Side side = room.sides[s.Side];
            Piece p = side.pieces[s.Piece];
            right.Text(p.IsOpening ? Library.Opening(p.opening).Name : "Wall", "title");
            right.Press($"Back to side {s.Side + 1}, {side.Length:0.00} m", () => Session.Selected = Selection.OfSide(s.Room, s.Side));
            void Set(Action<Piece> change) => Session.Do(a => change(a.rooms[s.Room].sides[s.Side].pieces[s.Piece]));
            right.Field(p.IsOpening ? "Width (m)" : "Length (m)", p.width, v => Session.Do(a => ApartmentEdit.SetWidth(a, s.Room, s.Side, s.Piece, v)));
            if (!p.IsOpening)
            {
                WallField(p.wall, s, s.Piece);
                BehindField("Behind it", p.otherSide, (a, v) => a.rooms[s.Room].sides[s.Side].pieces[s.Piece].otherSide = v);
                AddToWall(s);
                right.Press("Remove this stretch", () => Session.Do(a => ApartmentEdit.OpenWall(a, s.Room, s.Side, s.Piece)));
                right.Press("Make it all windows", () => Session.Do(a => ApartmentEdit.GlassWall(a, s.Room, s.Side, s.Piece)));
                right.Press("Split in two", () => Session.Do(a => ApartmentEdit.SplitWall(a, s.Room, s.Side, s.Piece)));
                right.Press("Join to the wall beside it", () => Session.Do(a => ApartmentEdit.RemovePiece(a, s.Room, s.Side, s.Piece)));
                return;
            }
            right.Field("Height (m)", p.height, v => Set(x => x.height = v));
            right.Field("Height from floor (m)", p.sill, v => Set(x => x.sill = v));
            float start = side.pieces.Take(s.Piece).Sum(x => x.width);
            right.Field("From the left corner (m)", start, v => Session.Do(a => ApartmentEdit.MoveOpening(a, s.Room, s.Side, s.Piece, v)));
            right.Text("Drag it to slide it along the wall.", "quiet", "block");
            right.Text($"Wall below {p.sill:0.00} m, above {Mathf.Max(0, room.ceilingHeight - p.sill - p.height):0.00} m", "quiet", "block");
            OpeningType type = Library.Opening(p.opening);
            if (p.IsGap)
            {
                right.Text(p.otherSide == OtherSide.Room ? "Air and heat pass freely between the rooms." : "This is open to the outdoor air.", "quiet", "block");
                right.Press("Put the wall back", () => Session.Do(a => ApartmentEdit.RemovePiece(a, s.Room, s.Side, s.Piece)));
                return;
            }
            List<OpeningType> types = Library.Openings.Where(o => o.Kind == type.Kind).ToList();
            right.Pick("Type", types.Select(t => $"{t.Name}, U {t.UValue:F1}"), types.IndexOf(type), i => Session.Do(a => ApartmentEdit.SetOpeningType(a, s.Room, s.Side, s.Piece, types[i].Id)));
            OpeningState[] states = type.CanTilt
                ? new[] { OpeningState.Closed, OpeningState.Tilted, OpeningState.Open } : new[] { OpeningState.Closed, OpeningState.Open };
            right.Choice(states.Select(x => x.ToString()).ToArray(), Array.IndexOf(states, p.state), i => Set(x => x.state = states[i]));
            right.Press("Remove", () => Session.Do(a => ApartmentEdit.RemovePiece(a, s.Room, s.Side, s.Piece)));
        }

        void ThingFields(object thing)
        {
            right.Text(Name(thing), "title");
            void Set<T>(Action<T> change) => Session.DoThing((_, x) => change((T)x));
            void Place()
            {
                Vector3 p = ApartmentEdit.Middle(thing);
                right.Field("Middle x (m)", p.x, v => Session.DoThing((_, x) => ApartmentEdit.Move(x, new Vector3(v - p.x, 0, 0))));
                right.Field("Middle z (m)", p.z, v => Session.DoThing((_, x) => ApartmentEdit.Move(x, new Vector3(0, 0, v - p.z))));
            }
            switch (thing)
            {
                case Furniture item:
                    right.TextInput("Name", item.name, v => Set<Furniture>(x => x.name = v));
                    for (int i = 0; i < 3; i++)
                    {
                        int axis = i;
                        right.Field(new[] { "Size x (m)", "Height (m)", "Size z (m)" }[i], item.size[i],
                            v => Set<Furniture>(x => x.size[axis] = Mathf.Clamp(v, 0.05f, 20)));
                    }
                    Place();
                    break;
                case Fan fan:
                    right.TextInput("Name", fan.name, v => Set<Fan>(x => x.name = v));
                    right.Field("Airflow (m³/h)", fan.flow, v => Set<Fan>(x => x.flow = Mathf.Clamp(v, 0, 10000)));
                    right.Field("Height of its middle (m)", fan.position.y, v => Set<Fan>(x => x.position.y = Mathf.Clamp(v, 0.1f, 10)));
                    Place();
                    break;
                case AirConditioner unit:
                    right.TextInput("Name", unit.name, v => Set<AirConditioner>(x => x.name = v));
                    right.Choice(new[] { "Off", "Heat", "Cool" }, (int)unit.mode, i => Set<AirConditioner>(x => x.mode = (DeviceMode)i));
                    right.Field("Target (°C)", unit.target, v => Set<AirConditioner>(x => x.target = Mathf.Clamp(v, 5, 40)));
                    right.Field("Cooling (W)", unit.coolingCapacity, v => Set<AirConditioner>(x => x.coolingCapacity = Mathf.Clamp(v, 0, 30000)));
                    right.Field("Heating (W)", unit.heatingCapacity, v => Set<AirConditioner>(x => x.heatingCapacity = Mathf.Clamp(v, 0, 30000)));
                    right.Field("Airflow (m³/h)", unit.flow, v => Set<AirConditioner>(x => x.flow = Mathf.Clamp(v, 50, 5000)));
                    right.Field("Louver, below level (°)", unit.louver, v => Set<AirConditioner>(x => x.louver = Mathf.Clamp(v, 0, 90)));
                    right.Field("Height of its middle (m)", unit.position.y, v => Set<AirConditioner>(x => x.position.y = Mathf.Clamp(v, 0.2f, 10)));
                    right.Text("Drag it to hang it on another wall.", "quiet", "block");
                    break;
                case HeatSource source:
                    right.TextInput("Name", source.name, v => Set<HeatSource>(x => x.name = v));
                    right.Switch("On", source.on, v => Set<HeatSource>(x => x.on = v));
                    right.Field(source.water > 0 ? "Rated output (W)" : "Power (W)", source.watts, v => Set<HeatSource>(x => x.watts = Mathf.Clamp(v, 0, 30000)));
                    if (source.water > 0) right.Field("Water (°C)", source.water, v => Set<HeatSource>(x => x.water = Mathf.Clamp(v, 25, 95)));
                    right.Field("Target (°C)", source.target, v => Set<HeatSource>(x => x.target = Mathf.Clamp(v, 5, 40)));
                    Place();
                    break;
                case HeatedFloor floor:
                    right.TextInput("Name", floor.name, v => Set<HeatedFloor>(x => x.name = v));
                    right.Switch("On", floor.on, v => Set<HeatedFloor>(x => x.on = v));
                    right.Switch("Already warm at the start", floor.warmAtStart, v => Set<HeatedFloor>(x => x.warmAtStart = v));
                    right.Field("Power (W/m²)", floor.wattsPerSquareMetre, v => Set<HeatedFloor>(x => x.wattsPerSquareMetre = Mathf.Clamp(v, 0, 300)));
                    right.Field("Target (°C)", floor.target, v => Set<HeatedFloor>(x => x.target = Mathf.Clamp(v, 5, 40)));
                    right.Field("Hottest surface (°C)", floor.hottest, v => Set<HeatedFloor>(x => x.hottest = Mathf.Clamp(v, 15, 45)));
                    right.Field("Size x (m)", floor.size.x, v => Set<HeatedFloor>(x => x.size.x = Mathf.Clamp(v, HeatedFloor.Smallest, 100)));
                    right.Field("Size z (m)", floor.size.y, v => Set<HeatedFloor>(x => x.size.y = Mathf.Clamp(v, HeatedFloor.Smallest, 100)));
                    Place();
                    int home = ApartmentEdit.RoomAt(app.Layout, floor.Area.center);
                    right.Text($"{floor.size.x * floor.size.y:F1} m², up to {floor.size.x * floor.size.y * floor.wattsPerSquareMetre:F0} W. Drag its middle to move it and its edges to resize it." + (floor.warmAtStart ? "" : " It takes an hour or two to warm up.") +
                               (home >= 0 && Session.Apartment.rooms[home].floor == "F1" ? " This floor isn't insulated, so part of the heat goes down." : ""), "quiet", "block");
                    break;
                case Sensor sensor:
                    right.TextInput("Name", sensor.name, v => Set<Sensor>(x => x.name = v));
                    right.Field("Height (m)", sensor.position.y, v => Set<Sensor>(x => x.position.y = Mathf.Clamp(v, 0, 10)));
                    Place();
                    break;
            }
            if (thing is Fan or Furniture or HeatSource or HeatedFloor) right.Press("Turn a quarter", () => Session.DoThing((_, x) => ApartmentEdit.Turn(x)));
            right.Press("Remove", () => Session.DoThing(ApartmentEdit.Remove));
        }

        // ---- 3D view: labels, selecting and dragging ----

        void BuildLabels()
        {
            Selection s = Session.Selected;
            void Tag(string text, Vector3 place) => labels.Add((tags.Text(text, "tag"), place));
            for (int r = 0; r < app.Layout.Count; r++)
            {
                LayoutRoom room = app.Layout[r];
                Vector2 middle = Middle(room);
                Tag($"{room.Source.name}\n{room.FloorArea:F1} m²", new Vector3(middle.x, 0, middle.y));
                for (int i = 0; i < room.Sides.Count; i++)
                {
                    LayoutSide side = room.Sides[i];
                    Vector3 On(float along, float height) =>
                        new(side.Start.x + side.Direction.x * along, height, side.Start.y + side.Direction.y * along);
                    bool open = s.Kind is SelectionKind.Side or SelectionKind.Piece && s.Room == r && s.Side == i;
                    if (!open)
                    {
                        // The overview shows only the sum, and a shared wall only once.
                        if (!side.Source.ownedByOtherRoom || s.InRoom && s.Room == r) Tag($"{side.Length:0.00} m", On(side.Length / 2, room.Source.ceilingHeight));
                        continue;
                    }
                    float along = 0;
                    foreach (Piece p in side.Source.pieces)
                    {
                        Tag($"{p.width:0.00} m", On(along + p.width / 2, room.Source.ceilingHeight));
                        along += p.width;
                    }
                }
            }
            // On the plan, names are in the middle of the rooms, so a sensor there gets its label a little lower.
            Vector3 lower = plan ? new Vector3(0, 0, -0.5f) : Vector3.zero;
            foreach (Sensor sensor in Session.Apartment.sensors) Tag($"Sensor: {sensor.name}", sensor.position + lower);
        }

        /// <summary>Called every frame. Returns whether the pointer belongs to the editor, so the camera stays put.</summary>
        public bool Tick(Ray ray, bool overPanel, IPanel panel, Camera camera)
        {
            Vector3 mouse = Input.mousePosition;
            foreach ((Label label, Vector3 place) in labels) label.PlaceAt(panel, place, camera);

            if (plan)
            {
                if (Input.GetMouseButtonUp(0) && !overPanel) clicked = planTool.Spot;
                bool busy = planTool.Tick(ray, overPanel, panel);
                DrawSelected(Matrix4x4.identity);
                return busy;
            }
            if (Input.GetMouseButtonDown(0) && !overPanel)
            {
                pressing = true;
                pressed = mouse;
                object thing = Session.SelectedThing;
                Selection hit = ApartmentPicker.Pick(Session.Apartment, app.Layout, ray, Session.Selected);
                dragging = thing != null && hit.Kind == SelectionKind.Thing && hit.Thing == Session.Selected.Thing && OnLevel(ray, ApartmentEdit.Middle(thing).y, out dragFrom);
                dragTo = dragFrom;
                if (thing is HeatedFloor held) edges = ApartmentEdit.EdgesAt(held.Area, new Vector2(dragFrom.x, dragFrom.z));
                sliding = hit.Kind == SelectionKind.Piece && hit.Equals(Session.Selected) && Opening != null && AlongWall(ray, out slideFrom);
                slideTo = slideFrom;
            }
            if (sliding && AlongWall(ray, out float slid)) slideTo = slid;
            if (dragging && OnLevel(ray, dragFrom.y, out Vector3 point)) dragTo = point;
            Vector3 by = dragTo - dragFrom;
            by = new Vector3(Mathf.Round(by.x / Snap) * Snap, 0, Mathf.Round(by.z / Snap) * Snap);
            float start = 0, to = 0;
            Selection s = Session.Selected;
            if (sliding)
            {
                LayoutSide wall = app.Layout[s.Room].Sides[s.Side];
                (float least, float most) = ApartmentEdit.OpeningRange(wall.Source, s.Piece);
                start = wall.Source.pieces.Take(s.Piece).Sum(p => p.width);
                to = Mathf.Clamp(Mathf.Round((start + slideTo - slideFrom) / Snap) * Snap, least, most);
                by = new Vector3(wall.Direction.x, 0, wall.Direction.y) * (to - start);
            }
            Rect? area = dragging && Session.SelectedThing is HeatedFloor heated
                ? ApartmentEdit.DragArea(app.Layout, heated.Area, edges, new Vector2(by.x, by.z)) : null;
            if (pressing && Input.GetMouseButtonUp(0))
            {
                bool click = (mouse - pressed).magnitude < ClickPixels;
                if (dragging && !click && area is { } dropped) Session.DoThing((_, thing) => ((HeatedFloor)thing).Area = dropped);
                else if (dragging && !click) Drop(by);
                else if (sliding && !click) Session.Do(a => ApartmentEdit.MoveOpening(a, s.Room, s.Side, s.Piece, to));
                else if (click && !overPanel)
                {
                    clicked = AcPlaces.Clicked(Session.Apartment, app.Layout, ray);
                    Session.Selected = ApartmentPicker.Pick(Session.Apartment, app.Layout, ray, Session.Selected);
                }
                pressing = dragging = sliding = false;
            }

            if (area is { } shown && dragging) DrawBoxes(ApartmentPicker.Handles(shown), Matrix4x4.identity);
            else DrawSelected(dragging || sliding ? Matrix4x4.Translate(by) : Matrix4x4.identity);
            return dragging || sliding;
        }

        /// <summary>The selected window or door, or null.</summary>
        Piece Opening
        {
            get
            {
                Selection s = Session.Selected;
                if (s.Kind != SelectionKind.Piece) return null;
                Piece piece = Session.Apartment.rooms[s.Room].sides[s.Side].pieces[s.Piece];
                return piece.IsOpening ? piece : null;
            }
        }

        /// <summary>How far along the selected wall the pointer is.</summary>
        bool AlongWall(Ray ray, out float along)
        {
            LayoutSide side = app.Layout[Session.Selected.Room].Sides[Session.Selected.Side];
            var plane = new Plane(new Vector3(side.Outward.x, 0, side.Outward.y), new Vector3(side.Start.x, 0, side.Start.y));
            bool hit = plane.Raycast(ray, out float distance) && distance < 200;
            Vector3 point = ray.GetPoint(distance);
            along = Vector2.Dot(new Vector2(point.x, point.z) - side.Start, side.Direction);
            return hit;
        }

        void DrawSelected(Matrix4x4 shift) => DrawBoxes(ApartmentPicker.Boxes(Session.Apartment, app.Layout, Session.Selected), shift);

        void DrawBoxes(IEnumerable<Matrix4x4> boxes, Matrix4x4 shift)
        {
            var settings = new RenderParams(highlight) { shadowCastingMode = ShadowCastingMode.Off };
            foreach (Matrix4x4 box in boxes)
                Graphics.RenderMesh(settings, cube, 0, shift * box);
        }

        static bool OnLevel(Ray ray, float height, out Vector3 point)
        {
            float distance = (height - ray.origin.y) / ray.direction.y;
            point = ray.GetPoint(distance);
            return distance > 0 && distance < 200;
        }

        void Drop(Vector3 by) => Session.DoThing((a, thing) => ApartmentEdit.Drop(a, thing, by));
    }
}
