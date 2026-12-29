using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Places on the walls where an air conditioner could hang, to compare with each other.</summary>
    public static class AcPlaces
    {
        public const int Most = 6;
        const float FromCeiling = 0.05f, Near = 0.5f;

        /// <summary>The unit to move around: the apartment's own, or a common one that suits the weather if it has none.</summary>
        public static AirConditioner Model(Apartment a, int index) => index < a.airConditioners.Count ? a.airConditioners[index]
            : a.outdoorTemperature < 18 ? new AirConditioner { mode = DeviceMode.Heat, target = 22 } : new AirConditioner();

        /// <summary>A copy of the unit on the wall nearest to a point. Throws if a window or door is in the way.</summary>
        public static AirConditioner At(Apartment a, AirConditioner model, Vector3 point)
        {
            var unit = JsonUtility.FromJson<AirConditioner>(JsonUtility.ToJson(model));
            ApartmentEdit.PutOnWall(a, unit, point);
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            int home = Home(layout, unit);
            float highest = layout[home].Source.ceilingHeight - unit.height / 2 - FromCeiling;
            unit.position.y = Mathf.Min(unit.position.y, highest);
            foreach (LayoutSide side in layout[home].Sides)
            {
                if (!Behind(side, unit, out float along)) continue;
                if (Blocks(side, unit).Any(p => p.Along < along + unit.width / 2 - 0.01f && p.Along + p.Width > along - unit.width / 2 + 0.01f))
                    throw new LayoutException("A window or door is in the way there. Choose a free stretch of wall.");
            }
            return unit;
        }

        /// <summary>The middle of the longest free stretch of every outer wall, because the outdoor unit goes behind it.</summary>
        public static List<Vector3> Suggest(Apartment a, AirConditioner model)
        {
            var places = new List<(float free, Vector3 point)>();
            foreach (LayoutRoom room in ApartmentLayout.Build(a))
                foreach (LayoutSide side in room.Sides)
                {
                    float from = 0, longest = 0, middle = 0;
                    foreach (LayoutPiece block in Blocks(side, model).OrderBy(p => p.Along).Append(null))
                    {
                        float to = block?.Along ?? side.Length;
                        if (to - from > longest) (longest, middle) = (to - from, (from + to) / 2);
                        if (block != null) from = block.Along + block.Width;
                    }
                    if (longest < model.width) continue;
                    LayoutPiece behind = side.Pieces.FirstOrDefault(p => middle >= p.Along && middle <= p.Along + p.Width);
                    if (behind == null || behind.Source.otherSide != OtherSide.Outdoors) continue;
                    Vector2 at = side.Start + side.Direction * middle - side.Outward * 0.1f;
                    places.Add((longest, new Vector3(at.x, 0, at.y)));
                }
            return places.OrderByDescending(p => p.free).Select(p => p.point).ToList();
        }

        /// <summary>A copy of the unit on the wall nearest to a point, moved along it to the nearest stretch without windows or doors.</summary>
        public static AirConditioner Hang(Apartment a, AirConditioner model, Vector3 point)
        {
            var unit = JsonUtility.FromJson<AirConditioner>(JsonUtility.ToJson(model));
            ApartmentEdit.PutOnWall(a, unit, point);
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            int home = Home(layout, unit);
            unit.position.y = Mathf.Min(unit.position.y, layout[home].Source.ceilingHeight - unit.height / 2 - FromCeiling);
            foreach (LayoutSide side in layout[home].Sides)
            {
                if (!Behind(side, unit, out float along)) continue;
                // A shared wall has its windows and doors on the side of the room that owns it.
                var taken = Blocks(side, unit).Select(p => (low: p.Along, high: p.Along + p.Width)).ToList();
                if (side.Source.ownedByOtherRoom)
                    foreach (LayoutSide other in layout.Where((_, i) => i != home).SelectMany(r => r.Sides))
                    {
                        if (other.Source.ownedByOtherRoom || !ApartmentEdit.Faces(side, other)) continue;
                        float gap = Vector2.Dot(other.Start - side.Start, side.Outward);
                        if (gap < 0 || gap > other.Pieces.Max(p => p.Wall.Thickness) + 0.02f) continue;
                        float end = ApartmentEdit.Along(side, other).high;
                        taken.AddRange(Blocks(other, unit).Select(p => (end - p.Along - p.Width, end - p.Along)));
                    }
                float from = 0, best = 0, away = float.MaxValue;
                foreach ((float low, float high) in taken.OrderBy(t => t.low).Append((side.Length, side.Length)))
                {
                    if (low - from >= unit.width)
                    {
                        float at = Mathf.Clamp(along, from + unit.width / 2, low - unit.width / 2);
                        if (Mathf.Abs(at - along) < away) (best, away) = (at, Mathf.Abs(at - along));
                    }
                    from = Mathf.Max(from, high);
                }
                if (away == float.MaxValue)
                    throw new LayoutException($"{unit.name} is {unit.width:F2} m wide and doesn't fit on this wall between the windows and doors.");
                Vector2 place = side.Start + side.Direction * best;
                unit.position = new Vector3(ApartmentEdit.Round(place.x), unit.position.y, ApartmentEdit.Round(place.y));
                break;
            }
            return unit;
        }

        /// <summary>Whether two places are so close that comparing them says nothing.</summary>
        public static bool Same(AirConditioner a, AirConditioner b) =>
            Vector3.Dot(a.direction, b.direction) > 0.5f && Vector3.Distance(a.position, b.position) < Near;

        /// <summary>Which wall was clicked, seen from the room the user looks into. Null if it was no wall.</summary>
        public static Vector3? Clicked(Apartment a, IReadOnlyList<LayoutRoom> layout, Ray ray)
        {
            Selection hit = ApartmentPicker.Pick(a, layout, ray, default);
            if (hit.Kind == SelectionKind.Thing) return ApartmentEdit.Middle(ApartmentEdit.Things(a).ElementAt(hit.Thing));
            if (hit.Kind is not (SelectionKind.Side or SelectionKind.Piece)) return null;
            LayoutSide side = layout[hit.Room].Sides[hit.Side];
            var direction = new Vector2(ray.direction.x, ray.direction.z);
            var origin = new Vector2(ray.origin.x, ray.origin.z);
            float toward = Vector2.Dot(direction, side.Outward);
            float thickness = side.Pieces.Max(p => p.Wall.Thickness);
            if (Mathf.Abs(toward) < 1e-4f) return null;
            float distance = (Vector2.Dot(side.Start - origin, side.Outward) + (toward < 0 ? thickness : 0)) / toward;
            float along = Mathf.Clamp(Vector2.Dot(origin + direction * distance - side.Start, side.Direction), 0.01f, side.Length - 0.01f);
            Vector2 wall = side.Start + side.Direction * along, outside = wall + side.Outward * (thickness + 0.1f);
            // A wall between two rooms is seen from the side the user looks at. An outer wall always means its room.
            Vector2 at = toward < 0 && ApartmentEdit.RoomAt(layout, outside) >= 0 ? outside : wall - side.Outward * 0.1f;
            return new Vector3(at.x, 0, at.y);
        }

        /// <summary>The apartment as it is and with the unit at every place.</summary>
        public static List<ComparisonCase> Cases(Apartment a, int index, IReadOnlyList<Vector3> places)
        {
            AirConditioner model = Model(a, index);
            if (model.mode == DeviceMode.Off) throw new LayoutException($"Switch {model.name} to heating or cooling first.");
            var cases = new List<ComparisonCase>();
            List<LayoutRoom> layout = ApartmentLayout.Build(a);
            if (index < a.airConditioners.Count) cases.Add(new ComparisonCase { Name = $"Now ({RoomName(layout, model)})", Apartment = ScenarioFile.Copy(a) });
            for (int i = 0; i < places.Count; i++)
            {
                AirConditioner unit = At(a, model, places[i]);
                Apartment copy = ScenarioFile.Copy(a);
                Put(copy, index, unit);
                cases.Add(new ComparisonCase { Name = $"{i + 1} ({RoomName(layout, unit)})", Apartment = copy, Unit = unit, UnitIndex = index });
            }
            if (cases.Count < 2) throw new LayoutException(cases.Count == 0 ? "Mark at least two places." : "Mark at least one place.");
            return cases;
        }

        /// <summary>Moves the unit there, or adds it to an apartment that has none.</summary>
        public static void Put(Apartment a, int index, AirConditioner unit)
        {
            unit = JsonUtility.FromJson<AirConditioner>(JsonUtility.ToJson(unit));
            if (index >= a.airConditioners.Count) a.airConditioners.Add(unit);
            else (a.airConditioners[index].position, a.airConditioners[index].direction) = (unit.position, unit.direction);
        }

        /// <summary>Says which place got the rooms closest to the wanted temperature, or that it hardly matters.</summary>
        public static string Verdict(Comparison comparison)
        {
            var done = comparison.Cases.Where(c => c.Result != null && c.Apartment.airConditioners.Count > 0).ToList();
            ComparisonCase moved = done.FirstOrDefault(c => c.Unit != null);
            if (!comparison.Finished || moved == null || done.Count < 2) return "";
            float target = moved.Apartment.airConditioners[moved.UnitIndex].target;
            float Away(ComparisonCase c) => c.Result.Rooms.Average(r => Mathf.Abs(r.Mean - target));
            var order = done.OrderBy(Away).ToList();
            float best = Away(order[0]);
            List<ComparisonCase> equal = order.Where(c => Away(c) < best + 0.1f).ToList();
            string minutes = $"after {comparison.Seconds / 60:F0} minutes";
            if (equal.Count == done.Count) return $"The place hardly matters here: {minutes}, every place gets the rooms equally close to {target:F1} °C, within 0.1 °C.";
            string away = $"{best:F1} °C from the wanted {target:F1} °C on average";
            return equal.Count == 1 ? $"Best place: {order[0].Name}. Its rooms are {away} {minutes}."
                : $"About equally good: {string.Join(" and ", equal.Select(c => c.Name))}. Their rooms are {away} {minutes}.";
        }

        static string RoomName(IReadOnlyList<LayoutRoom> layout, AirConditioner unit) =>
            Home(layout, unit) is var home && home >= 0 ? layout[home].Source.name : "outside";

        static int Home(IReadOnlyList<LayoutRoom> layout, AirConditioner unit)
        {
            Vector3 middle = ApartmentEdit.Middle(unit);
            return ApartmentEdit.RoomAt(layout, new Vector2(middle.x, middle.z));
        }

        static bool Behind(LayoutSide side, AirConditioner unit, out float along)
        {
            Vector2 from = new Vector2(unit.position.x, unit.position.z) - side.Start;
            along = Vector2.Dot(from, side.Direction);
            return Vector2.Dot(side.Outward, new Vector2(unit.direction.x, unit.direction.z)) < -0.5f &&
                   Mathf.Abs(Vector2.Dot(from, side.Outward)) < 0.05f && along >= 0 && along <= side.Length;
        }

        static IEnumerable<LayoutPiece> Blocks(LayoutSide side, AirConditioner unit) => side.Pieces.Where(p => p.Opening != null &&
            p.Bottom < unit.position.y + unit.height / 2 && p.Bottom + p.Height > unit.position.y - unit.height / 2);
    }
}
