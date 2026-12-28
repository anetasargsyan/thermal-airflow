using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    public enum CellKind : uint { Solid = 0, Air = 1, Outside = 2 }

    /// <summary>Something air can touch: a piece of a side, a floor, a ceiling or furniture.</summary>
    public sealed class Surface
    {
        public LayoutPiece Piece;
        public LayoutRoom Room;
        public bool IsFloor, IsCeiling;
        /// <summary>Area in m² on the drawing, and as counted in cell faces on one side of the piece.</summary>
        public float Area;
        public float GridArea;
    }

    /// <summary>A closed face of an air cell, with the surface behind it.</summary>
    public struct SurfaceFace
    {
        public int Cell, Surface;
        /// <summary>0 to 5 for -x, +x, -y, +y, -z, +z.</summary>
        public int Direction;
        /// <summary>Index of the room the air cell belongs to.</summary>
        public int Zone;
    }

    /// <summary>
    /// The apartment as cubes of air and solid. A cell belongs to whatever covers its centre. Walls thinner than a
    /// cell can fall between centres, so faces between different rooms are closed too unless an open door or window
    /// covers them. That keeps thin walls airtight at every resolution.
    /// </summary>
    public sealed class VoxelGrid
    {
        // Layout of a packed cell, shared with Grid.hlsl.
        const int ZoneShift = 2;
        const uint ClosedX = 1u << 10, ClosedY = 1u << 11, ClosedZ = 1u << 12;
        const uint FixedX = 1u << 13, NearOpening = 1u << 16;
        public const int OutsideZone = 255;

        public readonly float CellSize;
        public readonly Vector3Int Size;
        /// <summary>Lowest corner of the grid in metres.</summary>
        public readonly Vector3 Origin;
        public readonly uint[] Cells;
        public readonly List<Surface> Surfaces = new();
        public readonly List<SurfaceFace> Faces = new();
        public int Count => Cells.Length;
        public int AirCells { get; private set; }
        /// <summary>Whether air can flow in or out of the apartment.</summary>
        public bool OpenToOutside { get; private set; }

        sealed class WallRun
        {
            public LayoutSide Side;
            public int Zone;
            public float MaxThickness;
            public readonly List<(LayoutPiece piece, int surface)> Pieces = new();

            public Vector2 Local(Vector2 p) =>
                new(Vector2.Dot(p - Side.Start, Side.Direction), Vector2.Dot(p - Side.Start, Side.Outward));
        }

        readonly List<LayoutRoom> rooms;
        readonly List<WallRun> walls = new();
        readonly List<(Rect rect, float height, WallType wall)> corners = new();
        readonly int[] floorSurface, ceilingSurface;

        public VoxelGrid(IReadOnlyList<LayoutRoom> layout, IReadOnlyList<Furniture> furniture, float cellSize,
            IReadOnlyList<AirConditioner> units = null)
        {
            if (!(cellSize > 0)) throw new ArgumentOutOfRangeException(nameof(cellSize));
            if (layout.Count >= OutsideZone) throw new LayoutException("Too many rooms.");
            CellSize = cellSize;
            rooms = layout.ToList();
            floorSurface = new int[rooms.Count];
            ceilingSurface = new int[rooms.Count];
            CollectSurfaces();

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (LayoutSide side in rooms.SelectMany(r => r.Sides))
            {
                min = Vector2.Min(min, side.Start);
                max = Vector2.Max(max, side.Start);
            }
            // Room corners stay on cell edges, with room outside for the thickest wall and one cell of open air.
            float thickest = walls.Count > 0 ? walls.Max(w => w.MaxThickness) : 0;
            int margin = Mathf.CeilToInt(thickest / cellSize) + 1;
            float height = rooms.Max(r => r.Source.ceilingHeight);
            Origin = new Vector3(min.x - margin * cellSize, 0, min.y - margin * cellSize);
            Size = new Vector3Int(CellCount(max.x - min.x) + 2 * margin, CellCount(height), CellCount(max.y - min.y) + 2 * margin);
            Cells = new uint[Size.x * Size.y * Size.z];

            Classify();
            if (furniture != null) foreach (Furniture item in furniture) Fill(item);
            if (units != null) foreach (AirConditioner unit in units) Fill(unit);
            CloseFaces();
            MarkOpenings();
            CollectFaces();
        }

        /// <summary>Rounds up, but ignores float noise such as 2.7 / 0.1 = 27.000002.</summary>
        int CellCount(float length) => Mathf.Max(1, Mathf.CeilToInt(length / CellSize - 1e-3f));

        public int Index(int x, int y, int z) => x + Size.x * (y + Size.y * z);
        public Vector3 Centre(int x, int y, int z) => Origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * CellSize;
        public Vector3Int WorldToCell(Vector3 position) => Vector3Int.FloorToInt((position - Origin) / CellSize);
        public bool Contains(Vector3Int c) =>
            c.x >= 0 && c.y >= 0 && c.z >= 0 && c.x < Size.x && c.y < Size.y && c.z < Size.z;

        public LayoutRoom RoomAt(int zone) => rooms[zone];
        public CellKind Kind(int index) => (CellKind)(Cells[index] & 3u);
        public int Zone(int index) => (int)(Cells[index] >> ZoneShift & 255u);
        static uint Pack(CellKind kind, int zone) => (uint)kind | (uint)zone << ZoneShift;

        /// <summary>Whether air can pass from a cell to its neighbour in the given direction.</summary>
        public bool IsOpen(int x, int y, int z, int direction)
        {
            int axis = direction >> 1;
            var n = new Vector3Int(x, y, z);
            n[axis] += (direction & 1) == 0 ? -1 : 1;
            if (!Contains(n)) return false;
            // The lower face of the higher of the two cells carries the flag.
            int owner = (direction & 1) == 0 ? Index(x, y, z) : Index(n.x, n.y, n.z);
            return (Cells[owner] & ClosedX << axis) == 0;
        }

        void CollectSurfaces()
        {
            for (int zone = 0; zone < rooms.Count; zone++)
            {
                LayoutRoom room = rooms[zone];
                floorSurface[zone] = AddSurface(new Surface { Room = room, IsFloor = true, Area = room.FloorArea });
                ceilingSurface[zone] = AddSurface(new Surface { Room = room, IsCeiling = true, Area = room.FloorArea });
                for (int i = 0; i < room.Sides.Count; i++)
                {
                    LayoutSide side = room.Sides[i];
                    if (side.Source.ownedByOtherRoom) continue;
                    var run = new WallRun { Side = side, Zone = zone, MaxThickness = side.Pieces.Max(p => p.Wall.Thickness) };
                    foreach (LayoutPiece piece in side.Pieces)
                        run.Pieces.Add((piece, AddSurface(new Surface { Room = room, Piece = piece, Area = piece.Area })));
                    walls.Add(run);

                    LayoutSide next = room.Sides[(i + 1) % room.Sides.Count];
                    if (side.Source.endsAtInnerCorner || next.Source.ownedByOtherRoom) continue;
                    WallType wall = side.Pieces[^1].Wall;
                    Vector2 a = side.End, b = a + side.Direction * next.Pieces[0].Wall.Thickness + side.Outward * wall.Thickness;
                    corners.Add((Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)),
                        room.Source.ceilingHeight, wall));
                }
            }
        }

        int AddSurface(Surface surface)
        {
            Surfaces.Add(surface);
            return Surfaces.Count - 1;
        }

        static bool Inside(LayoutRoom room, Vector2 p)
        {
            bool inside = false;
            foreach (LayoutSide side in room.Sides)
            {
                Vector2 a = side.Start, b = side.End;
                if (a.y > p.y != b.y > p.y && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        static bool IsPassage(LayoutPiece piece) =>
            piece.Role == PieceRole.Opening && piece.Source.state == OpeningState.Open;

        void Classify()
        {
            var column = new List<(LayoutPiece piece, int zone)>();
            for (int z = 0; z < Size.z; z++)
            for (int x = 0; x < Size.x; x++)
            {
                Vector3 centre = Centre(x, 0, z);
                var p = new Vector2(centre.x, centre.z);
                int zone = rooms.FindIndex(r => Inside(r, p));
                column.Clear();
                float cornerHeight = 0;
                if (zone < 0)
                {
                    foreach (WallRun run in walls)
                    {
                        Vector2 local = run.Local(p);
                        if (local.x < 0 || local.x >= run.Side.Length || local.y < 0 || local.y >= run.MaxThickness) continue;
                        foreach ((LayoutPiece piece, _) in run.Pieces)
                            if (local.x >= piece.Along && local.x < piece.Along + piece.Width && local.y < piece.Wall.Thickness)
                                column.Add((piece, run.Zone));
                    }
                    foreach ((Rect rect, float height, _) in corners)
                        if (rect.Contains(p)) cornerHeight = Mathf.Max(cornerHeight, height);
                }

                for (int y = 0; y < Size.y; y++)
                {
                    float h = (y + 0.5f) * CellSize;
                    uint cell;
                    if (zone >= 0)
                    {
                        cell = h < rooms[zone].Source.ceilingHeight ? Pack(CellKind.Air, zone) : Pack(CellKind.Solid, 0);
                    }
                    else
                    {
                        cell = h < cornerHeight ? Pack(CellKind.Solid, 0) : Pack(CellKind.Outside, OutsideZone);
                        foreach ((LayoutPiece piece, int owner) in column)
                        {
                            if (h < piece.Bottom || h >= piece.Bottom + piece.Height) continue;
                            cell = IsPassage(piece) ? Pack(CellKind.Air, owner) : Pack(CellKind.Solid, 0);
                            break;
                        }
                    }
                    Cells[Index(x, y, z)] = cell;
                }
            }
        }

        void Fill(Furniture item)
        {
            Vector3 end = item.position + item.size;
            for (int z = 0; z < Size.z; z++)
            for (int y = 0; y < Size.y; y++)
            for (int x = 0; x < Size.x; x++)
            {
                Vector3 c = Centre(x, y, z);
                if (c.x < item.position.x || c.y < item.position.y || c.z < item.position.z ||
                    c.x >= end.x || c.y >= end.y || c.z >= end.z) continue;
                Cells[Index(x, y, z)] = Pack(CellKind.Solid, 0);
            }
        }

        /// <summary>Unlike furniture, a unit keeps its room's number, because air enters and leaves it.</summary>
        void Fill(AirConditioner unit)
        {
            foreach (Vector3Int c in unit.Cells(this).allPositionsWithin)
            {
                if (!Contains(c) || Kind(Index(c.x, c.y, c.z)) != CellKind.Air)
                    throw new LayoutException($"{unit.name} doesn't fit: it reaches into a wall, the ceiling or furniture.");
                Cells[Index(c.x, c.y, c.z)] = Pack(CellKind.Solid, Zone(Index(c.x, c.y, c.z)));
            }
        }

        void CloseFaces()
        {
            for (int z = 0; z < Size.z; z++)
            for (int y = 0; y < Size.y; y++)
            for (int x = 0; x < Size.x; x++)
            {
                int index = Index(x, y, z);
                if (IsClosed(index, x, y, z, 0)) Cells[index] |= ClosedX;
                if (IsClosed(index, x, y, z, 1)) Cells[index] |= ClosedY;
                if (IsClosed(index, x, y, z, 2)) Cells[index] |= ClosedZ;
            }
        }

        /// <summary>
        /// Marks cells within one step of a face where two rooms' air meets. The solver may mix speeds from different
        /// rooms only there, so nothing leaks through a wall that is thinner than a cell.
        /// </summary>
        void MarkOpenings()
        {
            var meeting = new List<Vector3Int>();
            for (int z = 0; z < Size.z; z++)
            for (int y = 0; y < Size.y; y++)
            for (int x = 0; x < Size.x; x++)
            {
                int index = Index(x, y, z);
                if (Kind(index) != CellKind.Air) continue;
                for (int direction = 0; direction < 6; direction++)
                {
                    if (!IsOpen(x, y, z, direction)) continue;
                    var n = new Vector3Int(x, y, z);
                    n[direction >> 1] += (direction & 1) == 0 ? -1 : 1;
                    if (Zone(Index(n.x, n.y, n.z)) == Zone(index)) continue;
                    meeting.Add(new Vector3Int(x, y, z));
                    meeting.Add(n);
                    OpenToOutside |= Zone(Index(n.x, n.y, n.z)) == OutsideZone;
                }
            }
            foreach (Vector3Int c in meeting)
                for (int i = 0; i < 27; i++)
                {
                    Vector3Int n = c + new Vector3Int(i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1);
                    if (Contains(n)) Cells[Index(n.x, n.y, n.z)] |= NearOpening;
                }
        }

        /// <summary>Hands the lower face of a cell to a device: it is no longer closed, and pressure doesn't move it.</summary>
        public static uint WithFixedFace(uint cell, int axis) => cell & ~(ClosedX << axis) | FixedX << axis;

        bool IsClosed(int index, int x, int y, int z, int axis)
        {
            var n = new Vector3Int(x, y, z);
            if (--n[axis] < 0) return true;
            int other = Index(n.x, n.y, n.z);
            if (Kind(index) == CellKind.Solid || Kind(other) == CellKind.Solid) return true;
            if (Zone(index) == Zone(other)) return false;
            if (axis == 1) return true;
            Vector3 face = Centre(x, y, z);
            face[axis] -= CellSize / 2;
            return !FindPiece(face, axis, out LayoutPiece piece, out _) || !IsPassage(piece);
        }

        /// <summary>Finds the wall piece at a vertical face, looking up to one cell either side of the wall.</summary>
        bool FindPiece(Vector3 face, int axis, out LayoutPiece found, out int surface)
        {
            found = null;
            surface = -1;
            float best = float.MaxValue;
            var p = new Vector2(face.x, face.z);
            foreach (WallRun run in walls)
            {
                bool facesX = Mathf.Abs(run.Side.Outward.x) > 0.5f;
                if (facesX != (axis == 0)) continue;
                Vector2 local = run.Local(p);
                if (local.x < 0 || local.x >= run.Side.Length) continue;
                foreach ((LayoutPiece piece, int id) in run.Pieces)
                {
                    if (local.x < piece.Along || local.x >= piece.Along + piece.Width) continue;
                    if (face.y < piece.Bottom || face.y >= piece.Bottom + piece.Height) continue;
                    // Zero anywhere inside the wall, then growing with distance from its nearer face.
                    float distance = Mathf.Max(-local.y, local.y - piece.Wall.Thickness, 0);
                    if (distance > CellSize || distance >= best) continue;
                    best = distance;
                    found = piece;
                    surface = id;
                }
            }
            return found != null;
        }

        void CollectFaces()
        {
            for (int z = 0; z < Size.z; z++)
            for (int y = 0; y < Size.y; y++)
            for (int x = 0; x < Size.x; x++)
            {
                int index = Index(x, y, z);
                if (Kind(index) != CellKind.Air) continue;
                AirCells++;
                int zone = Zone(index);
                Vector3 centre = Centre(x, y, z);
                // Air inside an open doorway only touches the wall's cut edges, which carry no heat flow of their own.
                if (!Inside(rooms[zone], new Vector2(centre.x, centre.z))) continue;
                for (int direction = 0; direction < 6; direction++)
                {
                    if (IsOpen(x, y, z, direction)) continue;
                    int axis = direction >> 1;
                    int surface;
                    if (axis == 1)
                    {
                        bool up = direction == 3;
                        bool atEdge = up ? h(y + 1.5f) >= rooms[zone].Source.ceilingHeight : y == 0;
                        if (!atEdge) continue; // Furniture.
                        surface = up ? ceilingSurface[zone] : floorSurface[zone];
                    }
                    else
                    {
                        Vector3 face = centre;
                        face[axis] += (direction & 1) == 0 ? -CellSize / 2 : CellSize / 2;
                        Vector3 beyond = centre;
                        beyond[axis] += (direction & 1) == 0 ? -CellSize : CellSize;
                        if (Inside(rooms[zone], new Vector2(beyond.x, beyond.z))) continue; // Furniture.
                        if (!FindPiece(face, axis, out _, out surface)) continue;
                    }
                    Faces.Add(new SurfaceFace { Cell = index, Surface = surface, Direction = direction, Zone = zone });
                    if (Surfaces[surface].Room == rooms[zone]) Surfaces[surface].GridArea += CellSize * CellSize;
                }
            }

            float h(float cells) => cells * CellSize;
        }

        /// <summary>Labels each cell air can reach from the start, for checking that rooms only connect through openings.</summary>
        public bool[] Reachable(Vector3Int start)
        {
            var seen = new bool[Count];
            if (!Contains(start) || Kind(Index(start.x, start.y, start.z)) == CellKind.Solid) return seen;
            var queue = new Queue<Vector3Int>();
            queue.Enqueue(start);
            seen[Index(start.x, start.y, start.z)] = true;
            while (queue.Count > 0)
            {
                Vector3Int c = queue.Dequeue();
                for (int direction = 0; direction < 6; direction++)
                {
                    if (!IsOpen(c.x, c.y, c.z, direction)) continue;
                    Vector3Int n = c;
                    n[direction >> 1] += (direction & 1) == 0 ? -1 : 1;
                    int index = Index(n.x, n.y, n.z);
                    if (seen[index]) continue;
                    seen[index] = true;
                    queue.Enqueue(n);
                }
            }
            return seen;
        }
    }
}
