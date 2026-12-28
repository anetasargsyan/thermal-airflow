using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace ThermalAirflow
{
    /// <summary>Runs several cases one after another and puts their results side by side.</summary>
    public sealed class ComparePanel
    {
        static readonly string[] Kinds = { "Outdoor temperature", "AC size", "Doors open or closed", "Second AC unit", "Saved scenarios" };
        static readonly int[] Minutes = { 2, 10, 30, 60 };

        readonly SimulatorApp app;
        readonly ScenarioStore store;
        readonly VisualElement settings, table;
        readonly HashSet<string> chosen = new();
        Label progress;
        int kind, minutes = 1;
        string problem = "";

        public ComparePanel(SimulatorApp app, VisualElement root, ScenarioStore store)
        {
            this.app = app;
            this.store = store;
            settings = root.Put(new ScrollView(), "panel", "right");
            table = root.Put(new ScrollView(), "panel", "bottom", "results");
            app.ComparisonChanged += Build;
        }

        public void Dispose() => app.ComparisonChanged -= Build;

        public void Show(bool visible)
        {
            settings.Show(visible);
            table.Show(visible);
            if (visible) Build();
        }

        void Build()
        {
            settings.Clear();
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
            }
            BuildTable();
        }

        void Run()
        {
            problem = "";
            try
            {
                List<ComparisonCase> cases = kind < Kinds.Length - 1
                    ? Comparison.Variants(app.Apartment, (ComparisonKind)kind)
                    : chosen.OrderBy(n => n).Select(n => new ComparisonCase { Name = n, Apartment = ScenarioFile.Read(store.Read(n)).apartment }).ToList();
                if (cases.Count < 2) throw new LayoutException("Choose at least two scenarios.");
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
            Row("Average air temperature", rooms.Append("Device heat").Append("Heat loss"), "quiet");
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
                    return i < 0 ? "" : $"{r.Rooms[i].Mean:F1} °C";
                }).Append($"{r.Delivered / 3.6e6:F3} kWh").Append($"{r.HeatLoss:F0} W"));
            }
        }

        void Row(string name, IEnumerable<string> cells, params string[] classes)
        {
            VisualElement row = table.Put(new VisualElement(), "row");
            row.Text(name, classes.Append("cell").Append("cell-name").ToArray());
            foreach (string text in cells) row.Text(text, classes.Append("cell").ToArray());
        }

        public void Tick()
        {
            if (progress == null || app.Comparison is not { Finished: false } c) return;
            progress.text = $"Case {c.Current + 1} of {c.Cases.Count}: {c.Cases[c.Current].Name}\n" +
                            $"{HistoryGraph.Clock(app.SimulatedTime)} of {HistoryGraph.Clock(c.Seconds)}";
        }
    }
}
