using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace ThermalAirflow
{
    /// <summary>Runs several cases one after another and puts their results side by side.</summary>
    public sealed class ComparePanel
    {
        static readonly string[] Kinds = { "AC position", "Outdoor temperature", "AC size", "Doors open or closed", "Second AC unit", "Saved scenarios" };
        static readonly int[] Minutes = { 2, 10, 30, 60 };

        readonly SimulatorApp app;
        readonly ScenarioStore store;
        readonly VisualElement settings, table;
        readonly HashSet<string> chosen = new();
        readonly VisualElement tags;
        readonly List<Vector3> places = new();
        readonly List<(Label label, Vector3 place)> marks = new();
        Label progress;
        int kind, minutes = 1, unit;
        bool shown;
        float started;
        Vector3 pressed;
        string problem = "", done = "";

        public ComparePanel(SimulatorApp app, VisualElement root, VisualElement tags, ScenarioStore store)
        {
            this.tags = tags;
            this.app = app;
            this.store = store;
            settings = root.Put(new ScrollView(), "panel", "right");
            table = root.Put(new ScrollView(), "panel", "bottom", "results");
            app.ComparisonChanged += Build;
        }

        public void Dispose() => app.ComparisonChanged -= Build;

        public void Show(bool visible)
        {
            shown = visible;
            settings.Show(visible);
            table.Show(visible);
            if (visible) Build();
            else ClearMarks();
        }

        void Build()
        {
            if (!shown) return;
            settings.Clear();
            ClearMarks();
            bool busy = app.Comparison is { Finished: false };
            settings.Text("Compare", "title");
            settings.Text("Every case starts at the same temperature and runs for the same simulated time with the same voxels.", "quiet", "block");
            if (app.cellSize > 0.15f) settings.Text("20 cm voxels are too coarse for an AC's air jet. Use 10 cm for results you want to rely on.", "problem");
            if (busy)
            {
                progress = settings.Text("", "block");
                settings.Press("Stop", app.StopComparison);
            }
            else
            {
                progress = null;
                settings.Pick("What", Kinds, kind, i => { kind = i; problem = ""; Build(); });
                if (kind == 0) BuildPlaces();
                if (kind == Kinds.Length - 1)
                {
                    IReadOnlyList<string> names = store.Names;
                    chosen.IntersectWith(names);
                    if (names.Count == 0) settings.Text("Save scenarios in Edit first.", "quiet", "block");
                    foreach (string name in names)
                        settings.Switch(name, chosen.Contains(name), on => { if (on) chosen.Add(name); else chosen.Remove(name); });
                }
                settings.Text("Simulated time", "quiet");
                settings.Choice(Minutes.Select(m => $"{m} min").ToArray(), minutes, i => minutes = i);
                settings.Press("Run", Run);
                if (problem != "") settings.Text(problem, "problem");
                if (done != "") settings.Text(done, "quiet");
                done = "";
            }
            BuildTable();
        }

        void Run()
        {
            problem = "";
            try
            {
                List<ComparisonCase> cases = kind == 0 ? AcPlaces.Cases(app.Apartment, unit, places) : kind < Kinds.Length - 1
                    ? Comparison.Variants(app.Apartment, (ComparisonKind)(kind - 1))
                    : chosen.OrderBy(n => n).Select(n => new ComparisonCase { Name = n, Apartment = ScenarioFile.Read(store.Read(n)).apartment }).ToList();
                if (cases.Count < 2) throw new LayoutException("Choose at least two scenarios.");
                started = Time.realtimeSinceStartup;
                app.Compare(new Comparison(cases, Minutes[minutes] * 60));
            }
            catch (LayoutException e)
            {
                problem = e.Message;
                Build();
            }
        }

        void BuildTable()
        {
            table.Clear();
            Comparison comparison = app.Comparison;
            if (comparison == null)
            {
                table.Text("Results appear here.", "quiet");
                return;
            }
            List<string> rooms = comparison.Cases.Where(c => c.Result != null).SelectMany(c => c.Result.RoomNames).Distinct().ToList();
            string verdict = AcPlaces.Verdict(comparison);
            if (verdict != "") table.Text(verdict, "title");
            Row("Average temperature and air speed", rooms.Append("Device heat").Append("Heat loss"), "quiet");
            foreach (ComparisonCase item in comparison.Cases)
            {
                if (item.Result is not { } r)
                {
                    bool running = !comparison.Finished && comparison.Cases[comparison.Current] == item;
                    Row(item.Name, new[] { item.Problem ?? (running ? "Running..." : comparison.Finished ? "Not run" : "Waiting") });
                    continue;
                }
                Row(item.Name, rooms.Select(room =>
                {
                    int i = Array.IndexOf(r.RoomNames, room);
                    return i < 0 ? "" : $"{r.Rooms[i].Mean:F1} °C, {r.Rooms[i].MeanSpeed:F2} m/s";
                }).Append($"{r.Delivered / 3.6e6:F3} kWh").Append($"{r.HeatLoss:F0} W"), Use(item));
            }
        }

        /// <summary>A button that puts the unit where this case had it, once nothing runs any more.</summary>
        Button Use(ComparisonCase item)
        {
            if (item.Unit == null || !app.Comparison.Finished) return null;
            return new Button(() =>
            {
                if (app.Session.Do(a => AcPlaces.Put(a, item.UnitIndex, item.Unit))) done = $"The air conditioner now hangs at place {item.Name}. Undo is in Edit.";
                else problem = app.Session.Problem;
                Build();
            }) { text = "Use this place", focusable = false };
        }

        void Row(string name, IEnumerable<string> cells, params string[] classes) => Row(name, cells, null, classes);

        void Row(string name, IEnumerable<string> cells, Button button, params string[] classes)
        {
            VisualElement row = table.Put(new VisualElement(), "row");
            row.Text(name, classes.Append("cell").Append("cell-name").ToArray());
            foreach (string text in cells) row.Text(text, classes.Append("cell").ToArray());
            VisualElement end = row.Put(new VisualElement(), "use");
            if (button != null) end.Put(button, "choice");
        }

        // ---- Places for the air conditioner ----

        void BuildPlaces()
        {
            Apartment a = app.Apartment;
            places.RemoveAll(p => ApartmentEdit.RoomAt(app.Layout, new Vector2(p.x, p.z)) < 0);
            unit = Mathf.Clamp(unit, 0, Mathf.Max(0, a.airConditioners.Count - 1));
            settings.Text("Click on walls where the unit could hang. Every place is tried, and also where it is now.", "quiet", "block");
            if (a.airConditioners.Count > 1)
                settings.Pick("Unit", a.airConditioners.Select(x => x.name), unit, i => { unit = i; Build(); });
            else if (a.airConditioners.Count == 0)
                settings.Text("This apartment has no unit yet, so a common one is used.", "quiet", "block");
            AirConditioner model = AcPlaces.Model(a, unit);
            if (a.airConditioners.Count > 0) Mark("Now", model.position);
            for (int i = 0; i < places.Count; i++)
            {
                int index = i;
                VisualElement row = settings.Put(new VisualElement(), "row");
                string where = app.Layout[ApartmentEdit.RoomAt(app.Layout, new Vector2(places[i].x, places[i].z))].Source.name;
                row.Text($"{i + 1} ({where})", "cell", "cell-name");
                row.Put(new Button(() => { places.RemoveAt(index); Build(); }) { text = "Remove", focusable = false }, "choice");
                Mark($"{i + 1}", new Vector3(places[i].x, model.position.y, places[i].z));
            }
            if (places.Count < AcPlaces.Most)
                settings.Press("Suggest places on outer walls", () =>
                {
                    int before = places.Count;
                    foreach (Vector3 place in AcPlaces.Suggest(a, model)) if (places.Count < 4) Add(place, false);
                    if (places.Count == before) problem = "No other outer wall has enough free space.";
                    Build();
                });
        }

        void Add(Vector3 point, bool explain)
        {
            Apartment a = app.Apartment;
            AirConditioner model = AcPlaces.Model(a, unit);
            try
            {
                if (places.Count >= AcPlaces.Most) throw new LayoutException($"{AcPlaces.Most} places at a time are enough. Remove one first.");
                AirConditioner there = AcPlaces.At(a, model, point);
                if (a.airConditioners.Count > 0 && AcPlaces.Same(there, model) || places.Any(p => AcPlaces.Same(there, AcPlaces.At(a, model, p))))
                    throw new LayoutException("This place is nearly the same as one that is marked already.");
                places.Add(ApartmentEdit.Middle(there));
                problem = "";
            }
            catch (LayoutException e)
            {
                if (explain) problem = e.Message;
            }
        }

        void Mark(string text, Vector3 place) => marks.Add((tags.Text(text, "tag", "mark"), place));

        void ClearMarks()
        {
            foreach ((Label label, _) in marks) label.RemoveFromHierarchy();
            marks.Clear();
        }

        public void Tick(Ray ray, bool overPanel, IPanel panel, Camera camera)
        {
            if (!shown) return;
            foreach ((Label label, Vector3 place) in marks) label.PlaceAt(panel, place, camera);
            bool idle = app.Comparison is not { Finished: false };
            if (Input.GetMouseButtonDown(0)) pressed = overPanel ? Vector3.negativeInfinity : Input.mousePosition;
            if (Input.GetMouseButtonUp(0) && !overPanel && idle && kind == 0 && (Input.mousePosition - pressed).magnitude < 5 &&
                AcPlaces.Clicked(app.Apartment, app.Layout, ray) is { } point)
            {
                Add(point, true);
                Build();
            }
            if (progress == null || app.Comparison is not { Finished: false } c) return;
            float part = (c.Current + Mathf.Clamp01((float)app.SimulatedTime / c.Seconds)) / c.Cases.Count, spent = Time.realtimeSinceStartup - started;
            string left = spent < 5 || part < 0.01f ? "" : $"\nAbout {Mathf.Max(1, Mathf.RoundToInt(spent * (1 - part) / part / 60))} min left";
            progress.text = $"Case {c.Current + 1} of {c.Cases.Count}: {c.Cases[c.Current].Name}\n" +
                            $"{HistoryGraph.Clock(app.SimulatedTime)} of {HistoryGraph.Clock(c.Seconds)}{left}";
        }
    }
}
