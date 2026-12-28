using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class WallTests
    {
        static Apartment Cold()
        {
            Apartment apartment = SampleApartment.Create();
            apartment.furniture.Clear();
            apartment.fans.Clear();
            apartment.heatSources.Clear();
            apartment.airConditioners.Clear();
            apartment.rooms[0].sides[2].pieces[1].state = OpeningState.Closed;
            apartment.outdoorTemperature = -5;
            return apartment;
        }

        sealed class WallsOnly : IDisposable
        {
            public readonly VoxelGrid Grid;
            public readonly GridBuffers Buffers;
            public readonly WallSolver Walls;

            public WallsOnly(Apartment apartment, float cell)
            {
                Grid = new VoxelGrid(ApartmentLayout.Build(apartment), apartment.furniture, cell);
                Buffers = new GridBuffers(Grid, apartment.startTemperature, apartment.outdoorTemperature);
                Walls = new WallSolver(TestRun.Shader("Walls"), Buffers, apartment);
            }

            public void Dispose()
            {
                Walls.Dispose();
                Buffers.Dispose();
            }
        }

        [Test]
        public void WallModelsKeepTheResistanceAndMass()
        {
            foreach (WallType wall in Library.Walls.Concat(Library.Slabs))
            {
                var model = new WallModel(wall);
                Assert.AreEqual(1 / wall.UValue, model.Resistance.Sum(), 1e-4f, wall.Id);
                Assert.AreEqual(wall.Layers.Sum(l => l.Thickness * l.Material.Density * l.Material.SpecificHeat),
                    model.Capacity.Sum(), 50f, wall.Id);
            }
        }

        [Test]
        public void SteadyHeatLossIsAreaTimesUTimesDifference([Values(0.1f, 0.2f)] float cell)
        {
            Apartment apartment = Cold();
            using var test = new WallsOnly(apartment, cell);
            for (int i = 0; i < 20; i++) test.Walls.SolveColumns(3600);
            float[] losses = test.Walls.ReadLosses();
            float total = 0, expectedTotal = 0;
            for (int i = 0; i < losses.Length; i++)
            {
                Surface s = test.Grid.Surfaces[i];
                OtherSide other = s.IsFloor ? s.Room.Source.below : s.IsCeiling ? s.Room.Source.above : s.Piece.Source.otherSide;
                float u = s.IsFloor ? Library.Slab(s.Room.Source.floor).UValue
                    : s.IsCeiling ? Library.Slab(s.Room.Source.ceiling).UValue : s.Piece.UValue;
                float expected = other == OtherSide.Room ? 0 : u * s.Area * (20 - apartment.TemperatureOf(other));
                Assert.AreEqual(expected, losses[i], Mathf.Abs(expected) * 0.01f + 0.05f);
                total += losses[i];
                expectedTotal += expected;
            }
            TestContext.WriteLine($"{total:F0} W, formula {expectedTotal:F0} W");
        }

        /// <summary>
        /// The room suddenly gets 20 °C warmer. Compares heat entering the wall with a separate calculation that uses
        /// 2 mm slices and tiny steps.
        /// </summary>
        [TestCase("E1")]
        [TestCase("E2")]
        [TestCase("I2")]
        public void WarmingWallMatchesAFineCalculation(string id)
        {
            WallType wall = Library.Wall(id);
            Room room = TestRun.Box("Room", 0, 2, 2);
            foreach (Side side in room.sides) side.pieces[0].wall = id;
            Apartment apartment = TestRun.Insulated(room);
            apartment.startTemperature = apartment.outdoorTemperature = 0;
            using var test = new WallsOnly(apartment, 0.2f);
            var state = new Vector4[test.Grid.Count];
            Array.Fill(state, new Vector4(0, 0, 0, 20));
            test.Buffers.State.SetData(state);
            int surface = test.Grid.Surfaces.FindIndex(s => s.Piece != null);

            var fine = new FineWall(wall);
            double coarseHeat = 0, fineHeat = 0;
            for (int minute = 1; minute <= 360; minute++)
            {
                test.Walls.SolveColumns(60);
                coarseHeat += test.Walls.ReadLosses()[surface] / test.Grid.Surfaces[surface].Area * 60;
                fineHeat += fine.Advance(60, 20, 0);
                if (minute is 60 or 360)
                {
                    TestContext.WriteLine($"{id} after {minute / 60} h: {coarseHeat / 1000:F0} kJ/m², fine {fineHeat / 1000:F0}");
                    Assert.AreEqual(fineHeat, coarseHeat, fineHeat * 0.05);
                }
            }
        }

        sealed class FineWall
        {
            readonly double[] temperature, capacity, conductance;

            public FineWall(WallType wall)
            {
                var slices = wall.Layers.Reverse().SelectMany(l =>
                {
                    int count = Math.Max(2, Mathf.RoundToInt(l.Thickness / 0.002f));
                    return Enumerable.Repeat((r: l.Resistance / count, c: l.Thickness / count * l.Material.Density * l.Material.SpecificHeat), count);
                }).ToArray();
                temperature = new double[slices.Length];
                capacity = slices.Select(s => (double)s.c).ToArray();
                conductance = new double[slices.Length + 1];
                conductance[0] = 1 / (wall.NearSurface + slices[0].r / 2);
                for (int i = 1; i < slices.Length; i++) conductance[i] = 1 / ((slices[i - 1].r + slices[i].r) / 2);
                conductance[^1] = 1 / (slices[^1].r / 2 + wall.FarSurface);
            }

            public double Advance(double seconds, double near, double far)
            {
                double limit = double.MaxValue, entered = 0;
                for (int i = 0; i < capacity.Length; i++) limit = Math.Min(limit, 0.45 * capacity[i] / (conductance[i] + conductance[i + 1]));
                int steps = (int)Math.Ceiling(seconds / limit);
                double dt = seconds / steps;
                for (int step = 0; step < steps; step++)
                {
                    double flow = conductance[0] * (near - temperature[0]);
                    entered += flow * dt;
                    for (int i = 0; i < temperature.Length; i++)
                    {
                        double next = i + 1 < temperature.Length ? temperature[i + 1] : far;
                        double onward = conductance[i + 1] * (temperature[i] - next);
                        temperature[i] += (flow - onward) * dt / capacity[i];
                        flow = onward;
                    }
                }
                return entered;
            }
        }

        [Test]
        public void HeatPassesBetweenRoomsThroughASharedWall()
        {
            Apartment apartment = TestRun.TwoRooms(OpeningState.Closed);
            using var test = new WallsOnly(apartment, 0.1f);
            var state = new Vector4[test.Grid.Count];
            for (int i = 0; i < state.Length; i++) state[i].w = test.Grid.Zone(i) == 0 ? 30 : 20;
            test.Buffers.State.SetData(state);
            for (int i = 0; i < 20; i++) test.Walls.SolveColumns(3600);
            float expected = test.Grid.Surfaces.Where(s => s.Piece?.Source.otherSide == OtherSide.Room).Sum(s => s.Area * s.Piece.UValue) * 10;
            float gained = test.Walls.ReadHeatIntoZone(1);
            TestContext.WriteLine($"{gained:F1} W into the cooler room, formula {expected:F1} W");
            Assert.AreEqual(expected, gained, expected * 0.02f);
        }

        [Test]
        public void InsulationSlowsCooling()
        {
            float Cooled(string wall)
            {
                Room room = TestRun.Box("Room", 0, 3, 4);
                foreach (Side side in room.sides) side.pieces[0].wall = wall;
                Apartment apartment = TestRun.Insulated(room);
                apartment.outdoorTemperature = -10;
                using var run = new TestRun(apartment, 0.2f);
                return run.Advance(120).MeanTemperature;
            }

            float bare = Cooled("E1"), insulated = Cooled("E2");
            TestContext.WriteLine($"after 2 min at -10 °C: brick {bare:F2} °C, insulated {insulated:F2} °C");
            Assert.Greater(insulated, bare + 0.5f);
        }

        [Test]
        public void TiltedWindowLosesMoreHeatThanAClosedOne()
        {
            Apartment apartment = Cold();
            float Loss(OpeningState state)
            {
                apartment.rooms[0].sides[1].pieces[1].state = state;
                using var test = new WallsOnly(apartment, 0.1f);
                test.Walls.SolveColumns(1);
                return test.Walls.ReadLosses()[test.Grid.Surfaces.FindIndex(s =>
                    s.Piece?.Opening != null && s.Piece.Source == apartment.rooms[0].sides[1].pieces[1])];
            }

            float closed = Loss(OpeningState.Closed), tilted = Loss(OpeningState.Tilted);
            // 0.2 × 0.215 m² × √(9.81 × 1.4 × 25 / 283) = 0.0474 m³/s, times 1206 J/m³K times 25 °C.
            TestContext.WriteLine($"closed {closed:F0} W, tilted {tilted:F0} W");
            Assert.AreEqual(89, closed, 1);
            Assert.AreEqual(1428, tilted - closed, 20);
        }
    }
}
