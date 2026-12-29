using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// An apartment with its devices and starting conditions as JSON. Files come from outside, so everything is checked
    /// before use. Enums are stored as numbers: only ever add new values at the end.
    /// </summary>
    [Serializable]
    public sealed class ScenarioFile
    {
        public const string Format = "thermal-airflow-scenario";
        public const int Version = 1;
        const int MostCharacters = 2_000_000, MostItems = 60;
        const float MostMetres = 100;

        public string format = Format;
        public int version = Version;
        /// <summary>Voxel size in metres that the scenario was made with.</summary>
        public float cellSize = 0.1f;
        public Apartment apartment = new();
        public ViewSettings view = new();

        public static string Write(Apartment apartment, float cellSize, bool readable = true, ViewSettings view = null) =>
            JsonUtility.ToJson(new ScenarioFile { apartment = apartment, cellSize = cellSize, view = view ?? new ViewSettings() }, readable);

        public static Apartment Copy(Apartment apartment) => JsonUtility.FromJson<Apartment>(JsonUtility.ToJson(apartment));

        /// <summary>Throws a <see cref="LayoutException"/> with a reason the user can act on.</summary>
        public static ScenarioFile Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new LayoutException("The file is empty.");
            if (json.Length > MostCharacters) throw new LayoutException("The file is too large to be a scenario.");
            // Without this, a file that has no format of its own would look valid through the default value.
            var header = new Header();
            ScenarioFile file;
            try
            {
                JsonUtility.FromJsonOverwrite(json, header);
                if (header.format != Format) throw new LayoutException("This file is not a scenario from this app.");
                if (header.version > Version) throw new LayoutException("This scenario was made by a newer version of the app.");
                if (header.version < 1) throw new LayoutException("The scenario has no valid version number.");
                file = JsonUtility.FromJson<ScenarioFile>(json);
            }
            catch (ArgumentException)
            {
                throw new LayoutException("The file is damaged or is not JSON.");
            }
            if (!SimulatorApp.CellSizes.Any(s => Mathf.Approximately(s, file.cellSize))) file.cellSize = 0.1f;
            file.view ??= new ViewSettings();
            if (file.view.known) file.view.Correct();
            Validate(file.apartment);
            ApartmentEdit.Check(file.apartment);
            return file;
        }

        [Serializable]
        sealed class Header
        {
            public string format = "";
            public int version;
        }

        static void Validate(Apartment a)
        {
            void Number(float value, float low, float high, string what)
            {
                if (!(value >= low && value <= high)) throw new LayoutException($"{what} must be between {low} and {high}, not {value}.");
            }
            void Place(Vector3 p, string what)
            {
                for (int i = 0; i < 3; i++) Number(p[i], -MostMetres, MostMetres, $"The position of {what}");
            }
            void Size(Vector3 s, string what)
            {
                for (int i = 0; i < 3; i++) Number(s[i], 0.01f, 20, $"The size of {what}");
            }
            void Choice<T>(T value, string what) where T : Enum
            {
                if (!Enum.IsDefined(typeof(T), value)) throw new LayoutException($"{what} has an unknown setting.");
            }
            void Many<T>(List<T> list, string what)
            {
                if (list.Count > MostItems) throw new LayoutException($"The scenario has too many {what}.");
            }

            if (a.rooms.Count == 0) throw new LayoutException("The scenario has no rooms.");
            Many(a.rooms, "rooms");
            Many(a.furniture, "pieces of furniture");
            Many(a.fans, "fans");
            Many(a.airConditioners, "air conditioners");
            Many(a.heatSources, "heaters");
            Many(a.sensors, "sensors");
            Many(a.heatedFloors, "heated floors");
            Number(a.startTemperature, -50, 60, "The starting temperature");
            Number(a.outdoorTemperature, -50, 60, "The outdoor temperature");
            Number(a.neighbourTemperature, -50, 60, "The neighbours' temperature");
            Number(a.unheatedTemperature, -50, 60, "The temperature of unheated spaces");
            Number(a.airChangesPerHour, 0, 20, "Air leakage");
            foreach (Room room in a.rooms)
            {
                Many(room.sides, "sides in one room");
                Number(room.ceilingHeight, 1, 10, $"The ceiling height of {room.name}");
                Number(room.origin.x, -MostMetres, MostMetres, $"The position of {room.name}");
                Number(room.origin.y, -MostMetres, MostMetres, $"The position of {room.name}");
                Choice(room.above, room.name);
                Choice(room.below, room.name);
                Known(() => Library.Slab(room.floor));
                Known(() => Library.Slab(room.ceiling));
                foreach (Side side in room.sides)
                {
                    Many(side.pieces, "pieces in one wall");
                    if (side.pieces.Count == 0) throw new LayoutException($"{room.name} has a wall without pieces.");
                    foreach (Piece piece in side.pieces)
                    {
                        Number(piece.width, 0.001f, MostMetres, $"A length in {room.name}");
                        Choice(piece.state, room.name);
                        Choice(piece.otherSide, room.name);
                        if (!string.IsNullOrEmpty(piece.wall)) Known(() => Library.Wall(piece.wall));
                        if (!piece.IsOpening) continue;
                        Known(() => Library.Opening(piece.opening));
                        Number(piece.height, 0.05f, 10, $"A window or door height in {room.name}");
                        Number(piece.sill, 0, 10, $"A height above the floor in {room.name}");
                    }
                }
            }
            foreach (Furniture item in a.furniture)
            {
                Place(item.position, item.name);
                Size(item.size, item.name);
            }
            foreach (Fan fan in a.fans)
            {
                Place(fan.position, fan.name);
                Place(fan.direction, fan.name);
                Number(fan.radius, 0.01f, 2, $"The radius of {fan.name}");
                Number(fan.flow, 0, 20000, $"The airflow of {fan.name}");
            }
            foreach (AirConditioner unit in a.airConditioners)
            {
                Place(unit.position, unit.name);
                Place(unit.direction, unit.name);
                Size(new Vector3(unit.width, unit.height, unit.depth), unit.name);
                Choice(unit.mode, unit.name);
                Number(unit.target, -50, 60, $"The target of {unit.name}");
                Number(unit.coolingCapacity, 0, 100000, $"The cooling capacity of {unit.name}");
                Number(unit.heatingCapacity, 0, 100000, $"The heating capacity of {unit.name}");
                Number(unit.coolingPerDegree, -1, 1, $"The capacity change of {unit.name}");
                Number(unit.heatingPerDegree, -1, 1, $"The capacity change of {unit.name}");
                Number(unit.flow, 1, 20000, $"The airflow of {unit.name}");
                Number(unit.louver, 0, 90, $"The louver angle of {unit.name}");
                Number(unit.response, 0, 3600, $"The response time of {unit.name}");
            }
            foreach (HeatSource source in a.heatSources)
            {
                Place(source.position, source.name);
                Place(source.sensor, source.name);
                Size(source.size, source.name);
                Number(source.watts, -100000, 100000, $"The power of {source.name}");
                Number(source.target, -50, 60, $"The target of {source.name}");
                Number(source.water, 0, 100, $"The water temperature of {source.name}");
                Number(source.response, 0, 7200, $"The response time of {source.name}");
            }
            foreach (Sensor sensor in a.sensors) Place(sensor.position, sensor.name);
            foreach (HeatedFloor floor in a.heatedFloors)
            {
                Place(new Vector3(floor.position.x, 0, floor.position.y), floor.name);
                Number(floor.size.x, 0.1f, MostMetres, $"The size of {floor.name}");
                Number(floor.size.y, 0.1f, MostMetres, $"The size of {floor.name}");
                Number(floor.wattsPerSquareMetre, 0, 1000, $"The power of {floor.name}");
                Number(floor.target, -50, 60, $"The target of {floor.name}");
                Number(floor.hottest, 0, 100, $"The highest temperature of {floor.name}");
            }
        }

        static void Known(Func<object> find)
        {
            try { find(); }
            catch (ArgumentException e) { throw new LayoutException(e.Message + "."); }
        }
    }
}
