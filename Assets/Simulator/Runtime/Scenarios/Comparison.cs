using System;
using System.Collections.Generic;
using System.Linq;

namespace ThermalAirflow
{
    public sealed class ComparisonCase
    {
        public string Name;
        public Apartment Apartment;
        /// <summary>Why it couldn't run, or null.</summary>
        public string Problem;
        public ComparisonResult Result;
        /// <summary>The unit at the place this case tries, when places are compared, and its position in the list.</summary>
        public AirConditioner Unit;
        public int UnitIndex;
    }

    public sealed class ComparisonResult
    {
        public double Time;
        public string[] RoomNames;
        public RoomReading[] Rooms;
        /// <summary>J that all devices put into the air, with cooling counted as negative.</summary>
        public double Delivered;
        /// <summary>W leaving the air through surfaces at the end.</summary>
        public float HeatLoss;
    }

    public enum ComparisonKind { Outdoors, AcSize, Doors, BedroomUnit }

    /// <summary>Several cases to run for the same simulated time with the same voxels.</summary>
    public sealed class Comparison
    {
        public readonly List<ComparisonCase> Cases;
        public readonly float Seconds;
        public int Current { get; private set; }
        public bool Finished => Current >= Cases.Count;

        public Comparison(IEnumerable<ComparisonCase> cases, float seconds)
        {
            Cases = cases.ToList();
            Seconds = seconds;
        }

        public void Next() => Current++;
        public void Stop() => Current = Cases.Count;

        /// <summary>The roadmap's first comparisons, made from the apartment that is open now.</summary>
        public static List<ComparisonCase> Variants(Apartment source, ComparisonKind kind)
        {
            var cases = new List<ComparisonCase>();
            void Add(string name, Action<Apartment> change)
            {
                Apartment copy = ScenarioFile.Copy(source);
                change(copy);
                cases.Add(new ComparisonCase { Name = name, Apartment = copy });
            }

            switch (kind)
            {
                case ComparisonKind.Outdoors:
                    foreach (int t in new[] { 0, -5, -10, -15 }) Add($"{t} °C outdoors", a => a.outdoorTemperature = t);
                    break;
                case ComparisonKind.AcSize:
                    if (source.airConditioners.Count == 0) throw new LayoutException("This apartment has no air conditioner to compare.");
                    foreach (int btu in new[] { 18000, 24000 })
                        Add($"{btu:N0} BTU/h", a =>
                        {
                            // One rating for both, until the makers' heating figures are known.
                            a.airConditioners[0].heatingCapacity = a.airConditioners[0].coolingCapacity = btu * AirConditioner.WattsPerBtuPerHour;
                        });
                    break;
                case ComparisonKind.Doors:
                    if (!Doors(source).Any()) throw new LayoutException("This apartment has no door between two rooms.");
                    Add("Doors open", a => { foreach (Piece door in Doors(a)) door.state = OpeningState.Open; });
                    Add("Doors closed", a => { foreach (Piece door in Doors(a)) door.state = OpeningState.Closed; });
                    break;
                case ComparisonKind.BedroomUnit:
                    if (source.airConditioners.Count == 0 || source.rooms.Count < 2)
                        throw new LayoutException("This needs an air conditioner and a second room.");
                    Add("Main unit only", _ => { });
                    Add($"Second unit in {source.rooms[1].name}", a =>
                    {
                        AirConditioner first = a.airConditioners[0];
                        var second = new AirConditioner
                        {
                            name = "Second unit", mode = first.mode, target = first.target, position = first.position,
                            coolingCapacity = first.coolingCapacity, heatingCapacity = first.heatingCapacity, flow = first.flow
                        };
                        LayoutSide wall = ApartmentLayout.Build(a.rooms[1]).Sides[1];
                        UnityEngine.Vector2 near = (wall.Start + wall.End) / 2 - wall.Outward * 0.2f;
                        ApartmentEdit.PutOnWall(a, second, new UnityEngine.Vector3(near.x, 0, near.y));
                        a.airConditioners.Add(second);
                    });
                    break;
            }
            return cases;
        }

        static IEnumerable<Piece> Doors(Apartment a) => a.rooms.SelectMany(r => r.sides).SelectMany(s => s.pieces)
            .Where(p => p.IsOpening && !p.IsGap && p.otherSide == OtherSide.Room);
    }
}
