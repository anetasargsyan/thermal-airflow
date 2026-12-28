using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    /// <summary>A thermometer at a fixed place in a room.</summary>
    [Serializable]
    public sealed class Sensor
    {
        public string name = "Sensor";
        public Vector3 position;
    }

    public struct RoomReading { public float Mean, Lowest, Highest, MeanSpeed; }

    public struct PointReading
    {
        /// <summary>False when the point is inside something solid or outside the grid.</summary>
        public bool Valid;
        public Vector3 Velocity;
        public float Temperature;
    }

    public sealed class Reading
    {
        public double Time;
        public RoomReading[] Rooms;
        public PointReading[] Points;
    }

    /// <summary>Measures rooms and points on the GPU and reads back only the results.</summary>
    public sealed class Measurements : IDisposable
    {
        const int Group = 64, MostPoints = 64;

        readonly ComputeShader shader;
        readonly GridBuffers buffers;
        readonly ComputeBuffer cells, ranges, groups, readings, points, results;
        readonly int[] roomCells, groupRoom;
        readonly int reduce, write, read;

        public Measurements(ComputeShader shader, GridBuffers buffers, int rooms)
        {
            this.shader = shader;
            this.buffers = buffers;
            reduce = shader.FindKernel("ReduceCells");
            write = shader.FindKernel("WriteResults");
            read = shader.FindKernel("ReadPoints");
            var byRoom = new List<uint>[rooms];
            for (int i = 0; i < rooms; i++) byRoom[i] = new List<uint>();
            VoxelGrid grid = buffers.Grid;
            for (int i = 0; i < grid.Count; i++) if (grid.Kind(i) == CellKind.Air) byRoom[grid.Zone(i)].Add((uint)i);
            roomCells = byRoom.Select(r => r.Count).ToArray();

            var first = new List<uint>();
            var second = new List<uint>();
            var owner = new List<int>();
            uint start = 0;
            for (int room = 0; room < rooms; room++)
            {
                uint firstRange = (uint)first.Count / 2;
                Split(first, start, (uint)byRoom[room].Count);
                int before = second.Count / 2;
                Split(second, firstRange, (uint)first.Count / 2 - firstRange);
                for (int i = before; i < second.Count / 2; i++) owner.Add(room);
                start += (uint)byRoom[room].Count;
            }
            groupRoom = owner.ToArray();
            cells = Filled(byRoom.SelectMany(c => c).ToArray(), 4, 1);
            ranges = Filled(first.ToArray(), 8, 2);
            groups = Filled(second.ToArray(), 8, 2);
            readings = new ComputeBuffer(ranges.count, 16);
            points = new ComputeBuffer(MostPoints, 4);
            results = new ComputeBuffer(groupRoom.Length + MostPoints, 16);
        }

        static void Split(List<uint> into, uint start, uint count)
        {
            for (uint i = 0; i < count; i += Group)
            {
                into.Add(start + i);
                into.Add(Math.Min(Group, count - i));
            }
        }

        static ComputeBuffer Filled(uint[] data, int stride, int perItem)
        {
            var buffer = new ComputeBuffer(Mathf.Max(1, data.Length / perItem), stride);
            if (data.Length > 0) buffer.SetData(data);
            return buffer;
        }

        bool[] Dispatch(IReadOnlyList<Vector3> places)
        {
            VoxelGrid grid = buffers.Grid;
            var valid = new bool[Mathf.Min(places.Count, MostPoints)];
            var index = new uint[MostPoints];
            for (int i = 0; i < valid.Length; i++)
            {
                Vector3Int c = grid.WorldToCell(places[i]);
                if (!grid.Contains(c)) continue;
                index[i] = (uint)grid.Index(c.x, c.y, c.z);
                valid[i] = grid.Kind((int)index[i]) == CellKind.Air;
            }
            points.SetData(index);

            buffers.SetGrid(shader);
            shader.SetInt("_RangeCount", ranges.count);
            shader.SetBuffer(reduce, "_State", buffers.State);
            shader.SetBuffer(reduce, "_RoomCells", cells);
            shader.SetBuffer(reduce, "_Ranges", ranges);
            shader.SetBuffer(reduce, "_ReadingsOut", readings);
            shader.Dispatch(reduce, (ranges.count + 63) / 64, 1, 1);
            shader.SetInt("_RangeCount", groupRoom.Length);
            shader.SetBuffer(write, "_Ranges", groups);
            shader.SetBuffer(write, "_Readings", readings);
            shader.SetBuffer(write, "_Results", results);
            shader.Dispatch(write, (groupRoom.Length + 63) / 64, 1, 1);
            if (valid.Length == 0) return valid;
            shader.SetInt("_PointCount", valid.Length);
            shader.SetInt("_FirstPoint", groupRoom.Length);
            shader.SetBuffer(read, "_State", buffers.State);
            shader.SetBuffer(read, "_Points", points);
            shader.SetBuffer(read, "_Results", results);
            shader.Dispatch(read, 1, 1, 1);
            return valid;
        }

        Reading Unpack(Vector4[] data, bool[] valid, double time)
        {
            var rooms = new RoomReading[roomCells.Length];
            var sums = new double[roomCells.Length];
            var speeds = new double[roomCells.Length];
            for (int i = 0; i < rooms.Length; i++) (rooms[i].Lowest, rooms[i].Highest) = (float.MaxValue, float.MinValue);
            for (int i = 0; i < groupRoom.Length; i++)
            {
                ref RoomReading room = ref rooms[groupRoom[i]];
                sums[groupRoom[i]] += data[i].x;
                room.Lowest = Mathf.Min(room.Lowest, data[i].y);
                room.Highest = Mathf.Max(room.Highest, data[i].z);
                speeds[groupRoom[i]] += data[i].w;
            }
            for (int i = 0; i < rooms.Length; i++)
            {
                rooms[i].Mean = (float)(sums[i] / Math.Max(1, roomCells[i]));
                rooms[i].MeanSpeed = (float)(speeds[i] / Math.Max(1, roomCells[i]));
            }
            var found = new PointReading[valid.Length];
            for (int i = 0; i < found.Length; i++)
            {
                Vector4 value = data[groupRoom.Length + i];
                found[i] = new PointReading { Valid = valid[i], Velocity = value, Temperature = value.w };
            }
            return new Reading { Time = time, Rooms = rooms, Points = found };
        }

        /// <summary>Measures without stalling. The callback gets null if the read failed.</summary>
        public void Request(IReadOnlyList<Vector3> places, double time, Action<Reading> done)
        {
            bool[] valid = Dispatch(places);
            AsyncGPUReadback.Request(results, r => done(r.hasError ? null : Unpack(r.GetData<Vector4>().ToArray(), valid, time)));
        }

        /// <summary>Waits for the GPU. For tests in the Editor.</summary>
        public Reading Read(IReadOnlyList<Vector3> places, double time = 0)
        {
            bool[] valid = Dispatch(places);
            var data = new Vector4[results.count];
            results.GetData(data);
            return Unpack(data, valid, time);
        }

        public void Dispose()
        {
            foreach (ComputeBuffer buffer in new[] { cells, ranges, groups, readings, points, results }) buffer.Release();
        }
    }

    /// <summary>
    /// Values over simulated time. When it fills up it drops every second entry and records half as often, so it always
    /// covers the whole run.
    /// </summary>
    public sealed class History
    {
        public readonly int Capacity;
        public readonly List<double> Times = new();
        public readonly List<float[]> Values = new();
        public double Interval { get; private set; }

        public History(double interval = 1, int capacity = 400)
        {
            Interval = interval;
            Capacity = capacity;
        }

        public void Add(double time, float[] values)
        {
            if (Times.Count > 0 && time < Times[^1] + Interval * 0.999) return;
            Times.Add(time);
            Values.Add(values);
            if (Times.Count < Capacity) return;
            for (int i = Times.Count / 2 - 1; i >= 0; i--)
            {
                Times.RemoveAt(i * 2 + 1);
                Values.RemoveAt(i * 2 + 1);
            }
            Interval *= 2;
        }
    }
}
