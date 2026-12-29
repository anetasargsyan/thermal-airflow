using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>What is on the far side of a piece.</summary>
    public enum OtherSide { Outdoors, Room, Neighbour, Unheated }

    /// <summary>
    /// One entry in a side: a length of wall, or a window or door that brings its own wall pieces.
    /// All measurements are in metres.
    /// </summary>
    [Serializable]
    public sealed class Piece
    {
        /// <summary>Empty for a plain wall, otherwise a window or door type id.</summary>
        public string opening = "";
        /// <summary>Wall type id. For an opening it may be empty, which means the same as the wall next to it.</summary>
        public string wall = "";
        /// <summary>Length along the side.</summary>
        public float width;
        /// <summary>Openings only: height of the opening itself, and its height above the floor.</summary>
        public float height, sill;
        public OpeningState state;
        public OtherSide otherSide;

        public bool IsOpening => !string.IsNullOrEmpty(opening);
        public bool IsGap => opening == Library.Gap;

        public static Piece Wall(string wall, float length, OtherSide otherSide = OtherSide.Outdoors) =>
            new() { wall = wall, width = length, otherSide = otherSide };

        /// <summary>An opening at its library default size.</summary>
        public static Piece Opening(string type, OtherSide otherSide = OtherSide.Outdoors)
        {
            OpeningType t = Library.Opening(type);
            return new Piece { opening = type, width = t.Width, height = t.Height, sill = t.Sill, otherSide = otherSide,
                state = t.Kind == OpeningKind.Gap ? OpeningState.Open : OpeningState.Closed };
        }

        /// <summary>Free area for air in m²: gap × (width + height) when tilted, the full opening when open.</summary>
        public float FreeArea(float tiltGap = 0.1f) => state switch
        {
            OpeningState.Open => width * height,
            OpeningState.Tilted => Mathf.Min(tiltGap * (width / Library.Opening(opening).Sashes + height), width * height),
            _ => 0f
        };
    }

    /// <summary>A straight run of pieces, listed left to right as seen from inside the room.</summary>
    [Serializable]
    public sealed class Side
    {
        public List<Piece> pieces = new();
        /// <summary>Set when the neighbouring room already owns this wall. Only its length counts here.</summary>
        public bool ownedByOtherRoom;
        /// <summary>Corner at the end of this side: false for a normal corner, true for the inner corner of an L shape.</summary>
        public bool endsAtInnerCorner;

        public float Length => pieces.Sum(p => p.width);

        public Side() { }
        public Side(params Piece[] pieces) => this.pieces.AddRange(pieces);

        public static Side Shared(float length) =>
            new(new Piece { width = length, otherSide = OtherSide.Room }) { ownedByOtherRoom = true };
    }

    /// <summary>
    /// Sides run clockwise seen from above. The first starts at the origin and heads north (+z).
    /// Lengths are inside measurements and walls grow outward.
    /// </summary>
    [Serializable]
    public sealed class Room
    {
        public string name = "Room";
        public float ceilingHeight = 2.7f;
        /// <summary>Inside corner where the first side starts, in metres.</summary>
        public Vector2 origin;
        public List<Side> sides = new();
        public string floor = "F1", ceiling = "C1";
        public OtherSide below = OtherSide.Unheated, above = OtherSide.Neighbour;
    }

    /// <summary>A plain solid box, such as a wardrobe. Position is its lowest corner.</summary>
    [Serializable]
    public sealed class Furniture
    {
        public string name = "Furniture";
        public Vector3 position, size;
    }

    [Serializable]
    public sealed class Apartment
    {
        public string name = "Apartment";
        public List<Room> rooms = new();
        public List<Furniture> furniture = new();
        public List<Fan> fans = new();
        public List<AirConditioner> airConditioners = new();
        public List<HeatSource> heatSources = new();
        public List<Sensor> sensors = new();
        public List<HeatedFloor> heatedFloors = new();
        /// <summary>°C.</summary>
        public float startTemperature = 20, outdoorTemperature = 0, neighbourTemperature = 20, unheatedTemperature = 8;
        /// <summary>Air that leaks in through gaps, as room volumes per hour. Only its heat is simulated.</summary>
        public float airChangesPerHour = 0.3f;

        public float TemperatureOf(OtherSide side) => side switch
        {
            OtherSide.Neighbour => neighbourTemperature,
            OtherSide.Unheated => unheatedTemperature,
            _ => outdoorTemperature
        };
    }
}
