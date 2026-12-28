using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    /// <summary>Compares the solver with exact answers, and measures how much results depend on voxel size and time step.</summary>
    public class ValidationTests
    {
        /// <summary>Only the temperature solver, in still air without walls that take up heat.</summary>
        static float[] StillAir(float cell, Func<float, float> start, float seconds, float step, float airChanges, float outdoors, out float[] heights)
        {
            Apartment apartment = TestRun.Insulated(TestRun.Box("Room", 0, 1, 1));
            var grid = new VoxelGrid(ApartmentLayout.Build(apartment), apartment.furniture, cell);
            using var buffers = new GridBuffers(grid, 20, 20);
            var state = new Vector4[grid.Count];
            Vector3Int middle = grid.WorldToCell(new Vector3(0.5f, 0.5f, 0.5f));
            int[] column = Enumerable.Range(0, grid.Size.y).Select(y => grid.Index(middle.x, y, middle.z)).Where(i => grid.Kind(i) == CellKind.Air).ToArray();
            int layer = grid.Size.x * grid.Size.y, bottom = column[0] % layer / grid.Size.x;
            for (int i = 0; i < state.Length; i++) state[i].w = start((i % layer / grid.Size.x - bottom + 0.5f) / column.Length);
            buffers.State.SetData(state);
            var solver = new TemperatureSolver(TestRun.Shader("Temperature"), buffers, 20) { AirChangesPerHour = airChanges, Outdoors = outdoors };
            int steps = Mathf.RoundToInt(seconds / step);
            for (int i = 0; i < steps; i++) solver.MoveHeat(step);
            buffers.State.GetData(state);
            heights = column.Select((_, i) => (i + 0.5f) / column.Length).ToArray();
            return column.Select(i => state[i].w).ToArray();
        }

        /// <summary>Warm air above cold air doesn't move, so heat spreads by diffusion alone and has an exact solution.</summary>
        static (float exact, float found) Diffusion(float cell)
        {
            const float hours = 4;
            float[] t = StillAir(cell, h => 20 - 5 * Mathf.Cos(Mathf.PI * h), hours * 3600, 5, 0, 20, out float[] heights);
            float length = heights.Length * cell;
            float exact = 5 * Mathf.Exp(-2.1e-5f * Mathf.PI * Mathf.PI / (length * length) * hours * 3600);
            float found = -2f / t.Length * t.Select((v, i) => (v - 20) * Mathf.Cos(Mathf.PI * heights[i])).Sum();
            return (exact, found);
        }

        [Test]
        public void HeatSpreadsThroughStillAirAtTheKnownRate([Values(0.05f, 0.1f, 0.2f)] float cell)
        {
            (float exact, float found) = Diffusion(cell);
            TestContext.WriteLine($"{cell * 100:F0} cm: {found:F4} °C left of 5, exact {exact:F4}");
            Assert.AreEqual(5 - exact, 5 - found, (5 - exact) * 0.02f);
        }

        [Test]
        public void LeaksReplaceAirAtTheKnownRate()
        {
            float found = StillAir(0.2f, _ => 20, 3600, 0.1f, 0.5f, 0, out _)[0], exact = 20 * Mathf.Exp(-0.5f);
            TestContext.WriteLine($"{found:F3} °C after an hour, exact {exact:F3}");
            Assert.AreEqual(exact, found, 0.05f);
        }

        // ---- The report. Takes minutes, so it only runs when asked for by name. ----

        static readonly StringBuilder report = new();

        static void Line(string text)
        {
            report.AppendLine(text);
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/validation.md", report.ToString());
        }

        sealed class Outcome
        {
            public float[] Rooms, Points, Speeds;
            public float Loss, Delivered, Divergence, WorstDivergence, Step;
            public double Seconds, FailedAt = -1;
        }

        /// <summary>Runs an apartment and averages its last part, because moving air never settles completely.</summary>
        static Outcome Run(Apartment apartment, float cell, float seconds, float average, float longest = 1, int iterations = 30)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using var run = new TestRun(apartment, cell, apartment.fans.ToArray());
            SimulationRunner runner = run.Runner;
            runner.PressureIterations = iterations;
            List<Vector3> places = apartment.sensors.Select(s => s.position).ToList();
            var o = new Outcome { Rooms = new float[apartment.rooms.Count], Speeds = new float[apartment.rooms.Count], Points = new float[places.Count] };
            int samples = 0, steps = 0;
            double next = seconds - average;
            while (runner.Time < seconds - 1e-4)
            {
                runner.Advance((float)Math.Min(longest, seconds - runner.Time));
                steps++;
                if (runner.Failed) return new Outcome { FailedAt = runner.Time };
                o.WorstDivergence = Mathf.Max(o.WorstDivergence, runner.Stats.RmsDivergence);
                if (runner.Time < next) continue;
                next += 1;
                samples++;
                Reading r = runner.Measurements.Read(places, runner.Time);
                for (int i = 0; i < o.Rooms.Length; i++) { o.Rooms[i] += r.Rooms[i].Mean; o.Speeds[i] += r.Rooms[i].MeanSpeed; }
                for (int i = 0; i < o.Points.Length; i++) o.Points[i] += r.Points[i].Temperature;
                o.Loss += runner.Walls.ReadLosses().Sum();
                o.Divergence += runner.ReadStats().RmsDivergence;
            }
            foreach (float[] a in new[] { o.Rooms, o.Points, o.Speeds }) for (int i = 0; i < a.Length; i++) a[i] /= samples;
            o.Loss /= samples;
            o.Divergence /= samples;
            o.Delivered = runner.Devices.ReadStatus().Sum(d => d.Delivered) / 1000;
            o.Step = seconds / steps * 1000;
            o.Seconds = clock.Elapsed.TotalSeconds;
            return o;
        }

        static string Row(string name, Outcome o) => o.FailedAt >= 0 ? $"| {name} | unstable after {o.FailedAt:F1} s |" :
            $"| {name} | {o.Step:F1} ms | {string.Join(" | ", o.Rooms.Select(v => $"{v:F2}"))} | {string.Join(" | ", o.Points.Select(v => $"{v:F2}"))} | " +
            $"{string.Join(" | ", o.Speeds.Select(v => $"{v:F3}"))} | {o.Loss:F0} W | {o.Delivered:F0} kJ | {o.Divergence:E1}, worst {o.WorstDivergence:E1} | {o.Seconds:F0} s |";

        static void Head(string title)
        {
            Line($"\n## {title}\n");
            Line("| Case | Step | Main °C | Bedroom °C | Small °C | Main sensor | Bedroom sensor | Small sensor | Main m/s | Bedroom m/s | Small m/s | Loss | Delivered | Divergence 1/s | Took |");
            Line("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        }

        [Test, Explicit, Timeout(3600000)]
        public void ReportAnalytic()
        {
            Line("## Diffusion in still air, 4 h\n");
            foreach (float cell in new[] { 0.2f, 0.1f, 0.05f })
            {
                (float exact, float found) = Diffusion(cell);
                Line($"- {cell * 100:F0} cm: {found:F4} °C left of 5, exact {exact:F4}, error of the change {(exact - found) / (5 - exact) * 100:F2}%");
            }
            Line("\n## Energy in a heated insulated room, 1000 W for 5 min\n");
            foreach (float cell in new[] { 0.2f, 0.1f })
            {
                Apartment apartment = TestRun.Insulated(TestRun.Box("Room", 0, 3, 4));
                apartment.heatSources.Add(new HeatSource { position = new Vector3(1.3f, 0.1f, 1.8f), size = Vector3.one * 0.4f, watts = 1000 });
                using var run = new TestRun(apartment, cell);
                run.Advance(300);
                double air = run.Heat(20) / 1000, walls = run.HeatLost / 1000;
                Line($"- {cell * 100:F0} cm: {air:F1} kJ in the air, {walls:F1} kJ into the walls, sum {air + walls:F2} of 300 kJ, error {(air + walls - 300) / 3:F3}%");
            }
        }

        [Test, Explicit, Timeout(3600000)]
        public void ReportTimeStep()
        {
            Head("Time step, 20 cm, 5 min");
            float normal = 0;
            foreach (float part in new[] { 1f, 0.5f, 0.25f })
            {
                Outcome o = Run(SampleApartment.Create(), 0.2f, 300, 60, part == 1 ? 1 : normal * part);
                if (part == 1) normal = o.Step / 1000;
                Line(Row($"{part:F2} of the normal step", o));
            }
        }

        [Test, Explicit, Timeout(3600000)]
        public void ReportPressure()
        {
            Head("Pressure solve, 20 cm, 5 min");
            foreach (int iterations in new[] { 15, 20, 30, 90 }) Line(Row($"{iterations} pass pairs", Run(SampleApartment.Create(), 0.2f, 300, 60, 1, iterations)));
            Head("Pressure solve, 10 cm, 1 min");
            foreach (int iterations in new[] { 15, 20, 30, 90 }) Line(Row($"{iterations} pass pairs", Run(SampleApartment.Create(), 0.1f, 60, 20, 1, iterations)));
        }

        [Test, Explicit, Timeout(3600000)]
        public void ReportGrid()
        {
            Head("Same case twice, 20 cm, 1 min");
            for (int i = 1; i <= 2; i++) Line(Row($"Run {i}", Run(SampleApartment.Create(), 0.2f, 60, 20)));
            Head("Voxel size, 5 min");
            foreach (float cell in new[] { 0.2f, 0.1f }) Line(Row($"{cell * 100:F0} cm", Run(SampleApartment.Create(), cell, 300, 60)));
            Head("Voxel size, 1 min");
            foreach (float cell in new[] { 0.2f, 0.1f, 0.05f }) Line(Row($"{cell * 100:F0} cm", Run(SampleApartment.Create(), cell, 60, 20)));
        }

        [Test, Explicit, Timeout(3600000)]
        public void ReportDevices()
        {
            Line("\n## Devices over time\n");
            foreach (float cell in new[] { 0.2f, 0.1f, 0.05f })
            {
                Apartment apartment = SampleApartment.Create();
                using var run = new TestRun(apartment, cell, apartment.fans.ToArray());
                foreach (DeviceStatus _ in run.Devices.ReadStatus()) { }
                BoundsInt box = apartment.airConditioners[0].Cells(run.Grid);
                Line($"{cell} m: AC cells {box.size}, bottom {run.Grid.Origin.y + box.yMin * cell:F2} m, top {run.Grid.Origin.y + box.yMax * cell:F2} m");
                for (int t = 0; t < 12; t++)
                {
                    run.Advance(5);
                    Line($"- {run.Runner.Time:F0} s: " + string.Join("; ", run.Devices.ReadStatus().Select(d => $"{d.Power:F0} W, senses {d.Sensed:F2}, blows {d.Supply:F1}, {d.Delivered / 1000:F1} kJ")) + $"; walls {run.Walls.ReadLosses().Sum():F0} W");
                }
            }
        }
    }
}
