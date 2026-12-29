using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Finds what a ray hits and the box around what is selected. A box is a matrix that places the unit cube.</summary>
    public static class ApartmentPicker
    {
        public static Matrix4x4 Box(LayoutSide side, float along, float bottom, float width, float height, float thickness)
        {
            var outward = new Vector3(side.Outward.x, 0, side.Outward.y);
            Vector3 corner = new Vector3(side.Start.x, bottom, side.Start.y) + new Vector3(side.Direction.x, 0, side.Direction.y) * along;
            return Matrix4x4.TRS(corner, Quaternion.LookRotation(outward, Vector3.up), new Vector3(width, height, Mathf.Max(thickness, 0.02f)));
        }

        public static Matrix4x4 Box(object thing)
        {
            Matrix4x4 Upright(Vector3 low, Vector3 size) => Matrix4x4.TRS(low, Quaternion.identity, size);
            switch (thing)
            {
                case Furniture item: return Upright(item.position, item.size);
                case HeatSource source: return Upright(source.position, source.size);
                case HeatedFloor floor: return Flat(floor.Area, 0.01f);
                case Fan fan: return Upright(new Vector3(fan.position.x - 0.25f, 0, fan.position.z - 0.25f), new Vector3(0.5f, fan.position.y + 0.3f, 0.5f));
                case AirConditioner unit:
                    Quaternion turn = Quaternion.LookRotation(new Vector3(unit.direction.x, 0, unit.direction.z), Vector3.up);
                    return Matrix4x4.TRS(unit.position + turn * new Vector3(-unit.width / 2, -unit.height / 2, 0), turn,
                        new Vector3(unit.width, unit.height, unit.depth));
                default: return Upright(ApartmentEdit.Middle(thing) - Vector3.one * 0.1f, Vector3.one * 0.2f);
            }
        }

        static Matrix4x4 Flat(Rect area, float height) =>
            Matrix4x4.TRS(new Vector3(area.x, 0, area.y), Quaternion.identity, new Vector3(area.width, height, area.height));

        /// <summary>A heated floor with a handle at every corner.</summary>
        public static IEnumerable<Matrix4x4> Handles(Rect area)
        {
            yield return Flat(area, 0.01f);
            const float size = 0.16f;
            for (int i = 0; i < 4; i++)
                yield return Flat(new Rect(i % 2 == 0 ? area.xMin : area.xMax - size, i < 2 ? area.yMin : area.yMax - size, size, size), 0.03f);
        }

        static bool Hits(Matrix4x4 box, Ray ray, out float distance)
        {
            Matrix4x4 inverse = box.inverse;
            Vector3 origin = inverse.MultiplyPoint3x4(ray.origin), direction = inverse.MultiplyVector(ray.direction);
            float near = 0, far = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(direction[i]) < 1e-9f)
                {
                    if (origin[i] < 0 || origin[i] > 1) { distance = 0; return false; }
                    continue;
                }
                float a = -origin[i] / direction[i], b = (1 - origin[i]) / direction[i];
                near = Mathf.Max(near, Mathf.Min(a, b));
                far = Mathf.Min(far, Mathf.Max(a, b));
            }
            // The matrix keeps distances along the ray, because the direction is not normalised again.
            distance = near;
            return near <= far;
        }

        /// <summary>The nearest thing, piece or floor. A wall gives its whole side unless that side is selected already.</summary>
        public static Selection Pick(Apartment apartment, IReadOnlyList<LayoutRoom> layout, Ray ray, Selection now)
        {
            Selection best = default;
            float nearest = float.MaxValue;
            void Offer(Matrix4x4 box, Selection selection)
            {
                if (!Hits(box, ray, out float distance) || distance >= nearest) return;
                (nearest, best) = (distance, selection);
            }

            int index = 0;
            foreach (object thing in ApartmentEdit.Things(apartment)) Offer(Box(thing), Selection.OfThing(index++));
            for (int r = 0; r < layout.Count; r++)
                for (int s = 0; s < layout[r].Sides.Count; s++)
                {
                    LayoutSide side = layout[r].Sides[s];
                    bool open = now.Kind is SelectionKind.Side or SelectionKind.Piece && now.Room == r && now.Side == s;
                    foreach (LayoutPiece piece in side.Pieces)
                        // Where there is no wall, only the strip on the floor can be clicked, so the room behind stays in reach.
                        Offer(Box(side, piece.Along, piece.Bottom, piece.Width, piece.Source.IsGap && piece.Role == PieceRole.Opening ? 0.02f : piece.Height, piece.Wall.Thickness),
                            open || piece.Role == PieceRole.Opening ? Selection.OfPiece(r, s, side.Source.pieces.IndexOf(piece.Source)) : Selection.OfSide(r, s));
                }
            if (ray.direction.y < 0)
            {
                float distance = -ray.origin.y / ray.direction.y;
                Vector3 floor = ray.GetPoint(distance);
                int room = ApartmentEdit.RoomAt(layout, new Vector2(floor.x, floor.z));
                if (room >= 0 && distance < nearest) best = Selection.OfRoom(room);
            }
            return best;
        }

        public static IEnumerable<Matrix4x4> Boxes(Apartment apartment, IReadOnlyList<LayoutRoom> layout, Selection selected)
        {
            if (selected.Kind == SelectionKind.Thing)
            {
                object thing = ApartmentEdit.Things(apartment).ElementAt(selected.Thing);
                if (thing is HeatedFloor floor)
                    foreach (Matrix4x4 box in Handles(floor.Area)) yield return box;
                else yield return Box(thing);
                yield break;
            }
            if (selected.Kind is not (SelectionKind.Side or SelectionKind.Piece)) yield break;
            LayoutRoom room = layout[selected.Room];
            LayoutSide side = room.Sides[selected.Side];
            if (selected.Kind == SelectionKind.Side || side.Pieces.Count == 0)
            {
                yield return Box(side, 0, 0, side.Length, room.Source.ceilingHeight, side.Pieces.Count == 0 ? 0.05f : side.Pieces.Max(p => p.Wall.Thickness));
                yield break;
            }
            Piece source = side.Source.pieces[selected.Piece];
            foreach (LayoutPiece piece in side.Pieces)
                if (piece.Source == source && (piece.Role is PieceRole.Opening or PieceRole.Wall))
                    yield return Box(side, piece.Along, piece.Bottom, piece.Width, piece.Height, piece.Wall.Thickness);
        }
    }
}
