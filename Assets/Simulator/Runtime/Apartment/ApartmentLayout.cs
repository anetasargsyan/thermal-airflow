using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    public enum PieceRole { Wall, Opening, Bottom, Top }

    /// <summary>A rectangle of a side with everything the simulator needs, so nothing has to cut holes in walls.</summary>
    public sealed class LayoutPiece
    {
        public PieceRole Role;
        public Piece Source;
        /// <summary>Metres from the start of the side and from the floor.</summary>
        public float Along, Bottom, Width, Height;
        /// <summary>For an opening, the wall it sits in.</summary>
        public WallType Wall;
        /// <summary>Only for the opening itself.</summary>
        public OpeningType Opening;

        public float Area => Width * Height;
        public float UValue => Opening != null ? Opening.UValue : Wall.UValue;
        /// <summary>Steady heat flow in W through the closed piece.</summary>
        public float HeatLoss(float inside, float outside) => UValue * Area * (inside - outside);
    }

    public sealed class LayoutSide
    {
        public Side Source;
        public Vector2 Start, Direction;
        public float Length;
        public List<LayoutPiece> Pieces = new();

        /// <summary>Points out of the room.</summary>
        public Vector2 Outward => new(-Direction.y, Direction.x);
        public Vector2 End => Start + Direction * Length;
    }

    public sealed class LayoutRoom
    {
        public Room Source;
        public List<LayoutSide> Sides = new();
        public float FloorArea;
        public float Volume => FloorArea * Source.ceilingHeight;
    }

    public sealed class LayoutException : Exception
    {
        public LayoutException(string message) : base(message) { }
    }

    /// <summary>Turns what the user typed into positioned pieces, or explains what doesn't fit.</summary>
    public static class ApartmentLayout
    {
        /// <summary>Slivers and mismatches under a millimetre are treated as zero.</summary>
        public const float Tolerance = 0.001f;

        public static List<LayoutRoom> Build(Apartment apartment) => apartment.rooms.Select(Build).ToList();

        public static LayoutRoom Build(Room room)
        {
            if (!(room.ceilingHeight > 0)) throw new LayoutException($"{room.name}: the ceiling height must be above zero.");
            if (room.sides.Count < 4) throw new LayoutException($"{room.name}: a room needs at least four sides.");

            var result = new LayoutRoom { Source = room };
            Vector2 position = room.origin, direction = Vector2.up;
            foreach (Side side in room.sides)
            {
                LayoutSide built = BuildSide(side, room.ceilingHeight, room.name);
                built.Start = position;
                built.Direction = direction;
                position = built.End;
                result.Sides.Add(built);
                direction = side.endsAtInnerCorner
                    ? new Vector2(-direction.y, direction.x)
                    : new Vector2(direction.y, -direction.x);
            }

            Vector2 gap = position - room.origin;
            if (gap.magnitude > Tolerance || (direction - Vector2.up).sqrMagnitude > Tolerance)
                throw new LayoutException($"{room.name}: the sides don't meet. The last one ends " +
                                          $"{Mathf.Abs(gap.x):F2} m × {Mathf.Abs(gap.y):F2} m from the first.");

            // Shoelace formula. Clockwise outlines come out positive with this sign.
            float doubled = result.Sides.Sum(s => s.End.x * s.Start.y - s.Start.x * s.End.y);
            if (doubled <= 0) throw new LayoutException($"{room.name}: the sides cross each other.");
            result.FloorArea = doubled / 2f;
            return result;
        }

        public static LayoutSide BuildSide(Side side, float ceilingHeight, string where = "Side")
        {
            var result = new LayoutSide { Source = side, Length = side.Length };
            if (side.pieces.Any(p => !(p.width > 0))) throw new LayoutException($"{where}: every piece needs a width above zero.");
            if (side.ownedByOtherRoom) return result;

            float along = 0;
            for (int i = 0; i < side.pieces.Count; i++)
            {
                Piece piece = side.pieces[i];
                WallType wall = Library.Wall(WallFor(side, i, where));
                if (!piece.IsOpening)
                {
                    Add(result, PieceRole.Wall, piece, along, 0, ceilingHeight, wall, null);
                }
                else
                {
                    OpeningType type = Library.Opening(piece.opening);
                    if (piece.sill < 0 || !(piece.height > 0))
                        throw new LayoutException($"{where}: {type.Name} needs a height above zero and can't start below the floor.");
                    if (piece.state == OpeningState.Tilted && !type.CanTilt)
                        throw new LayoutException($"{where}: {type.Name} doesn't tilt.");
                    float top = ceilingHeight - piece.sill - piece.height;
                    if (top < -Tolerance)
                    {
                        float largest = ceilingHeight - piece.sill;
                        throw new LayoutException(largest > 0
                            ? $"{where}: {type.Name} doesn't fit under the ceiling. The largest height is {largest:F2} m."
                            : $"{where}: {type.Name} starts above the ceiling.");
                    }
                    if (piece.sill > Tolerance) Add(result, PieceRole.Bottom, piece, along, 0, piece.sill, wall, null);
                    Add(result, PieceRole.Opening, piece, along, piece.sill, piece.height, wall, type);
                    if (top > Tolerance) Add(result, PieceRole.Top, piece, along, piece.sill + piece.height, top, wall, null);
                }
                along += piece.width;
            }
            return result;
        }

        static void Add(LayoutSide side, PieceRole role, Piece source, float along, float bottom, float height,
            WallType wall, OpeningType opening) =>
            side.Pieces.Add(new LayoutPiece
            {
                Role = role, Source = source, Along = along, Bottom = bottom,
                Width = source.width, Height = height, Wall = wall, Opening = opening
            });

        /// <summary>A piece without a wall type takes it from the nearest piece that has one, preferring the left.</summary>
        static string WallFor(Side side, int index, string where)
        {
            for (int d = 0; d < side.pieces.Count; d++)
            {
                if (index - d >= 0 && !string.IsNullOrEmpty(side.pieces[index - d].wall)) return side.pieces[index - d].wall;
                if (index + d < side.pieces.Count && !string.IsNullOrEmpty(side.pieces[index + d].wall)) return side.pieces[index + d].wall;
            }
            throw new LayoutException($"{where}: choose a wall type for this side.");
        }
    }
}
