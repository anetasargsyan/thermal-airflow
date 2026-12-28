using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class AirflowTests
    {
        static Room Box(string name, float x, float width, float depth) => new()
        {
            name = name,
            origin = new Vector2(x, 0),
            sides =
            {
                new Side(Piece.Wall("E2", depth)), new Side(Piece.Wall("E2", width)),
                new Side(Piece.Wall("E2", depth)), new Side(Piece.Wall("E2", width))
            }
        };

        static Apartment TwoRooms(OpeningState door)
        {
            Room left = Box("Left", 0, 3, 4), right = Box("Right", 3.1f, 3, 4);
            Piece opening = Piece.Opening("Door_Interior_White", OtherSide.Room);
            opening.state = door;
            left.sides[2] = new Side(Piece.Wall("I2", 1.6f, OtherSide.Room), opening, Piece.Wall("I2", 1.6f, OtherSide.Room));
            right.sides[0] = Side.Shared(4);
            return new Apartment { rooms = { left, right } };
        }

        sealed class Run : System.IDisposable
        {
            public readonly VoxelGrid Grid;
            public readonly GridBuffers Buffers;
            public readonly AirflowSolver Solver;
            public Vector4[] State;
            public float Time;

            public Run(Apartment apartment, float cell, params Fan[] fans)
            {
                Grid = new VoxelGrid(ApartmentLayout.Build(apartment), apartment.furniture, cell);
                Buffers = new GridBuffers(Grid, 20);
                var faces = new List<FixedFace>();
                foreach (Fan fan in fans) fan.AddFaces(Grid, faces);
                Solver = new AirflowSolver(
                    AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Simulator/Shaders/Airflow.compute"), Buffers, faces);
            }

            public FieldStats Advance(float seconds)
            {
                float end = Time + seconds;
                FieldStats stats = Solver.ReadStats();
                while (Time < end - 1e-4f)
                {
                    float dt = Mathf.Min(Solver.TimeStep(stats.MaxOutflow), end - Time);
                    Solver.Step(dt);
                    Time += dt;
                    stats = Solver.ReadStats();
                }
                State = new Vector4[Grid.Count];
                Buffers.State.GetData(State);
                return stats;
            }

            public Vector3 Speed(Vector3 position)
            {
                Vector3Int c = Grid.WorldToCell(position);
                Vector3 low = State[Grid.Index(c.x, c.y, c.z)];
                return (low + new Vector3(State[Grid.Index(c.x + 1, c.y, c.z)].x, State[Grid.Index(c.x, c.y + 1, c.z)].y,
                    State[Grid.Index(c.x, c.y, c.z + 1)].z)) / 2;
            }

            public void Dispose()
            {
                Solver.Dispose();
                Buffers.Dispose();
            }
        }

        static Fan AcrossTheLeftRoom => new()
            { position = new Vector3(1.5f, 1.2f, 0.8f), direction = Vector3.forward, radius = 0.25f, flow = 1200 };

        [Test]
        public void StillAirStaysStill()
        {
            using var run = new Run(TwoRooms(OpeningState.Open), 0.1f);
            Assert.AreEqual(0, run.Advance(2).MaxSpeed);
        }

        [Test]
        public void SealedRoomStaysSealed([Values(0.1f, 0.2f)] float cell)
        {
            using var run = new Run(TwoRooms(OpeningState.Closed), cell, AcrossTheLeftRoom);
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
                    Assert.AreEqual(0, ((Vector3)run.State[i]).magnitude, "The closed room next door stays still");
                for (int axis = 0; axis < 3; axis++)
                    if (!grid.IsOpen(x, y, z, axis * 2))
                        Assert.AreEqual(0, run.State[i][axis], "Nothing crosses a wall");
            }
        }

        [Test]
        public void VolumeIsConserved()
        {
            using var run = new Run(TwoRooms(OpeningState.Open), 0.1f, AcrossTheLeftRoom);
            FieldStats stats = run.Advance(20);
            TestContext.WriteLine($"rms divergence {stats.RmsDivergence:E2} 1/s, max {stats.MaxDivergence:E2}, max speed {stats.MaxSpeed:F2} m/s");
            Assert.AreEqual(0, stats.Invalid);
            // Compared with the rate at which a cell in the jet exchanges its air, about max speed / cell size.
            Assert.Less(stats.RmsDivergence, 0.002f * stats.MaxSpeed / 0.1f);
            Assert.Less(stats.MaxSpeed, 3 * run.Solver.MaxDeviceSpeed, "Speed doesn't run away");
        }

        [Test]
        public void DoorwayCarriesAirBothWaysInBalance()
        {
            using var run = new Run(TwoRooms(OpeningState.Open), 0.1f,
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
            Apartment apartment = new() { rooms = { Box("Room", 0, 4, 6) } };
            Fan Fan() => new() { position = new Vector3(2f, 1.2f, 1f), direction = Vector3.forward, radius = 0.3f, flow = 1500 };
            float free;
            using (var clear = new Run(apartment, 0.1f, Fan()))
            {
                clear.Advance(15);
                free = clear.Speed(new Vector3(2f, 1.2f, 3.4f)).z;
            }
            apartment.furniture.Add(new Furniture { position = new Vector3(1.5f, 0, 2.5f), size = new Vector3(1, 2, 0.5f) });
            using var run = new Run(apartment, 0.1f, Fan());
            run.Advance(15);
            Vector3 behind = run.Speed(new Vector3(2f, 1.2f, 3.4f));
            float left = run.Speed(new Vector3(1.75f, 1.2f, 2.35f)).x, right = run.Speed(new Vector3(2.25f, 1.2f, 2.35f)).x;
            TestContext.WriteLine($"behind {behind.z:F2} m/s, without block {free:F2}, in front sideways {left:F2} / {right:F2}");
            Assert.Greater(free, 0.5f, "The jet carries across the room");
            Assert.Less(behind.z, free / 2, "The block shelters the air behind it");
            Assert.Less(left, 0, "Air turns left in front of the left half");
            Assert.Greater(right, 0, "and right in front of the right half");
        }
    }
}
