using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// Changes to an apartment that keep it whole: walls still meet, neighbouring rooms move along, and a shared wall
    /// stays shared. Use <see cref="Apply"/>, which works on a copy and returns it only if everything still fits.
    /// Rooms, sides and pieces are given by their position in the lists.
    /// </summary>
    public static partial class ApartmentEdit
    {
        /// <summary>Shortest piece of wall in metres.</summary>
        public const float Shortest = 0.05f;
        const float Tolerance = 0.005f;
        /// <summary>Things this close to a wall belong to it and move with it.</summary>
        const float AtWall = 0.5f;

        public static Apartment Apply(Apartment source, Action<Apartment> change)
        {
            Apartment copy = ScenarioFile.Copy(source);
            Dictionary<Side, string> walls = SharedWalls(copy);
            change(copy);
            Relink(copy, walls);
            FitHeatedFloors(copy);
            Check(copy);
            return copy;
        }

        // ---- Lengths ----

        /// <summary>
        /// Changes the length of a piece. A window or door takes the difference from the wall beside it, so the side
        /// keeps its length. A longer or shorter wall changes the room, and the wall across from it follows.
        /// </summary>
        public static void SetWidth(Apartment a, int room, int side, int piece, float width)
        {
            width = Round(width);
            Side s = a.rooms[room].sides[side];
            Piece p = s.pieces[piece];
            if (!p.IsOpening)
            {
                ChangeLength(a, room, side, piece, width - p.width);
                return;
            }
            if (!(width >= 0.2f)) throw new LayoutException("A window or door must be at least 0.20 m wide.");
            float free = BesideWall(s, piece, 1) + BesideWall(s, piece, -1);
            if (width - p.width > free + 1e-4f)
                throw new LayoutException($"Only {free:F2} m of wall is free beside it. The largest width is {p.width + free:F2} m.");
            float left = width - p.width;
            p.width = width;
            // Give or take on the right first, then on the left.
            if (piece + 1 < s.pieces.Count && !s.pieces[piece + 1].IsOpening)
            {
                float taken = Mathf.Min(left, s.pieces[piece + 1].width);
                s.pieces[piece + 1].width = Round(s.pieces[piece + 1].width - taken);
                left -= taken;
            }
            if (Mathf.Abs(left) > 1e-4f)
            {
                if (piece > 0 && !s.pieces[piece - 1].IsOpening) s.pieces[piece - 1].width = Round(s.pieces[piece - 1].width - left);
                else s.pieces.Insert(piece + 1, WallLike(p, s, piece, -left));
            }
            DropEmpty(s);
        }

        /// <summary>Changes a whole side by changing its longest stretch of wall.</summary>
        public static void SetLength(Apartment a, int room, int side, float length)
        {
            Side s = a.rooms[room].sides[side];
            ChangeLength(a, room, side, LongestWall(a.rooms[room], side), Round(length) - s.Length);
        }

        static void ChangeLength(Apartment a, int roomIndex, int side, int piece, float delta)
        {
            if (Mathf.Abs(delta) < 1e-4f) return;
            Room room = a.rooms[roomIndex];
            LayoutRoom before = ApartmentLayout.Build(room);
            Dictionary<object, int> homes = Homes(a);
            int other = Across(before, side), otherPiece = LongestWall(room, other);
            Grow(room, side, piece, delta);
            Grow(room, other, otherPiece, delta);

            // The first corner stays put, so everything between the two sides moves the way the first of them points.
            int first = Mathf.Min(side, other);
            Vector2 direction = before.Sides[first].Direction, move = direction * delta;
            float line = Vector2.Dot(before.Sides[first].End, direction);
            var moving = new HashSet<int>();
            for (int i = 0; i < a.rooms.Count; i++)
                if (i != roomIndex && ApartmentLayout.Build(a.rooms[i]).Sides.All(s => Vector2.Dot(s.Start, direction) > line - Tolerance))
                    moving.Add(i);
            MoveThings(a, homes, move, (home, at) =>
                moving.Contains(home) || home == roomIndex && Vector2.Dot(at, direction) > line - AtWall);
            foreach (int i in moving) a.rooms[i].origin += move;
        }

        static void Grow(Room room, int side, int piece, float delta)
        {
            Piece p = room.sides[side].pieces[piece];
            float width = Round(p.width + delta);
            if (width < Shortest)
                throw new LayoutException($"{room.name}: a wall would become shorter than {Shortest:F2} m. " +
                                          $"It can shrink by {Mathf.Max(0, p.width - Shortest):F2} m at most.");
            p.width = width;
        }

        /// <summary>The next side that runs the opposite way. In a rectangle, that is the wall across the room.</summary>
        static int Across(LayoutRoom room, int side)
        {
            for (int i = 1; i < room.Sides.Count; i++)
            {
                int other = (side + i) % room.Sides.Count;
                if (Vector2.Dot(room.Sides[other].Direction, room.Sides[side].Direction) < -0.5f) return other;
            }
            throw new LayoutException($"{room.Source.name} has no wall across from this one.");
        }

        static int LongestWall(Room room, int side)
        {
            Side s = room.sides[side];
            int best = -1;
            for (int i = 0; i < s.pieces.Count; i++)
                if (!s.pieces[i].IsOpening && (best < 0 || s.pieces[i].width > s.pieces[best].width)) best = i;
            if (best >= 0) return best;
            // Without plain wall, the open part changes its length, or else the widest window.
            for (int i = 0; i < s.pieces.Count; i++)
                if (best < 0 || (s.pieces[i].IsGap, s.pieces[i].width).CompareTo((s.pieces[best].IsGap, s.pieces[best].width)) > 0) best = i;
            return best;
        }

        static float BesideWall(Side s, int piece, int step) =>
            piece + step >= 0 && piece + step < s.pieces.Count && !s.pieces[piece + step].IsOpening ? s.pieces[piece + step].width : 0;

        static Piece WallLike(Piece p, Side s, int index, float width)
        {
            string wall = p.wall;
            for (int d = 1; string.IsNullOrEmpty(wall) && d < s.pieces.Count; d++)
            {
                if (index - d >= 0) wall = s.pieces[index - d].wall;
                if (string.IsNullOrEmpty(wall) && index + d < s.pieces.Count) wall = s.pieces[index + d].wall;
            }
            return Piece.Wall(wall, Round(width), p.otherSide);
        }

        static void DropEmpty(Side s) => s.pieces.RemoveAll(p => !p.IsOpening && p.width < 0.001f);

        public static float Round(float metres) => Mathf.Round(metres * 1000) / 1000;

        // ---- Pieces ----

        /// <summary>Puts a window or door in the middle of a stretch of wall, at its library size.</summary>
        public static void AddOpening(Apartment a, int room, int side, int piece, string type)
        {
            Side s = Own(a, room, side);
            Piece wall = s.pieces[piece];
            if (wall.IsOpening) throw new LayoutException("Choose a stretch of wall for the new window or door.");
            Piece opening = Piece.Opening(type, wall.otherSide);
            if (opening.width > wall.width + 1e-4f)
                throw new LayoutException($"This wall is {wall.width:F2} m long, too short for a {opening.width:F2} m wide {Library.Opening(type).Name}.");
            float left = Round((wall.width - opening.width) / 2), right = Round(wall.width - opening.width - left);
            opening.wall = wall.wall;
            opening.height = Mathf.Min(opening.height, a.rooms[room].ceilingHeight - opening.sill);
            wall.width = left;
            s.pieces.Insert(piece + 1, opening);
            s.pieces.Insert(piece + 2, Piece.Wall(wall.wall, right, wall.otherSide));
            DropEmpty(s);
        }

        /// <summary>Puts a window or door on a wall where it fits, as near as possible to a place along it. Returns its index.</summary>
        public static int AddOpeningNear(Apartment a, int room, int side, string type, float along)
        {
            Side s = Own(a, room, side);
            float width = Library.Opening(type).Width, start = 0, longest = 0, best = 0, away = float.MaxValue;
            int piece = -1;
            for (int i = 0; i < s.pieces.Count; start += s.pieces[i++].width)
            {
                Piece p = s.pieces[i];
                if (p.IsOpening) continue;
                longest = Mathf.Max(longest, p.width);
                if (p.width < width - 1e-4f) continue;
                float at = Mathf.Clamp(Mathf.Round((along - width / 2) * 20) / 20, start, Mathf.Max(start, start + p.width - width));
                // No slivers of wall beside a window.
                if (at - start < Shortest) at = start;
                else if (start + p.width - width - at < Shortest) at = start + p.width - width;
                float distance = Mathf.Abs(at + width / 2 - along);
                if (distance < away) (piece, best, away) = (i, at, distance);
            }
            if (piece < 0)
                throw new LayoutException($"{Library.Opening(type).Name} is {width:F2} m wide and doesn't fit on this wall. The longest free stretch is {longest:F2} m.");
            AddOpening(a, room, side, piece, type);
            int added = s.pieces.FindIndex(piece, p => p.IsOpening);
            Piece opening = s.pieces[added];
            MoveOpening(a, room, side, added, best);
            return s.pieces.IndexOf(opening);
        }

        /// <summary>Between which distances from the start of its side a window or door can slide.</summary>
        public static (float low, float high) OpeningRange(Side side, int piece)
        {
            float start = side.pieces.Take(piece).Sum(p => p.width);
            return (start - BesideWall(side, piece, -1), start + BesideWall(side, piece, 1));
        }

        /// <summary>Slides a window or door between the pieces beside it. Distance is from the start of the side.</summary>
        public static void MoveOpening(Apartment a, int room, int side, int piece, float along)
        {
            Side s = Own(a, room, side);
            Piece p = s.pieces[piece];
            float left = BesideWall(s, piece, -1), right = BesideWall(s, piece, 1);
            float start = s.pieces.Take(piece).Sum(x => x.width) - left;
            float wanted = Round(along - start);
            if (wanted < -1e-4f || wanted > left + right + 1e-4f)
                throw new LayoutException($"It can start between {start:F2} m and {start + left + right:F2} m along this wall.");
            float rest = Round(left + right - wanted);
            if (right > 0) s.pieces[piece + 1].width = rest;
            else s.pieces.Insert(piece + 1, WallLike(p, s, piece, rest));
            if (left > 0) s.pieces[piece - 1].width = wanted;
            else s.pieces.Insert(piece, WallLike(p, s, piece, wanted));
            DropEmpty(s);
        }

        /// <summary>Another type of window or door, keeping its size.</summary>
        public static void SetOpeningType(Apartment a, int room, int side, int piece, string type)
        {
            Piece p = Own(a, room, side).pieces[piece];
            p.opening = type;
            if (p.state == OpeningState.Tilted && !Library.Opening(type).CanTilt) p.state = OpeningState.Closed;
        }

        /// <summary>Replaces a window or door by wall, or joins a stretch of wall to the one beside it.</summary>
        public static void RemovePiece(Apartment a, int room, int side, int piece)
        {
            Side s = Own(a, room, side);
            Piece p = s.pieces[piece];
            if (p.IsOpening)
            {
                s.pieces[piece] = WallLike(p, s, piece, p.width);
                Join(s, piece + 1);
                Join(s, piece);
                return;
            }
            int other = piece > 0 && !s.pieces[piece - 1].IsOpening ? piece - 1
                : piece + 1 < s.pieces.Count && !s.pieces[piece + 1].IsOpening ? piece + 1 : -1;
            if (other < 0) throw new LayoutException("This is the only wall here. Change its length instead.");
            s.pieces[other].width = Round(s.pieces[other].width + p.width);
            s.pieces.RemoveAt(piece);
        }

        /// <summary>Takes a stretch of wall away, or a whole side with everything in it if the piece is negative.</summary>
        public static void OpenWall(Apartment a, int room, int side, int piece = -1)
        {
            Side s = Own(a, room, side);
            Clear(a, room, side, piece, true);
            for (int i = 0; i < s.pieces.Count; i++)
            {
                if (piece >= 0 && i != piece) continue;
                Piece old = s.pieces[i], gap = Piece.Opening(Library.Gap, old.otherSide);
                (gap.wall, gap.width, gap.height) = (WallLike(old, s, i, old.width).wall, old.width, a.rooms[room].ceilingHeight);
                s.pieces[i] = gap;
            }
            for (int i = s.pieces.Count - 1; i > 0; i--)
            {
                Piece one = s.pieces[i - 1], two = s.pieces[i];
                if (!one.IsGap || !two.IsGap || one.otherSide != two.otherSide || one.height != two.height || one.sill != two.sill) continue;
                one.width = Round(one.width + two.width);
                s.pieces.RemoveAt(i);
            }
        }

        /// <summary>Puts wall back wherever a side is open.</summary>
        public static void CloseWall(Apartment a, int room, int side)
        {
            Side s = Own(a, room, side);
            for (int i; (i = s.pieces.FindIndex(p => p.IsGap)) >= 0;) RemovePiece(a, room, side, i);
        }

        /// <summary>Fills a stretch of wall with windows from floor to ceiling, or a whole side except its doors if the piece is negative.</summary>
        public static void GlassWall(Apartment a, int room, int side, int piece = -1)
        {
            const float usual = 1.2f, narrowest = 0.4f;
            const string type = "Window_Euro_PVC_One_Sash";
            Side s = Own(a, room, side);
            Clear(a, room, side, piece, false);
            float height = a.rooms[room].ceilingHeight;
            var result = new List<Piece>();
            for (int i = 0; i < s.pieces.Count; i++)
            {
                Piece p = s.pieces[i];
                if (piece >= 0 ? i != piece : p.IsOpening && Library.Opening(p.opening).Kind == OpeningKind.Door)
                {
                    result.Add(p);
                    continue;
                }
                float width = p.width;
                string wall = WallLike(p, s, i, width).wall;
                while (piece < 0 && i + 1 < s.pieces.Count && s.pieces[i + 1].otherSide == p.otherSide &&
                       !(s.pieces[i + 1].IsOpening && Library.Opening(s.pieces[i + 1].opening).Kind == OpeningKind.Door)) width += s.pieces[++i].width;
                if (width < narrowest)
                {
                    // Too narrow for glass. A sliver beside a door stays wall.
                    if (piece >= 0) throw new LayoutException($"A window needs at least {narrowest:F1} m of wall.");
                    result.Add(Piece.Wall(wall, Round(width), p.otherSide));
                    continue;
                }
                int count = Mathf.Max(1, Mathf.RoundToInt(width / usual));
                float each = Round(width / count);
                for (int k = 0; k < count; k++)
                {
                    Piece window = Piece.Opening(type, p.otherSide);
                    (window.wall, window.width, window.height, window.sill) = (wall, k < count - 1 ? each : Round(width - each * (count - 1)), height, 0);
                    result.Add(window);
                }
            }
            s.pieces = result;
        }

        /// <summary>Refuses to take away a wall that something hangs on.</summary>
        static void Clear(Apartment a, int room, int side, int piece, bool radiators)
        {
            LayoutSide wall = ApartmentLayout.Build(a)[room].Sides[side];
            float from = piece < 0 ? 0 : wall.Source.pieces.Take(piece).Sum(p => p.width);
            float to = piece < 0 ? wall.Length : from + wall.Source.pieces[piece].width;
            foreach (object thing in Things(a))
            {
                if (!(thing is AirConditioner || radiators && thing is HeatSource { water: > 0 })) continue;
                Vector2 p = Flat(Middle(thing)) - wall.Start;
                float along = Vector2.Dot(p, wall.Direction), away = Vector2.Dot(p, wall.Outward);
                float half = (thing is AirConditioner ac ? ac.width : Mathf.Max(((HeatSource)thing).size.x, ((HeatSource)thing).size.z)) / 2;
                if (along + half <= from + 0.01f || along - half >= to - 0.01f || away < -0.3f || away > Thickness(wall) + 0.3f) continue;
                string name = thing is AirConditioner unit ? unit.name : ((HeatSource)thing).name;
                throw new LayoutException($"{name} hangs on this wall. Move it to another wall first.");
            }
        }

        /// <summary>Changes the height of a room. Windows and openings that reach the ceiling follow it.</summary>
        public static void SetCeiling(Apartment a, int room, float height)
        {
            Room r = a.rooms[room];
            foreach (Piece p in r.sides.Where(s => !s.ownedByOtherRoom).SelectMany(s => s.pieces))
                if (p.IsOpening && p.sill + p.height > r.ceilingHeight - 0.002f && height > p.sill) p.height = Round(height - p.sill);
            r.ceilingHeight = height;
        }

        /// <summary>Joins a piece to the one before it if both are the same kind of wall.</summary>
        static void Join(Side s, int piece)
        {
            if (piece <= 0 || piece >= s.pieces.Count) return;
            Piece a = s.pieces[piece - 1], b = s.pieces[piece];
            if (a.IsOpening || b.IsOpening || a.wall != b.wall || a.otherSide != b.otherSide) return;
            a.width = Round(a.width + b.width);
            s.pieces.RemoveAt(piece);
        }

        /// <summary>Cuts a stretch of wall in two, so each half can have its own type.</summary>
        public static void SplitWall(Apartment a, int room, int side, int piece)
        {
            Side s = Own(a, room, side);
            Piece p = s.pieces[piece];
            if (p.IsOpening) throw new LayoutException("Only a wall can be split.");
            if (p.width < 2 * Shortest) throw new LayoutException("This wall is too short to split.");
            float half = Round(p.width / 2);
            s.pieces.Insert(piece + 1, Piece.Wall(p.wall, Round(p.width - half), p.otherSide));
            p.width = half;
        }

        /// <summary>Changes one piece, or the whole side when piece is -1. Rooms behind it make space for a thicker wall.</summary>
        public static void SetWallType(Apartment a, int room, int side, int piece, string type)
        {
            Side s = Own(a, room, side);
            LayoutRoom before = ApartmentLayout.Build(a.rooms[room]);
            Dictionary<object, int> homes = Homes(a);
            float old = Thickness(before.Sides[side]);
            for (int i = 0; i < s.pieces.Count; i++) if (piece < 0 || piece == i) s.pieces[i].wall = type;
            float change = Thickness(ApartmentLayout.Build(a.rooms[room]).Sides[side]) - old;
            if (Mathf.Abs(change) < 1e-5f) return;
            Vector2 outward = before.Sides[side].Outward;
            float line = Vector2.Dot(before.Sides[side].Start, outward) + old;
            var moving = new HashSet<int>();
            for (int i = 0; i < a.rooms.Count; i++)
                if (i != room && ApartmentLayout.Build(a.rooms[i]).Sides.All(x => Vector2.Dot(x.Start, outward) > line - Tolerance))
                    moving.Add(i);
            MoveThings(a, homes, outward * change, (home, _) => moving.Contains(home));
            foreach (int i in moving) a.rooms[i].origin += outward * change;
        }

        static float Thickness(LayoutSide side) => side.Pieces.Count == 0 ? 0 : side.Pieces.Max(p => p.Wall.Thickness);

        static Side Own(Apartment a, int room, int side)
        {
            Side s = a.rooms[room].sides[side];
            if (s.ownedByOtherRoom) throw new LayoutException("This wall belongs to the room next door. Change it there.");
            return s;
        }

        // ---- Rooms ----

        public static Room Rectangle(string name, float width, float depth, float height, string wall) => new()
        {
            name = name, ceilingHeight = height,
            sides =
            {
                new Side(Piece.Wall(wall, depth)), new Side(Piece.Wall(wall, width)),
                new Side(Piece.Wall(wall, depth)), new Side(Piece.Wall(wall, width))
            }
        };

        /// <summary>Adds a rectangular room behind a wall and shares that wall. Returns its index.</summary>
        public static int AddRoom(Apartment a, int room, int side, float depth, string wall)
        {
            Own(a, room, side);
            Room from = a.rooms[room];
            LayoutSide s = ApartmentLayout.Build(from).Sides[side];
            float length = s.Length, thickness = Thickness(s);
            Vector2 near = s.Start + s.Outward * thickness, far = s.End + s.Outward * (thickness + depth);
            bool alongX = Mathf.Abs(s.Direction.x) > 0.5f;
            Room added = Rectangle(FreeName(a), Round(alongX ? length : depth), Round(alongX ? depth : length), from.ceilingHeight, wall);
            added.origin = Vector2.Min(near, far);
            (added.floor, added.ceiling, added.below, added.above) = (from.floor, from.ceiling, from.below, from.above);
            a.rooms.Add(added);
            LayoutRoom layout = ApartmentLayout.Build(added);
            List<LayoutRoom> all = ApartmentLayout.Build(a);
            for (int i = 0; i < 4; i++)
                if (Covered(all, a.rooms.Count - 1, layout.Sides[i], out _) > 0.99f) added.sides[i] = Side.Shared(added.sides[i].Length);
            return a.rooms.Count - 1;
        }

        public static void RemoveRoom(Apartment a, int room)
        {
            if (a.rooms.Count == 1) throw new LayoutException("An apartment needs at least one room.");
            foreach ((object thing, int home) in Homes(a)) if (home == room) Remove(a, thing);
            a.rooms.RemoveAt(room);
        }

        /// <summary>Moves a room with everything in it.</summary>
        public static void MoveRoom(Apartment a, int room, Vector2 origin)
        {
            Vector2 move = origin - a.rooms[room].origin;
            MoveThings(a, Homes(a), move, (home, _) => home == room);
            a.rooms[room].origin = origin;
        }

        /// <summary>Turns the corner at the end of a side into an inner corner, which makes an L-shaped room.</summary>
        public static void CutCorner(Apartment a, int room, int side, float along, float across)
        {
            Room r = a.rooms[room];
            Side first = Own(a, room, side), second = Own(a, room, (side + 1) % r.sides.Count);
            if (first.endsAtInnerCorner) throw new LayoutException("This corner already points inward.");
            Piece last = first.pieces[^1], next = second.pieces[0];
            if (last.IsOpening || next.IsOpening || last.width < along + Shortest || next.width < across + Shortest)
                throw new LayoutException($"The walls at this corner need at least {along + Shortest:F2} m and {across + Shortest:F2} m without windows or doors.");
            last.width = Round(last.width - along);
            next.width = Round(next.width - across);
            r.sides.Insert(side + 1, new Side(Piece.Wall(next.wall, across, next.otherSide)) { endsAtInnerCorner = true });
            r.sides.Insert(side + 2, new Side(Piece.Wall(last.wall, along, last.otherSide)));
        }

        // ---- Things in rooms ----

        public static IEnumerable<object> Things(Apartment a) => a.furniture.Cast<object>().Concat(a.fans)
            .Concat(a.airConditioners).Concat(a.heatSources).Concat(a.sensors).Concat(a.heatedFloors);

        public static void Remove(Apartment a, object thing)
        {
            switch (thing)
            {
                case Furniture item: a.furniture.Remove(item); break;
                case Fan fan: a.fans.Remove(fan); break;
                case AirConditioner unit: a.airConditioners.Remove(unit); break;
                case HeatSource source: a.heatSources.Remove(source); break;
                case Sensor sensor: a.sensors.Remove(sensor); break;
                case HeatedFloor floor: a.heatedFloors.Remove(floor); break;
            }
        }

        /// <summary>A point that is clearly inside the room the thing belongs to.</summary>
        public static Vector3 Middle(object thing) => thing switch
        {
            Furniture item => item.position + item.size / 2,
            Fan fan => fan.position,
            AirConditioner unit => unit.position + unit.direction.normalized * unit.depth / 2,
            HeatSource source => source.position + source.size / 2,
            Sensor sensor => sensor.position,
            HeatedFloor floor => new Vector3(floor.Area.center.x, 0, floor.Area.center.y),
            _ => throw new ArgumentException("Not a thing in a room")
        };

        public static void Move(object thing, Vector3 by)
        {
            switch (thing)
            {
                case Furniture item: item.position += by; break;
                case Fan fan: fan.position += by; break;
                case AirConditioner unit: unit.position += by; break;
                case HeatSource source: source.position += by; break;
                case Sensor sensor: sensor.position += by; break;
                case HeatedFloor floor: floor.position += Flat(by); break;
            }
        }

        /// <summary>Moves a thing inside its room or to another one. What hangs on a wall goes to the nearest one.</summary>
        public static void Drop(Apartment a, object thing, Vector3 by)
        {
            Vector3 target = Middle(thing) + by;
            if (RoomAt(ApartmentLayout.Build(a), Flat(target)) < 0) throw new LayoutException("Drop it inside a room.");
            if (thing is AirConditioner unit)
            {
                AirConditioner hung = AcPlaces.Hang(a, unit, target);
                (unit.position, unit.direction) = (hung.position, hung.direction);
            }
            else if (thing is HeatSource { water: > 0 }) PutOnWall(a, thing, target);
            else Move(thing, by);
        }

        // ---- Heated floors ----

        static Rect Outline(LayoutRoom room)
        {
            Vector2 low = room.Sides[0].Start, high = low;
            foreach (LayoutSide side in room.Sides) (low, high) = (Vector2.Min(low, side.Start), Vector2.Max(high, side.Start));
            return new Rect(low, high - low);
        }

        /// <summary>A heated floor for a whole room, except along the walls. In a room with an inner corner it is a smaller one.</summary>
        public static HeatedFloor AddHeatedFloor(Apartment a, int room, Vector2 middle)
        {
            LayoutRoom home = ApartmentLayout.Build(a)[room];
            Rect all = Outline(home);
            const float edge = 0.2f;
            var size = new Vector2(1.5f, 1.5f);
            var floor = new HeatedFloor
            {
                Area = home.Sides.Count == 4 && all.width > 1 && all.height > 1
                    ? new Rect(all.position + Vector2.one * edge, all.size - Vector2.one * 2 * edge) : new Rect(middle - size / 2, size)
            };
            a.heatedFloors.Add(floor);
            return floor;
        }

        /// <summary>Which edges a point on a rectangle grips: -1, 0 or 1 across x and z. All zero is the middle.</summary>
        public static Vector2Int EdgesAt(Rect area, Vector2 p)
        {
            Vector2Int grip = default;
            for (int axis = 0; axis < 2; axis++)
            {
                float near = Mathf.Min(0.2f, area.size[axis] / 4);
                grip[axis] = p[axis] < area.min[axis] + near ? -1 : p[axis] > area.max[axis] - near ? 1 : 0;
            }
            return grip;
        }

        /// <summary>The rectangle after dragging it or its edges, kept inside the room under its middle.</summary>
        public static Rect DragArea(IReadOnlyList<LayoutRoom> layout, Rect area, Vector2Int edges, Vector2 by)
        {
            by = new Vector2(Mathf.Round(by.x * 20) / 20, Mathf.Round(by.y * 20) / 20);
            bool move = edges == Vector2Int.zero;
            int home = RoomAt(layout, move ? area.center + by : area.center);
            if (home < 0) return area;
            Rect room = Outline(layout[home]);
            Vector2 low = area.min, high = area.max;
            for (int axis = 0; axis < 2; axis++)
            {
                if (move)
                {
                    float size = Mathf.Min(high[axis] - low[axis], room.size[axis]);
                    low[axis] = Mathf.Clamp(low[axis] + by[axis], room.min[axis], room.max[axis] - size);
                    high[axis] = low[axis] + size;
                }
                else if (edges[axis] < 0) low[axis] = Mathf.Clamp(low[axis] + by[axis], room.min[axis], high[axis] - HeatedFloor.Smallest);
                else if (edges[axis] > 0) high[axis] = Mathf.Clamp(high[axis] + by[axis], low[axis] + HeatedFloor.Smallest, room.max[axis]);
            }
            return new Rect(low, high - low);
        }

        /// <summary>Cuts heated floors off at walls that moved, and refuses what still doesn't fit.</summary>
        static void FitHeatedFloors(Apartment a)
        {
            if (a.heatedFloors.Count == 0) return;
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            foreach (HeatedFloor floor in a.heatedFloors)
            {
                int home = RoomAt(layout, floor.Area.center);
                if (home < 0) throw new LayoutException($"{floor.name} would not be inside a room. Move or remove it first.");
                Rect room = Outline(layout[home]);
                Vector2 low = Vector2.Max(floor.Area.min, room.min), high = Vector2.Min(floor.Area.max, room.max);
                floor.position = new Vector2(Round(low.x), Round(low.y));
                floor.size = new Vector2(Round(high.x - low.x), Round(high.y - low.y));
                if (floor.size.x < HeatedFloor.Smallest - 1e-3f || floor.size.y < HeatedFloor.Smallest - 1e-3f)
                    throw new LayoutException($"{floor.name} must be at least {HeatedFloor.Smallest:F1} m wide.");
                foreach (LayoutSide side in layout[home].Sides)
                {
                    // Only an inner corner can lie inside the rectangle.
                    Vector2 p = side.Start;
                    if (p.x > low.x + 0.01f && p.x < high.x - 0.01f && p.y > low.y + 0.01f && p.y < high.y - 0.01f)
                        throw new LayoutException($"{floor.name} must be a rectangle inside {layout[home].Source.name}. Use two for a room with an inner corner.");
                    Vector2 q = side.End;
                    bool alongX = Mathf.Abs(side.Direction.x) > 0.5f;
                    int across = alongX ? 1 : 0, along = 1 - across;
                    if (p[across] > low[across] + 0.01f && p[across] < high[across] - 0.01f &&
                        Mathf.Min(p[along], q[along]) < high[along] - 0.01f && Mathf.Max(p[along], q[along]) > low[along] + 0.01f)
                        throw new LayoutException($"{floor.name} must be a rectangle inside {layout[home].Source.name}. Use two for a room with an inner corner.");
                }
            }
            for (int i = 0; i < a.heatedFloors.Count; i++)
                for (int j = i + 1; j < a.heatedFloors.Count; j++)
                {
                    Rect one = a.heatedFloors[i].Area, two = a.heatedFloors[j].Area;
                    Vector2 shared = Vector2.Min(one.max, two.max) - Vector2.Max(one.min, two.min);
                    if (shared.x > 0.01f && shared.y > 0.01f) throw new LayoutException("Two heated floors would overlap. Make the first one smaller or move it.");
                }
        }

        /// <summary>Turns a thing by a quarter around its middle.</summary>
        public static void Turn(object thing)
        {
            Vector3 middle = Middle(thing);
            switch (thing)
            {
                case Furniture item:
                    item.size = new Vector3(item.size.z, item.size.y, item.size.x);
                    item.position = middle - item.size / 2;
                    break;
                case HeatSource source:
                    source.size = new Vector3(source.size.z, source.size.y, source.size.x);
                    source.position = middle - source.size / 2;
                    break;
                case HeatedFloor floor:
                    floor.size = new Vector2(floor.size.y, floor.size.x);
                    floor.position = Flat(middle) - floor.size / 2;
                    break;
                case Fan fan: fan.direction = Quarter(fan.direction); break;
                case AirConditioner unit: unit.direction = Quarter(unit.direction); break;
            }
        }

        static Vector3 Quarter(Vector3 v) => new(v.z, v.y, -v.x);

        /// <summary>Hangs a device on the wall nearest to a point: an air conditioner by its back, a radiator by its long side.</summary>
        public static void PutOnWall(Apartment a, object thing, Vector3 point)
        {
            var p = new Vector2(point.x, point.z);
            int home = RoomAt(ApartmentLayout.Build(a), p);
            if (home < 0) throw new LayoutException("Choose a place inside a room.");
            LayoutSide best = null;
            float distance = float.MaxValue;
            foreach (LayoutSide side in ApartmentLayout.Build(a.rooms[home]).Sides)
            {
                float along = Vector2.Dot(p - side.Start, side.Direction);
                if (along < 0 || along > side.Length) continue;
                float away = -Vector2.Dot(p - side.Start, side.Outward);
                if (away < 0 || away >= distance) continue;
                (best, distance) = (side, away);
            }
            if (best == null) throw new LayoutException("There is no wall near this place.");
            float width = thing is AirConditioner ac ? ac.width : thing is HeatSource h ? Mathf.Max(h.size.x, h.size.z) : 0;
            if (width > best.Length) throw new LayoutException($"This wall is only {best.Length:F2} m long.");
            float at = Mathf.Clamp(Vector2.Dot(p - best.Start, best.Direction), width / 2, best.Length - width / 2);
            Vector2 back = best.Start + best.Direction * at;
            Vector2 inward = -best.Outward;
            if (thing is AirConditioner unit)
            {
                unit.position = new Vector3(Round(back.x), unit.position.y, Round(back.y));
                unit.direction = new Vector3(Mathf.Round(inward.x), 0, Mathf.Round(inward.y));
            }
            else if (thing is HeatSource source)
            {
                float depth = Mathf.Min(source.size.x, source.size.z);
                bool alongX = Mathf.Abs(best.Direction.x) > 0.5f;
                source.size = new Vector3(alongX ? width : depth, source.size.y, alongX ? depth : width);
                Vector2 middle = back + inward * depth / 2;
                source.position = new Vector3(Round(middle.x - source.size.x / 2), source.position.y, Round(middle.y - source.size.z / 2));
            }
        }

        static Dictionary<object, int> Homes(Apartment a)
        {
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            return Things(a).ToDictionary(t => t, t => RoomAt(layout, Flat(Middle(t))));
        }

        static void MoveThings(Apartment a, Dictionary<object, int> homes, Vector2 by, Func<int, Vector2, bool> follows)
        {
            var move = new Vector3(by.x, 0, by.y);
            foreach ((object thing, int home) in homes)
            {
                Vector3 middle = Middle(thing);
                if (thing is HeatSource source && follows(home, Flat(source.sensor))) source.sensor += move;
                if (follows(home, Flat(middle))) Move(thing, move);
            }
        }

        static Vector2 Flat(Vector3 v) => new(v.x, v.z);

        /// <summary>Index of the room at a place, or -1.</summary>
        public static int RoomAt(IReadOnlyList<LayoutRoom> rooms, Vector2 p)
        {
            for (int i = 0; i < rooms.Count; i++) if (Contains(rooms[i], p)) return i;
            return -1;
        }

        static bool Contains(LayoutRoom room, Vector2 p)
        {
            bool inside = false;
            foreach (LayoutSide side in room.Sides)
            {
                Vector2 a = side.Start, b = side.End;
                if (a.y > p.y != b.y > p.y && p.x < a.x) inside = !inside;
            }
            return inside;
        }

        // ---- Keeping it whole ----

        /// <summary>How much of a side lies against walls of other rooms, from 0 to 1, and the type of that wall.</summary>
        static float Covered(IReadOnlyList<LayoutRoom> rooms, int room, LayoutSide side, out LayoutPiece wall)
        {
            wall = null;
            int hits = 0, samples = Mathf.Max(4, Mathf.CeilToInt(side.Length / 0.05f));
            for (int i = 0; i < samples; i++)
            {
                Vector2 p = side.Start + side.Direction * (side.Length * (i + 0.5f) / samples);
                LayoutPiece found = null;
                for (int r = 0; r < rooms.Count && found == null; r++)
                {
                    if (r == room) continue;
                    foreach (LayoutSide other in rooms[r].Sides)
                    {
                        if (other.Source.ownedByOtherRoom || Vector2.Dot(other.Outward, side.Outward) > -0.5f) continue;
                        float along = Vector2.Dot(p - other.Start, other.Direction), away = Vector2.Dot(p - other.Start, other.Outward);
                        if (along < -Tolerance || along > other.Length + Tolerance || Mathf.Abs(away - Thickness(other)) > 0.02f) continue;
                        found = other.Pieces.First(x => along <= x.Along + x.Width || x == other.Pieces[^1]);
                    }
                }
                if (found == null) continue;
                hits++;
                wall ??= found;
            }
            return (float)hits / samples;
        }

        static Dictionary<Side, string> SharedWalls(Apartment a)
        {
            var result = new Dictionary<Side, string>();
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            for (int r = 0; r < layout.Count; r++)
                foreach (LayoutSide side in layout[r].Sides)
                    if (side.Source.ownedByOtherRoom && Covered(layout, r, side, out LayoutPiece wall) > 0) result[side.Source] = wall.Wall.Id;
            return result;
        }

        /// <summary>Gives a side its own wall when its neighbour is gone, and updates what is behind every wall.</summary>
        static void Relink(Apartment a, Dictionary<Side, string> walls)
        {
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            bool changed = false;
            for (int r = 0; r < layout.Count; r++)
                foreach (LayoutSide side in layout[r].Sides)
                {
                    if (!side.Source.ownedByOtherRoom || Covered(layout, r, side, out _) > 0.1f) continue;
                    float length = side.Length;
                    side.Source.ownedByOtherRoom = false;
                    side.Source.pieces = new List<Piece> { Piece.Wall(walls.TryGetValue(side.Source, out string type) ? type : "E2", length) };
                    changed = true;
                }
            if (changed) layout = ApartmentLayout.Build(a);
            foreach (LayoutSide side in layout.SelectMany(r => r.Sides))
                foreach (LayoutPiece piece in side.Pieces)
                {
                    Vector2 behind = side.Start + side.Direction * (piece.Along + piece.Width / 2) + side.Outward * (Thickness(side) + 0.05f);
                    bool room = RoomAt(layout, behind) >= 0;
                    if (room) piece.Source.otherSide = OtherSide.Room;
                    else if (piece.Source.otherSide == OtherSide.Room) piece.Source.otherSide = OtherSide.Outdoors;
                }
        }

        /// <summary>Throws a <see cref="LayoutException"/> that says what doesn't fit together.</summary>
        public static void Check(Apartment a)
        {
            if (a.rooms.Count == 0) throw new LayoutException("An apartment needs at least one room.");
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            for (int i = 0; i < layout.Count; i++)
            {
                Room room = layout[i].Source;
                for (int j = i + 1; j < layout.Count; j++)
                    if (Overlap(layout[i], layout[j])) throw new LayoutException($"{room.name} and {layout[j].Source.name} overlap.");
                foreach (LayoutSide side in layout[i].Sides)
                {
                    if (side.Source.ownedByOtherRoom)
                    {
                        if (Covered(layout, i, side, out _) < 0.99f)
                            throw new LayoutException($"{room.name}: its {side.Length:F2} m side is longer than the wall it shares with the room next door.");
                        continue;
                    }
                    int samples = Mathf.Max(4, Mathf.CeilToInt(side.Length / 0.05f));
                    for (int k = 0; k < samples; k++)
                    {
                        Vector2 p = side.Start + side.Direction * (side.Length * (k + 0.5f) / samples) + side.Outward * (Thickness(side) - 0.01f);
                        int hit = RoomAt(layout, p);
                        if (hit >= 0 && hit != i)
                            throw new LayoutException($"The walls of {room.name} reach into {layout[hit].Source.name}. Move them apart.");
                    }
                }
            }
        }

        /// <summary>Whether two rooms with square corners cover the same floor anywhere.</summary>
        static bool Overlap(LayoutRoom a, LayoutRoom b)
        {
            List<float> Lines(Func<Vector2, float> pick) =>
                a.Sides.Concat(b.Sides).Select(s => pick(s.Start)).Distinct().OrderBy(v => v).ToList();
            List<float> xs = Lines(p => p.x), ys = Lines(p => p.y);
            for (int i = 0; i + 1 < xs.Count; i++)
                for (int j = 0; j + 1 < ys.Count; j++)
                {
                    if (xs[i + 1] - xs[i] < Tolerance || ys[j + 1] - ys[j] < Tolerance) continue;
                    var p = new Vector2((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2);
                    if (Contains(a, p) && Contains(b, p)) return true;
                }
            return false;
        }
    }
}
