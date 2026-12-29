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
            public float Area, UValue, Ventilation;
            public int Heater;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Heater
        {
            public float Watts, Target, Hottest;
            public int Node, Sense0, Sense1, Sense2, Sense3;
        }

        readonly ComputeShader shader;
        readonly GridBuffers buffers;
        readonly Column[] columns;
        readonly int[] columnSurface;
        readonly ComputeBuffer columnBuffer, constructions, nodes, flux, wallCells, heaterBuffer;
        readonly Apartment apartment;
        readonly Heater[] heaters;
        /// <summary>m² of heated rectangle for each m² of heated column, because cells don't end where the rectangle does.</summary>
        readonly float[] heaterScale;
        readonly int solve, warm, wallCellCount;
        Vector4 farTemperatures;

        public WallSolver(ComputeShader shader, GridBuffers buffers, Apartment apartment)
        {
            this.shader = shader;
            this.buffers = buffers;
            this.apartment = apartment;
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
            heaters = new Heater[apartment.heatedFloors.Count];
            heaterScale = new float[heaters.Length];
            for (int h = 0; h < heaters.Length; h++)
            {
                HeatedFloor floor = apartment.heatedFloors[h];
                float heated = 0;
                int found = 0, first = 0;
                for (int i = 0; i < built.Count; i++)
                {
                    Column column = built[i];
                    if (!grid.Surfaces[surfaces[i]].IsFloor || column.Heater > 0 || !floor.Covers(CentreOf(grid, column.RoomCell))) continue;
                    if (found++ == 0) first = column.RoomCell;
                    column.Heater = h + 1;
                    built[i] = column;
                    heated += column.Area;
                    heaters[h].Node = models[column.Construction].HeatedNode;
                }
                if (found == 0) continue;
                // Floor under furniture has no column and gets no heat, as installers leave it out too.
                int cells = 0;
                for (int z = 0; z < grid.Size.z; z++)
                for (int x = 0; x < grid.Size.x; x++)
                    if (floor.Covers(grid.Centre(x, 0, z))) cells++;
                heaterScale[h] = floor.size.x * floor.size.y * found / cells / heated;
                Rect area = floor.Area;
                // A little inside, because the rectangle may reach the walls.
                Vector2 inset = Vector2.Min(Vector2.one * 0.3f, area.size / 4);
                (area.min, area.max) = (area.min + inset, area.max - inset);
                heaters[h].Sense0 = HeatedFloor.SensorCell(grid, area.min, first);
                heaters[h].Sense1 = HeatedFloor.SensorCell(grid, new Vector2(area.xMax, area.yMin), first);
                heaters[h].Sense2 = HeatedFloor.SensorCell(grid, new Vector2(area.xMin, area.yMax), first);
                heaters[h].Sense3 = HeatedFloor.SensorCell(grid, area.max, first);
            }
            heaterBuffer = new ComputeBuffer(Mathf.Max(1, heaters.Length), 32);
            ApplySettings();

            columns = built.ToArray();
            columnSurface = surfaces.ToArray();

            columnBuffer = Filled(columns, 32);
            constructions = Filled(models.SelectMany(m => Enumerable.Range(0, WallModel.Nodes + 1)
                .Select(i => new Vector2(m.Resistance[i], i < WallModel.Nodes ? m.Capacity[i] : 0))).ToArray(), 8);
            nodes = Filled(columns.SelectMany(c => c.Construction < 0
                ? new float[WallModel.Nodes]
                : StartOf(c, models[c.Construction])).ToArray(), 4);
            flux = Filled(new Vector4[Mathf.Max(1, columns.Length)], 16);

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

        IEnumerable<float> StartOf(Column column, WallModel model)
        {
            float near = apartment.startTemperature, far = column.FarSide >= 0 ? farTemperatures[column.FarSide] : near, watts = 0;
            if (column.Heater > 0 && apartment.heatedFloors[column.Heater - 1].warmAtStart)
            {
                Heater heater = heaters[column.Heater - 1];
                float total = model.Resistance.Sum(), below = model.Resistance.Skip(model.HeatedNode + 1).Sum();
                // The surface is this much warmer than the air for each W/m², on top of what the space below does to it.
                float perWatt = Library.Slabs[0].NearSurface * below / total;
                float surface = near + (far - near) * Library.Slabs[0].NearSurface / total;
                watts = Mathf.Min(heater.Watts * Mathf.Clamp01(heater.Target - near), Mathf.Max(0, heater.Hottest - 0.5f - surface) / perWatt);
            }
            return model.Steady(near, far, watts);
        }

        static Vector3 CentreOf(VoxelGrid grid, int cell) =>
            grid.Centre(cell % grid.Size.x, cell / grid.Size.x % grid.Size.y, cell / (grid.Size.x * grid.Size.y));

        /// <summary>Takes changed switches, targets and power of heated floors. Rectangles need a new grid.</summary>
        public void ApplySettings()
        {
            SetTemperatures(apartment);
            for (int h = 0; h < heaters.Length; h++)
            {
                HeatedFloor floor = apartment.heatedFloors[h];
                heaters[h].Watts = floor.on ? floor.wattsPerSquareMetre * heaterScale[h] : 0;
                heaters[h].Target = floor.target;
                heaters[h].Hottest = floor.hottest;
            }
            if (heaters.Length > 0) heaterBuffer.SetData(heaters);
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
            shader.SetBuffer(solve, "_Heaters", heaterBuffer);
            shader.Dispatch(solve, (columns.Length + 63) / 64, 1, 1);
        }

        /// <summary>
        /// Heat leaving the indoor air through each surface in W, in the order of the grid's surface list. Heat that
        /// passes from one room to another through a shared wall counts as net loss only while the wall stores it.
        /// </summary>
        float[] PerSurface(Vector4[] values)
        {
            var result = new float[buffers.Grid.Surfaces.Count];
            for (int i = 0; i < columns.Length; i++) result[columnSurface[i]] += values[i].x + values[i].y;
            return result;
        }

        HeatedFloorStatus[] PerFloor(Vector4[] values)
        {
            var result = new HeatedFloorStatus[heaters.Length];
            for (int i = 0; i < columns.Length; i++)
            {
                int h = columns[i].Heater - 1;
                if (h < 0) continue;
                result[h].Power += values[i].z;
                result[h].Delivered += values[i].w;
                result[h].IntoAir -= values[i].x;
            }
            return result;
        }

        public void RequestLosses(Action<float[], HeatedFloorStatus[]> done) => AsyncGPUReadback.Request(flux, r =>
        {
            Vector4[] values = r.hasError ? null : r.GetData<Vector4>().ToArray();
            done(values == null ? null : PerSurface(values), values == null ? null : PerFloor(values));
        });

        /// <summary>Waits for the GPU. For tests in the Editor.</summary>
        public HeatedFloorStatus[] ReadFloors()
        {
            var values = new Vector4[Mathf.Max(1, columns.Length)];
            flux.GetData(values);
            return PerFloor(values);
        }

        /// <summary>Waits for the GPU. For tests in the Editor.</summary>
        public float[] ReadLosses()
        {
            var values = new Vector4[Mathf.Max(1, columns.Length)];
            flux.GetData(values);
            return PerSurface(values);
        }

        /// <summary>Heat entering one room's air from its surroundings, in W. Waits for the GPU.</summary>
        public float ReadHeatIntoZone(int zone)
        {
            var values = new Vector4[Mathf.Max(1, columns.Length)];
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
            heaterBuffer.Release();
        }
    }
}
