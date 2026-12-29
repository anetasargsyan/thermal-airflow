using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class AirflowTests
    {
        static Fan AcrossTheLeftRoom => new()
            { position = new Vector3(1.5f, 1.2f, 0.8f), direction = Vector3.forward, radius = 0.25f, flow = 1200 };

        [Test]
        public void StillAirStaysStill()
        {
            using var run = new TestRun(TestRun.TwoRooms(OpeningState.Open), 0.1f);
            Assert.AreEqual(0, run.Advance(2).MaxSpeed);
        }

        [Test]
        public void SealedRoomStaysSealed([Values(0.1f, 0.2f)] float cell)
        {
            using var run = new TestRun(TestRun.TwoRooms(OpeningState.Closed), cell, AcrossTheLeftRoom);
            FieldStats stats = run.Advance(10);
            Assert.AreEqual(0, stats.Invalid);
            Assert.Greater(stats.MaxSpeed, 1);
            VoxelGrid grid = run.Grid;
            for (int z = 0; z < grid.Size.z; z++)
            for (int y = 0; y < grid.Size.y; y++)
            for (int x = 0; x < grid.Size.x; x++)
            {
                int i = grid.Index(x, y, z);
                if (grid.Zone(i) == 1 && grid.Kind(i) == CellKind.Air)
                    Assert.AreEqual(0, ((Vector3)run.State[i]).magnitude, 1e-4f, "The closed room next door stays still");
                for (int axis = 0; axis < 3; axis++)
                    if (!grid.IsOpen(x, y, z, axis * 2))
                        Assert.AreEqual(0, run.State[i][axis], "Nothing crosses a wall");
            }
        }

        [Test]
        public void VolumeIsConserved()
        {
            using var run = new TestRun(TestRun.TwoRooms(OpeningState.Open), 0.1f, AcrossTheLeftRoom);
            FieldStats stats = run.Advance(20);
            TestContext.WriteLine($"rms divergence {stats.RmsDivergence:E2} 1/s, max {stats.MaxDivergence:E2}, max speed {stats.MaxSpeed:F2} m/s");
            Assert.AreEqual(0, stats.Invalid);
            // Compared with the rate at which a cell in the jet exchanges its air, about max speed / cell size.
            Assert.Less(stats.RmsDivergence, 0.002f * stats.MaxSpeed / 0.1f);
            Assert.Less(stats.MaxSpeed, 3 * run.MaxDeviceSpeed, "Speed doesn't run away");
        }

        [Test]
        public void DoorwayCarriesAirBothWaysInBalance()
        {
            using var run = new TestRun(TestRun.TwoRooms(OpeningState.Open), 0.1f,
                new Fan { position = new Vector3(2f, 1.0f, 2f), direction = Vector3.right, radius = 0.25f, flow = 1200 });
            run.Advance(20);
            float into = 0, back = 0;
            int plane = run.Grid.WorldToCell(new Vector3(3.15f, 1, 1)).x;
            for (int z = 0; z < run.Grid.Size.z; z++)
            for (int y = 0; y < run.Grid.Size.y; y++)
            {
                float flow = run.State[run.Grid.Index(plane, y, z)].x * 0.01f;
                if (flow > 0) into += flow; else back -= flow;
            }
            TestContext.WriteLine($"into {into * 3600:F0} m³/h, back {back * 3600:F0} m³/h");
            Assert.Greater(into * 3600, 200);
            Assert.Less(into * 3600, 3600, "A 1200 m³/h fan drags along some extra air, but not endlessly");
            Assert.AreEqual(into, back, into * 0.02f);
        }

        [Test]
        public void AirGoesAroundABlock()
        {
            Apartment apartment = TestRun.Insulated(TestRun.Box("Room", 0, 4, 6));
            Fan Fan() => new() { position = new Vector3(2f, 1.2f, 1f), direction = Vector3.forward, radius = 0.3f, flow = 1500 };
            float free;
            using (var clear = new TestRun(apartment, 0.1f, Fan()))
            {
                clear.Advance(15);
                free = clear.Speed(new Vector3(2f, 1.2f, 3.4f)).z;
            }
            apartment.furniture.Add(new Furniture { position = new Vector3(1.5f, 0, 2.5f), size = new Vector3(1, 2, 0.5f) });
            using var run = new TestRun(apartment, 0.1f, Fan());
            run.Advance(15);
            Vector3 behind = run.Speed(new Vector3(2f, 1.2f, 3.4f));
            float left = run.Speed(new Vector3(1.75f, 1.2f, 2.35f)).x, right = run.Speed(new Vector3(2.25f, 1.2f, 2.35f)).x;
            TestContext.WriteLine($"behind {behind.z:F2} m/s, without block {free:F2}, in front sideways {left:F2} / {right:F2}");
            Assert.Greater(free, 0.5f, "The jet carries across the room");
            Assert.Less(behind.z, free / 2, "The block shelters the air behind it");
            Assert.Less(left, 0, "Air turns left in front of the left half");
            Assert.Greater(right, 0, "and right in front of the right half");
        }

        [Test]
        public void AirMixesFreelyWhereAWallIsGone()
        {
            float Difference(bool open)
            {
                Apartment apartment = TestRun.TwoRooms(OpeningState.Open);
                if (open) ApartmentEdit.OpenWall(apartment, 0, 2);
                apartment.heatSources.Add(new HeatSource { position = new Vector3(1, 0.1f, 1.5f), watts = 1500 });
                using var run = new TestRun(apartment, 0.2f);
                Assert.AreEqual(0, run.Advance(120).Invalid);
                float Average(float left)
                {
                    float sum = 0;
                    for (int x = 0; x < 5; x++)
                    for (int y = 0; y < 5; y++)
                    for (int z = 0; z < 7; z++)
                        sum += run.Temperature(new Vector3(left + 0.3f + 0.6f * x, 0.3f + 0.5f * y, 0.3f + 0.55f * z));
                    return sum / 175;
                }
                return Average(0) - Average(3.1f);
            }
            float door = Difference(false), gone = Difference(true);
            Assert.Less(gone, door * 0.7f);
            TestContext.WriteLine($"Rooms differ by {door:F2} °C with an open door, {gone:F2} °C without the wall");
        }

        [Test]
        public void ARoomOpenToTheOutdoorsCoolsDown([Values(0.1f, 0.2f)] float cell)
        {
            Apartment apartment = TestRun.Insulated(TestRun.Box("Room", 0, 4, 3));
            apartment.outdoorTemperature = 5;
            ApartmentEdit.OpenWall(apartment, 0, 1);
            using var run = new TestRun(apartment, cell);
            Assert.AreEqual(0, run.Advance(60).Invalid);
            Assert.Less(run.Temperature(new Vector3(2, 0.5f, 1.5f)), 10);
        }
    }
}
