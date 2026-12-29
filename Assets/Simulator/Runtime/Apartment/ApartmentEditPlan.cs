using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Changes made by dragging on the plan: drawing rooms, sliding walls and moving rooms against each other.</summary>
    public static partial class ApartmentEdit
    {
        public const float SmallestRoom = 1;
        /// <summary>How close two walls must be to count as the same one, in metres.</summary>
        const float Touching = 0.02f;

        /// <summary>Adds a room whose inside lies between two corners, and shares the walls it touches. Returns its index.</summary>
        public static int DrawRoom(Apartment a, Vector2 from, Vector2 to, string wall)
        {
            Vector2 low = Vector2.Min(from, to), size = Vector2.Max(from, to) - low;
            if (size.x < SmallestRoom - 1e-3f || size.y < SmallestRoom - 1e-3f) throw new LayoutException($"A room must be at least {SmallestRoom:0} × {SmallestRoom:0} m.");
            Room like = a.rooms[0];
            Room added = Rectangle(FreeName(a), Round(size.x), Round(size.y), like.ceilingHeight, wall);
            added.origin = low;
            (added.floor, added.ceiling, added.below, added.above) = (like.floor, like.ceiling, like.below, like.above);
            a.rooms.Add(added);
            ShareWalls(a, a.rooms.Count - 1);
            return a.rooms.Count - 1;
        }

        static string FreeName(Apartment a)
        {
            int number = a.rooms.Count + 1;
            while (a.rooms.Any(r => r.name == $"Room {number}")) number++;
            return $"Room {number}";
        }

        /// <summary>
        /// Moves one wall outward, or inward if negative. The room gets larger, the rooms behind the wall get smaller, and
        /// nothing else moves.
        /// </summary>
        public static void SlideWall(Apartment a, int room, int side, float by)
        {
            by = Round(by);
            if (Mathf.Abs(by) < 1e-4f) return;
            Own(a, room, side);
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            LayoutSide wall = layout[room].Sides[side];
            Vector2 outward = wall.Outward;
            float inner = Vector2.Dot(wall.Start, outward), outer = inner + Thickness(wall);
            var behind = new List<(int room, int side)>();
            for (int r = 0; r < layout.Count; r++)
                for (int s = 0; s < layout[r].Sides.Count; s++)
                {
                    LayoutSide other = layout[r].Sides[s];
                    if (r != room && other.Source.ownedByOtherRoom && Faces(other, wall) &&
                        Mathf.Abs(Vector2.Dot(other.Start, outward) - outer) < Touching && Along(wall, other) is var (low, high) &&
                        Mathf.Min(high, wall.Length) - Mathf.Max(low, 0) > Shortest) behind.Add((r, s));
                }
            Dictionary<object, int> homes = Homes(a);
            var back = new HashSet<int>(behind.Select(b => b.room));
            MoveThings(a, homes, outward * by, (home, at) =>
            {
                float place = Vector2.Dot(at, outward);
                return home == room && place > inner - AtWall && place < outer || back.Contains(home) && place > inner && place < outer + AtWall;
            });
            Push(a.rooms[room], layout[room], side, by);
            foreach ((int r, int s) in behind) Push(a.rooms[r], layout[r], s, -by);
            ShareWalls(a, room, side);
        }

        /// <summary>Moves a side of one room outward by changing the two sides it meets.</summary>
        static void Push(Room room, LayoutRoom before, int side, float by)
        {
            int count = room.sides.Count, last = (side + count - 1) % count, next = (side + 1) % count;
            Vector2 outward = before.Sides[side].Outward;
            // At an inner corner the side that meets this one lies on its other end, so it gets shorter instead.
            Stretch(room, last, true, Vector2.Dot(before.Sides[last].Direction, outward) > 0 ? by : -by);
            Stretch(room, next, false, Vector2.Dot(before.Sides[next].Direction, outward) < 0 ? by : -by);
            if (side == 0 || side == count - 1) room.origin += outward * by;
        }

        /// <summary>Changes the wall beside the corner, so windows stay where they are, or the longest one if that is too short.</summary>
        static void Stretch(Room room, int side, bool atEnd, float by)
        {
            Side s = room.sides[side];
            int corner = atEnd ? s.pieces.Count - 1 : 0;
            bool enough = !s.pieces[corner].IsOpening && s.pieces[corner].width + by >= Shortest;
            Grow(room, side, enough ? corner : LongestWall(room, side), by);
        }

        /// <summary>Moves a room with everything in it, leaves the walls it shared, and shares the ones it touches now.</summary>
        public static void DragRoom(Apartment a, int room, Vector2 by)
        {
            Dictionary<Side, string> walls = SharedWalls(a);
            MoveRoom(a, room, a.rooms[room].origin + by);
            Relink(a, walls);
            ShareWalls(a, room);
        }

        /// <summary>
        /// Two rooms that touch have one wall between them. The longer side owns it. The gap between the rooms must be as wide
        /// as the wall, which <see cref="PlanLines"/> takes care of.
        /// </summary>
        /// <param name="only">Just this side, or all of them if negative.</param>
        static void ShareWalls(Apartment a, int room, int only = -1)
        {
            for (int i = 0; i < a.rooms[room].sides.Count; i++)
            {
                if (only >= 0 && i != only) continue;
                Side mine = a.rooms[room].sides[i];
                List<LayoutRoom> layout = ApartmentLayout.Build(a);
                LayoutSide side = layout[room].Sides[i];
                if (mine.ownedByOtherRoom) continue;
                if (Covered(layout, room, side, out _) > 0.99f)
                {
                    if (mine.pieces.Any(p => p.IsOpening)) throw new LayoutException($"{a.rooms[room].name} has a window or door in the wall that would be shared. Remove it first.");
                    GiveUp(mine);
                    continue;
                }
                for (int r = 0; r < layout.Count; r++)
                    foreach (LayoutSide other in layout[r].Sides)
                    {
                        if (r == room || other.Source.ownedByOtherRoom || !Faces(other, side)) continue;
                        float gap = Vector2.Dot(other.Start - side.Start, side.Outward);
                        (float low, float high) = Along(side, other);
                        if (Mathf.Min(high, side.Length) - Mathf.Max(low, 0) < Shortest) continue;
                        string names = $"{a.rooms[room].name} and {layout[r].Source.name}";
                        if (Mathf.Abs(gap - Thickness(other)) > Touching)
                        {
                            if (gap > 0 && gap < Thickness(other) + Thickness(side) - Touching)
                                throw new LayoutException($"The walls of {names} would run through each other. Move them closer, so they share one wall, or further apart.");
                            continue;
                        }
                        if (low < -Tolerance || high > side.Length + Tolerance)
                            throw new LayoutException($"{names} would share only part of a wall. Line up at least one corner on each side of it, so one wall covers the other.");
                        if (other.Source.pieces.Any(p => p.IsOpening))
                            throw new LayoutException($"{layout[r].Source.name} has a window or door in the wall that would be shared. Remove it first.");
                        foreach (Piece p in mine.pieces) p.wall = other.Pieces[0].Wall.Id;
                        GiveUp(other.Source);
                    }
            }
        }

        static void GiveUp(Side side)
        {
            float length = side.Length;
            side.ownedByOtherRoom = true;
            side.pieces = Side.Shared(length).pieces;
        }

        internal static bool Faces(LayoutSide a, LayoutSide b) => Vector2.Dot(a.Outward, b.Outward) < -0.5f;

        /// <summary>Where another side starts and ends, measured along this one.</summary>
        internal static (float low, float high) Along(LayoutSide side, LayoutSide other)
        {
            float a = Vector2.Dot(other.Start - side.Start, side.Direction), b = Vector2.Dot(other.End - side.Start, side.Direction);
            return (Mathf.Min(a, b), Mathf.Max(a, b));
        }

        /// <summary>
        /// Lines across an axis (0 for x, 1 for z) that new edges should snap to: where a room would touch a wall from outside,
        /// and the insides of the walls, to line rooms up. Each comes with how far it reaches.
        /// </summary>
        /// <param name="from">Start of the stretch on the other axis. Walls beside it pull harder, so two walls don't end up in one place.</param>
        /// <param name="to">End of that stretch.</param>
        public static List<(float at, float reach)> PlanLines(IReadOnlyList<LayoutRoom> layout, int axis, float from, float to, int without = -1)
        {
            var lines = new List<(float, float)>();
            for (int r = 0; r < layout.Count; r++)
                foreach (LayoutSide side in layout[r].Sides)
                {
                    if (r == without || Mathf.Abs(side.Outward[axis]) < 0.5f) continue;
                    lines.Add((side.Start[axis], 0.2f));
                    float a = side.Start[1 - axis], b = side.End[1 - axis];
                    bool beside = Mathf.Min(Mathf.Max(a, b), Mathf.Max(from, to)) - Mathf.Max(Mathf.Min(a, b), Mathf.Min(from, to)) > Shortest;
                    if (!side.Source.ownedByOtherRoom) lines.Add((side.Start[axis] + side.Outward[axis] * Thickness(side), beside ? 0.4f : 0.2f));
                }
            return lines;
        }

        /// <summary>The nearest line within reach, or else the nearest step.</summary>
        public static float Snap(float value, IReadOnlyList<(float at, float reach)> lines, out bool onLine, float step = 0.05f)
        {
            float best = Mathf.Round(value / step) * step, near = float.MaxValue;
            foreach ((float at, float reach) in lines)
                if (Mathf.Abs(at - value) < Mathf.Min(near, reach)) (best, near) = (at, Mathf.Abs(at - value));
            onLine = near < float.MaxValue;
            return Round(best);
        }

        /// <summary>The wall under a point on the plan, with the room that owns it, or null.</summary>
        public static (int room, int side, float along)? WallAt(IReadOnlyList<LayoutRoom> layout, Vector2 point, float reach = 0.03f)
        {
            for (int r = 0; r < layout.Count; r++)
                for (int s = 0; s < layout[r].Sides.Count; s++)
                {
                    LayoutSide side = layout[r].Sides[s];
                    if (side.Source.ownedByOtherRoom) continue;
                    float along = Vector2.Dot(point - side.Start, side.Direction), away = Vector2.Dot(point - side.Start, side.Outward);
                    if (along >= 0 && along <= side.Length && away > -reach && away < Thickness(side) + reach) return (r, s, along);
                }
            return null;
        }
    }
}
