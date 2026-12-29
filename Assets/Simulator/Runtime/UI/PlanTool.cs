using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace ThermalAirflow
{
    /// <summary>Editing on the plan, seen from above: draw rooms on empty ground, and drag walls, windows, rooms and devices.</summary>
    public sealed class PlanTool
    {
        enum Grip { None, Draw, Wall, Opening, Room, Thing, HeatedFloor }

        const float ClickPixels = 5;
        const string NewWall = "E2";

        readonly SimulatorApp app;
        readonly Label size;
        readonly Material highlight, window, door, gap;
        readonly Mesh cube;
        Grip grip;
        Selection held, covering;
        Vector2Int edges;
        Vector3 pressed;
        Vector2 from;
        float start;

        /// <summary>Where a wall was clicked last, just inside its room.</summary>
        public Vector3? Spot { get; private set; }

        EditSession Session => app.Session;

        public PlanTool(SimulatorApp app, VisualElement tags, Material highlight, Mesh cube)
        {
            this.app = app;
            this.highlight = highlight;
            this.cube = cube;
            window = new Material(highlight) { color = new Color(0.25f, 0.65f, 0.95f, 0.9f) };
            door = new Material(highlight) { color = new Color(0.55f, 0.36f, 0.2f, 0.9f) };
            gap = new Material(highlight) { color = new Color(0.95f, 0.95f, 0.95f, 0.8f) };
            size = tags.Text("", "tag", "mark");
            size.Show(false);
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(window);
            UnityEngine.Object.Destroy(door);
            UnityEngine.Object.Destroy(gap);
        }

        public void Stop()
        {
            grip = Grip.None;
            size.Show(false);
        }

        /// <summary>Returns whether the pointer belongs to the plan, so the view stays put.</summary>
        public bool Tick(Ray ray, bool overPanel, IPanel panel)
        {
            Vector3 mouse = Input.mousePosition;
            Vector3 ground = ray.GetPoint(-ray.origin.y / ray.direction.y);
            var at = new Vector2(ground.x, ground.z);
            DrawOpenings();
            if (Input.GetMouseButtonDown(0) && !overPanel)
            {
                pressed = mouse;
                from = at;
                Spot = null;
                Hold(ray, at);
            }
            if (grip == Grip.None) return false;

            bool dragged = (mouse - pressed).magnitude >= ClickPixels;
            (Action<Apartment> change, Rect box, string text) = dragged ? Plan(at) : default;
            size.Show(dragged && text != null);
            if (dragged && text != null)
            {
                size.text = text;
                Vector2 pointer = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(mouse.x, Screen.height - mouse.y));
                size.style.left = pointer.x + 16;
                size.style.top = pointer.y + 16;
                Box(highlight, box, 0.02f);
            }
            if (!Input.GetMouseButtonUp(0)) return true;

            Grip done = grip;
            Stop();
            if (!dragged) Session.Selected = covering.Kind == SelectionKind.Thing ? covering : Clicked(at);
            else if (!overPanel && change != null && Session.Do(change)) Session.Selected = done == Grip.Draw ? Selection.OfRoom(Session.Apartment.rooms.Count - 1) : held;
            return true;
        }

        void Hold(Ray ray, Vector2 at)
        {
            held = ApartmentPicker.Pick(Session.Apartment, app.Layout, ray, default);
            covering = default;
            if (held.Kind == SelectionKind.Thing && ApartmentEdit.Things(Session.Apartment).ElementAt(held.Thing) is HeatedFloor floor)
            {
                // It can cover a whole room, so it only moves once it is selected. Until then a drag moves the room.
                if (held.Equals(Session.Selected))
                {
                    grip = Grip.HeatedFloor;
                    edges = ApartmentEdit.EdgesAt(floor.Area, at);
                    return;
                }
                covering = held;
            }
            else if (held.Kind == SelectionKind.Thing)
            {
                grip = Grip.Thing;
                return;
            }
            if (ApartmentEdit.WallAt(app.Layout, at) is var (room, side, along))
            {
                int piece = PieceAt(room, side, along);
                LayoutSide wall = app.Layout[room].Sides[side];
                covering = default;
                Vector2 spot = wall.Start + wall.Direction * along - wall.Outward * 0.1f;
                Spot = new Vector3(spot.x, 0, spot.y);
                Piece source = Session.Apartment.rooms[room].sides[side].pieces[piece];
                grip = source.IsOpening ? Grip.Opening : Grip.Wall;
                held = source.IsOpening ? Selection.OfPiece(room, side, piece) : Selection.OfSide(room, side);
                start = Session.Apartment.rooms[room].sides[side].pieces.Take(piece).Sum(p => p.width);
                return;
            }
            int inside = ApartmentEdit.RoomAt(app.Layout, at);
            grip = inside >= 0 ? Grip.Room : Grip.Draw;
            held = inside >= 0 ? Selection.OfRoom(inside) : default;
        }

        /// <summary>A second click on a selected wall selects the stretch under the pointer.</summary>
        Selection Clicked(Vector2 at)
        {
            Selection now = Session.Selected;
            bool open = held.Kind == SelectionKind.Side && now.Kind is SelectionKind.Side or SelectionKind.Piece && now.Room == held.Room && now.Side == held.Side;
            return open && ApartmentEdit.WallAt(app.Layout, at) is var (room, side, along) && room == held.Room && side == held.Side
                ? Selection.OfPiece(room, side, PieceAt(room, side, along)) : held;
        }

        int PieceAt(int room, int side, float along)
        {
            List<Piece> pieces = Session.Apartment.rooms[room].sides[side].pieces;
            for (int i = 0; i < pieces.Count; i++)
            {
                along -= pieces[i].width;
                if (along <= 0) return i;
            }
            return pieces.Count - 1;
        }

        /// <summary>What letting go here would do, what it looks like, and its measurements.</summary>
        (Action<Apartment>, Rect, string) Plan(Vector2 at)
        {
            IReadOnlyList<LayoutRoom> layout = app.Layout;
            switch (grip)
            {
                case Grip.Draw:
                {
                    Vector2 a = default, b = default;
                    for (int axis = 0; axis < 2; axis++)
                    {
                        var lines = ApartmentEdit.PlanLines(layout, axis, from[1 - axis], at[1 - axis]);
                        (a[axis], b[axis]) = (ApartmentEdit.Snap(from[axis], lines, out _), ApartmentEdit.Snap(at[axis], lines, out _));
                    }
                    Vector2 low = Vector2.Min(a, b), extent = Vector2.Max(a, b) - low;
                    return (x => ApartmentEdit.DrawRoom(x, a, b, NewWall), new Rect(low, extent), $"{extent.x:0.00} × {extent.y:0.00} m, {extent.x * extent.y:0.0} m²");
                }
                case Grip.Wall:
                {
                    LayoutRoom room = layout[held.Room];
                    LayoutSide side = room.Sides[held.Side];
                    int axis = Mathf.Abs(side.Outward.x) > 0.5f ? 0 : 1;
                    float inner = side.Start[axis], thickness = side.Pieces.Max(p => p.Wall.Thickness);
                    var lines = ApartmentEdit.PlanLines(layout, axis, side.Start[1 - axis], side.End[1 - axis], held.Room);
                    // The rooms behind move along, so their side of this wall is no line to snap to.
                    lines.RemoveAll(l => Mathf.Abs(l.at - inner - side.Outward[axis] * thickness) < 0.02f);
                    float to = ApartmentEdit.Snap(inner + (at - from)[axis], lines, out _);
                    float by = (to - inner) * side.Outward[axis];
                    Vector2 shift = side.Outward * by;
                    float next = room.Sides[(held.Side + 1) % room.Sides.Count].Length + by;
                    return (x => ApartmentEdit.SlideWall(x, held.Room, held.Side, by),
                        Around(side.Start + shift, side.End + side.Outward * thickness + shift), $"{next:0.00} m from the wall across");
                }
                case Grip.Opening:
                {
                    LayoutSide side = layout[held.Room].Sides[held.Side];
                    List<Piece> pieces = side.Source.pieces;
                    float width = pieces[held.Piece].width;
                    (float least, float most) = ApartmentEdit.OpeningRange(side.Source, held.Piece);
                    float to = Mathf.Round((start + Vector2.Dot(at - from, side.Direction)) * 20) / 20;
                    to = Mathf.Clamp(to, least, most);
                    Vector2 low = side.Start + side.Direction * to;
                    return (x => ApartmentEdit.MoveOpening(x, held.Room, held.Side, held.Piece, to),
                        Around(low, low + side.Direction * width + side.Outward * side.Pieces.Max(p => p.Wall.Thickness)),
                        $"{to:0.00} m from the corner, {side.Length - to - width:0.00} m on the other side");
                }
                case Grip.HeatedFloor:
                {
                    var floor = (HeatedFloor)ApartmentEdit.Things(Session.Apartment).ElementAt(held.Thing);
                    Rect area = ApartmentEdit.DragArea(layout, floor.Area, edges, at - from);
                    return (x => ((HeatedFloor)ApartmentEdit.Things(x).ElementAt(held.Thing)).Area = area, area,
                        $"{area.width:0.00} × {area.height:0.00} m, {area.width * area.height:0.0} m²");
                }
                case Grip.Room:
                {
                    LayoutRoom room = layout[held.Room];
                    Rect box = Around(room.Sides.Select(s => s.Start).ToArray());
                    Vector2 by = at - from;
                    for (int axis = 0; axis < 2; axis++)
                    {
                        int other = 1 - axis;
                        var lines = ApartmentEdit.PlanLines(layout, axis, box.min[other] + by[other], box.max[other] + by[other], held.Room);
                        float low = box.min[axis] + by[axis], high = box.max[axis] + by[axis];
                        float first = ApartmentEdit.Snap(low, lines, out bool lowOn) - low, second = ApartmentEdit.Snap(high, lines, out bool highOn) - high;
                        // A wall nearby matters more than the grid.
                        bool useHigh = highOn && (!lowOn || Mathf.Abs(second) < Mathf.Abs(first));
                        by[axis] = ApartmentEdit.Round(by[axis] + (useHigh ? second : first));
                    }
                    return (x => ApartmentEdit.DragRoom(x, held.Room, by), new Rect(box.position + by, box.size), room.Source.name);
                }
                default:
                {
                    object thing = ApartmentEdit.Things(Session.Apartment).ElementAt(held.Thing);
                    Vector2 by = at - from;
                    by = new Vector2(Mathf.Round(by.x * 20) / 20, Mathf.Round(by.y * 20) / 20);
                    Matrix4x4 box = ApartmentPicker.Box(thing);
                    Vector3 a = box.MultiplyPoint3x4(Vector3.zero), b = box.MultiplyPoint3x4(Vector3.one);
                    return (x => ApartmentEdit.Drop(x, ApartmentEdit.Things(x).ElementAt(held.Thing), new Vector3(by.x, 0, by.y)),
                        Around(new Vector2(a.x, a.z) + by, new Vector2(b.x, b.z) + by), "");
                }
            }
        }

        static Rect Around(params Vector2[] points)
        {
            Vector2 low = points[0], high = points[0];
            foreach (Vector2 p in points) (low, high) = (Vector2.Min(low, p), Vector2.Max(high, p));
            return new Rect(low, high - low);
        }

        /// <summary>From above, the wall over a window hides it, so every opening gets a coloured bar.</summary>
        void DrawOpenings()
        {
            foreach (LayoutRoom room in app.Layout)
                foreach (LayoutSide side in room.Sides)
                    foreach (LayoutPiece piece in side.Pieces)
                    {
                        if (piece.Role != PieceRole.Opening) continue;
                        Vector2 low = side.Start + side.Direction * piece.Along;
                        Box(piece.Opening.Kind switch { OpeningKind.Window => window, OpeningKind.Door => door, _ => gap },
                            Around(low, low + side.Direction * piece.Width + side.Outward * piece.Wall.Thickness), room.Source.ceilingHeight);
                    }
        }

        void Box(Material material, Rect box, float height) => Graphics.RenderMesh(
            new RenderParams(material) { shadowCastingMode = ShadowCastingMode.Off }, cube, 0,
            Matrix4x4.TRS(new Vector3(box.xMin, height, box.yMin), Quaternion.identity, new Vector3(box.width, 0.02f, box.height)));
    }
}
