using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    /// <summary>Runs the full simulation in the Editor and reads the fields back.</summary>
    sealed class TestRun : IDisposable
    {
        public readonly VoxelGrid Grid;
        readonly SimulationRunner runner;
        public Vector4[] State;
        public readonly float MaxDeviceSpeed;

        public static Room Box(string name, float x, float width, float depth) => new()
        {
            name = name,
            origin = new Vector2(x, 0),
            sides =
            {
                new Side(Piece.Wall("E2", depth)), new Side(Piece.Wall("E2", width)),
                new Side(Piece.Wall("E2", depth)), new Side(Piece.Wall("E2", width))
            }
        };

        /// <summary>Two 3 × 4 m rooms joined by a door in a 10 cm wall.</summary>
        public static Apartment TwoRooms(OpeningState door)
        {
            Room left = Box("Left", 0, 3, 4), right = Box("Right", 3.1f, 3, 4);
            Piece opening = Piece.Opening("Door_Interior_White", OtherSide.Room);
            opening.state = door;
            left.sides[2] = new Side(Piece.Wall("I2", 1.6f, OtherSide.Room), opening, Piece.Wall("I2", 1.6f, OtherSide.Room));
            right.sides[0] = Side.Shared(4);
            return Insulated(left, right);
        }

        /// <summary>Everything around the rooms is as warm as they are, so nothing flows until something changes.</summary>
        public static Apartment Insulated(params Room[] rooms) => new()
        {
            rooms = rooms.ToList(), airChangesPerHour = 0,
            startTemperature = 20, outdoorTemperature = 20, neighbourTemperature = 20, unheatedTemperature = 20
        };

        public WallSolver Walls => runner.Walls;
        public DeviceSolver Devices => runner.Devices;
        public SimulationRunner Runner => runner;
        public void ApplySettings() => runner.ApplySettings();

        public static ComputeShader Shader(string name) =>
            AssetDatabase.LoadAssetAtPath<ComputeShader>($"Assets/Simulator/Shaders/{name}.compute");

        public TestRun(Apartment apartment, float cell, params Fan[] fans)
        {
            apartment.fans = fans.ToList();
            Grid = new VoxelGrid(ApartmentLayout.Build(apartment), apartment.furniture, cell, apartment.airConditioners);
            runner = new SimulationRunner(new SimulationShaders
            {
                airflow = Shader("Airflow"), temperature = Shader("Temperature"), walls = Shader("Walls"), devices = Shader("Devices"),
                measure = Shader("Measure")
            }, Grid, apartment);
            MaxDeviceSpeed = runner.MaxDeviceSpeed;
        }

        /// <summary>Heat that left the air through walls and windows since the start, in J.</summary>
        public double HeatLost;

        public FieldStats Advance(float seconds)
        {
            double end = runner.Time + seconds;
            while (runner.Time < end - 1e-4)
            {
                runner.Advance((float)(end - runner.Time));
                HeatLost += Walls.ReadLosses().Sum() * runner.LastStep;
                if (runner.Failed) break;
            }
            State = new Vector4[Grid.Count];
            runner.Buffers.State.GetData(State);
            return runner.ReadStats();
        }

        int Index(Vector3 position)
        {
            Vector3Int c = Grid.WorldToCell(position);
            return Grid.Index(c.x, c.y, c.z);
        }

        public float Temperature(Vector3 position) => State[Index(position)].w;

        public Vector3 Speed(Vector3 position)
        {
            int i = Index(position);
            int up = Grid.Size.x, forward = Grid.Size.x * Grid.Size.y;
            return ((Vector3)State[i] + new Vector3(State[i + 1].x, State[i + up].y, State[i + forward].z)) / 2;
        }

        /// <summary>Heat stored in the indoor air compared with a uniform temperature, in J.</summary>
        public double Heat(float comparedWith)
        {
            double sum = 0;
            for (int i = 0; i < Grid.Count; i++)
                if (Grid.Kind(i) == CellKind.Air) sum += State[i].w - comparedWith;
            return sum * Math.Pow(Grid.CellSize, 3) * Air.HeatCapacity;
        }

        public void Dispose() => runner.Dispose();
    }
}
