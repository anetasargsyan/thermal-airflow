using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    /// <summary>Exchanges heat between the air and everything around it, and between rooms through shared walls.</summary>
    public sealed class WallSolver : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Column
        {
            public int RoomCell, FarCell, Construction, FarSide;
            public float Area, UValue, Ventilation, Unused;
        }

        readonly ComputeShader shader;
        readonly GridBuffers buffers;
        readonly Column[] columns;
        readonly int[] columnSurface;
        readonly ComputeBuffer columnBuffer, constructions, nodes, flux, wallCells;
        readonly int solve, warm, wallCellCount;
        Vector4 farTemperatures;

        public WallSolver(ComputeShader shader, GridBuffers buffers, Apartment apartment)
        {
            this.shader = shader;
            this.buffers = buffers;
            solve = shader.FindKernel("SolveColumns");
            warm = shader.FindKernel("WarmAir");
            SetTemperatures(apartment);

            VoxelGrid grid = buffers.Grid;
            var models = new List<WallModel>();
            var modelIndex = new Dictionary<string, int>();
            int ModelFor(WallType wall)
            {
                if (modelIndex.TryGetValue(wall.Id, out int found)) return found;
                models.Add(new WallModel(wall));
                return modelIndex[wall.Id] = models.Count - 1;
            }

            var built = new List<Column>();
            var surfaces = new List<int>();
            var shared = new Dictionary<(int, int, int), int>();
            foreach (SurfaceFace face in grid.Faces)
            {
                Surface surface = grid.Surfaces[face.Surface];
                OtherSide other = surface.IsFloor ? surface.Room.Source.below
                    : surface.IsCeiling ? surface.Room.Source.above : surface.Piece.Source.otherSide;
                bool wall = surface.Piece != null;
                if (wall && other == OtherSide.Room)
                {
                    // Both rooms list their own face of a shared wall. The same position along it makes them one column.
                    int x = face.Cell % grid.Size.x, y = face.Cell / grid.Size.x % grid.Size.y, z = face.Cell / (grid.Size.x * grid.Size.y);
                    var key = (face.Surface, y, face.Direction < 2 ? z : x);
                    if (shared.TryGetValue(key, out int first) && built[first].FarCell < 0)
                    {
                        Column pair = built[first];
                        // Layers are listed from the owner's side, so the owner's cell has to be the near one.
                        bool owner = grid.Surfaces[face.Surface].Room == grid.RoomAt(face.Zone);
                        (pair.RoomCell, pair.FarCell) = owner ? (face.Cell, pair.RoomCell) : (pair.RoomCell, face.Cell);
                        built[first] = pair;
                        continue;
                    }
                    shared[key] = built.Count;
                }

                float correction = surface.GridArea > 0 ? Mathf.Clamp(surface.Area / surface.GridArea, 0.7f, 1.4f) : 1;
                var column = new Column
                {
                    RoomCell = face.Cell, FarCell = -1,
                    FarSide = other == OtherSide.Room ? -1 : (int)other,
                    Area = grid.CellSize * grid.CellSize * correction
                };
                if (surface.Piece?.Opening is { } opening)
                {
                    column.Construction = -1;
                    column.UValue = opening.UValue;
                    column.Ventilation = Ventilation(surface.Piece);
                }
                else
                {
                    column.Construction = ModelFor(wall ? surface.Piece.Wall
                        : Library.Slab(surface.IsFloor ? surface.Room.Source.floor : surface.Room.Source.ceiling));
                }
                built.Add(column);
                surfaces.Add(face.Surface);
            }
            columns = built.ToArray();
            columnSurface = surfaces.ToArray();

            columnBuffer = Filled(columns, 32);
            constructions = Filled(models.SelectMany(m => Enumerable.Range(0, WallModel.Nodes + 1)
                .Select(i => new Vector2(m.Resistance[i], i < WallModel.Nodes ? m.Capacity[i] : 0))).ToArray(), 8);
            nodes = Filled(columns.SelectMany(c => c.Construction < 0
                ? new float[WallModel.Nodes]
                : models[c.Construction].Steady(apartment.startTemperature,
                    c.FarSide >= 0 ? farTemperatures[c.FarSide] : apartment.startTemperature)).ToArray(), 4);
            flux = Filled(new Vector2[Mathf.Max(1, columns.Length)], 8);

            var entries = new Dictionary<int, List<uint>>();
            void AddEntry(int cell, int column, uint side)
            {
                if (!entries.TryGetValue(cell, out List<uint> list)) entries[cell] = list = new List<uint>();
                list.Add((uint)column << 1 | side);
            }
            for (int i = 0; i < columns.Length; i++)
            {
                AddEntry(columns[i].RoomCell, i, 0);
                if (columns[i].FarCell >= 0) AddEntry(columns[i].FarCell, i, 1);
            }
            wallCellCount = entries.Count;
            var packed = new uint[Mathf.Max(1, wallCellCount) * 8];
            int at = 0;
            foreach ((int cell, List<uint> list) in entries)
            {
                packed[at] = (uint)cell;
                packed[at + 1] = (uint)list.Count;
                for (int i = 0; i < list.Count; i++) packed[at + 2 + i] = list[i];
                at += 8;
            }
            wallCells = new ComputeBuffer(packed.Length / 4, 16);
            wallCells.SetData(packed);
        }

        static ComputeBuffer Filled<T>(T[] data, int stride) where T : struct
        {
            var buffer = new ComputeBuffer(Mathf.Max(1, data.Length), stride);
            if (data.Length > 0) buffer.SetData(data);
            return buffer;
        }

        /// <summary>
        /// Heat carried by air through a tilted window, in W/m² of window per °C^1.5. Uses the usual formula for one
        /// opening driven by the temperature difference: a third of the area times √(g·height·ΔT/T), times 0.6.
        /// </summary>
        static float Ventilation(LayoutPiece piece)
        {
            if (piece.Source.state != OpeningState.Tilted) return 0;
            float flow = 0.6f / 3f * piece.Source.FreeArea() * Mathf.Sqrt(Air.Gravity * piece.Height / 283f);
            return Air.HeatCapacity * flow / piece.Area;
        }

        /// <summary>Takes new surrounding temperatures. Walls respond over the following hours, as real ones do.</summary>
        public void SetTemperatures(Apartment apartment)
        {
            foreach (OtherSide side in Enum.GetValues(typeof(OtherSide))) farTemperatures[(int)side] = apartment.TemperatureOf(side);
        }

        public void Step(float dt)
        {
            if (columns.Length == 0) return;
            SolveColumns(dt);
            shader.SetInt("_WallCellCount", wallCellCount);
            shader.SetFloat("_CellHeat", Mathf.Pow(buffers.Grid.CellSize, 3) * Air.HeatCapacity);
            shader.SetBuffer(warm, "_WallCells", wallCells);
            shader.SetBuffer(warm, "_Flux", flux);
            shader.SetBuffer(warm, "_StateInPlace", buffers.State);
            shader.Dispatch(warm, (wallCellCount + 63) / 64, 1, 1);
        }

        /// <summary>Only the walls, leaving the air as it is. Any time step works.</summary>
        public void SolveColumns(float dt)
        {
            shader.SetFloat("_DeltaTime", dt);
            shader.SetInt("_ColumnCount", columns.Length);
            shader.SetVector("_FarTemperatures", farTemperatures);
            shader.SetBuffer(solve, "_Columns", columnBuffer);
            shader.SetBuffer(solve, "_Constructions", constructions);
            shader.SetBuffer(solve, "_Nodes", nodes);
            shader.SetBuffer(solve, "_State", buffers.State);
            shader.SetBuffer(solve, "_FluxOut", flux);
            shader.Dispatch(solve, (columns.Length + 63) / 64, 1, 1);
        }

        /// <summary>
        /// Heat leaving the indoor air through each surface in W, in the order of the grid's surface list. Heat that
        /// passes from one room to another through a shared wall counts as net loss only while the wall stores it.
        /// </summary>
        float[] PerSurface(Vector2[] values)
        {
            var result = new float[buffers.Grid.Surfaces.Count];
            for (int i = 0; i < columns.Length; i++) result[columnSurface[i]] += values[i].x + values[i].y;
            return result;
        }

        public void RequestLosses(Action<float[]> done) => AsyncGPUReadback.Request(flux, r =>
            done(r.hasError ? null : PerSurface(r.GetData<Vector2>().ToArray())));

        /// <summary>Waits for the GPU. For tests in the Editor.</summary>
        public float[] ReadLosses()
        {
            var values = new Vector2[Mathf.Max(1, columns.Length)];
            flux.GetData(values);
            return PerSurface(values);
        }

        /// <summary>Heat entering one room's air from its surroundings, in W. Waits for the GPU.</summary>
        public float ReadHeatIntoZone(int zone)
        {
            var values = new Vector2[Mathf.Max(1, columns.Length)];
            flux.GetData(values);
            float sum = 0;
            for (int i = 0; i < columns.Length; i++)
            {
                if (buffers.Grid.Zone(columns[i].RoomCell) == zone) sum -= values[i].x;
                if (columns[i].FarCell >= 0 && buffers.Grid.Zone(columns[i].FarCell) == zone) sum -= values[i].y;
            }
            return sum;
        }

        public void Dispose()
        {
            columnBuffer.Release();
            constructions.Release();
            nodes.Release();
            flux.Release();
            wallCells.Release();
        }
    }
}
