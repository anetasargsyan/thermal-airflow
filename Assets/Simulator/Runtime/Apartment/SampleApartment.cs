using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>
    /// The roadmap's 34, 13 and 10 m² rooms. The shape and wall types are placeholders until the
    /// real apartment is measured.
    /// </summary>
    public static class SampleApartment
    {
        const string Outer = "E2", Inner = "I2";
        const string Window = "Window_Euro_PVC_Two_Sash", Door = "Door_Interior_White";

        /// <summary>One room to start building from.</summary>
        public static Apartment Empty() => new()
        {
            name = "New apartment", rooms = { ApartmentEdit.Rectangle("Room 1", 4, 4, 2.7f, Outer) },
            sensors = { new Sensor { name = "Room 1", position = new Vector3(2, 1.2f, 2) } }
        };

        public static Apartment Create()
        {
            var main = new Room
            {
                name = "Main room",
                sides =
                {
                    new Side(Piece.Wall(Outer, 2.2f), Piece.Opening(Window), Piece.Wall(Outer, 2.15f)),
                    new Side(Piece.Wall(Outer, 0.9f), Piece.Opening(Window), Piece.Wall(Outer, 0.9f),
                        Piece.Opening("Door_Balcony_PVC"), Piece.Wall(Outer, 1.61f)),
                    new Side(Piece.Wall(Inner, 1.2f, OtherSide.Room), Piece.Opening(Door, OtherSide.Room),
                        Piece.Wall(Inner, 2.2f, OtherSide.Room), Piece.Opening(Door, OtherSide.Room),
                        Piece.Wall(Inner, 0.85f, OtherSide.Room)),
                    new Side(Piece.Wall(Inner, 2.4f, OtherSide.Neighbour), Piece.Opening("Door_Entrance_Solid", OtherSide.Neighbour),
                        Piece.Wall(Inner, 2.51f, OtherSide.Neighbour))
                }
            };
            main.sides[2].pieces[1].state = OpeningState.Open;
            var large = new Room
            {
                name = "Bedroom",
                origin = new Vector2(5.91f, 2.6f),
                sides =
                {
                    Side.Shared(3.25f),
                    new Side(Piece.Wall(Outer, 1.25f), Piece.Opening(Window), Piece.Wall(Outer, 1.25f)),
                    new Side(Piece.Wall(Outer, 3.25f)),
                    new Side(Piece.Wall(Inner, 4f, OtherSide.Room))
                }
            };
            var small = new Room
            {
                name = "Small room",
                origin = new Vector2(5.91f, 0f),
                sides =
                {
                    Side.Shared(2.5f),
                    Side.Shared(4f),
                    new Side(Piece.Wall(Outer, 0.65f), Piece.Opening("Window_Wood_Newer"), Piece.Wall(Outer, 0.65f)),
                    new Side(Piece.Wall(Inner, 4f, OtherSide.Neighbour))
                }
            };
            return new Apartment
            {
                name = "Sample apartment",
                rooms = { main, large, small },
                furniture =
                {
                    new Furniture { name = "Sofa", position = new Vector3(0.6f, 0, 0.4f), size = new Vector3(0.9f, 0.8f, 2.2f) },
                    new Furniture { name = "Wardrobe", position = new Vector3(8.4f, 0, 2.6f), size = new Vector3(1.5f, 2f, 0.6f) }
                },
                fans = { new Fan { position = new Vector3(3.2f, 0.975f, 4.2f), direction = Vector3.right } },
                airConditioners =
                {
                    new AirConditioner { position = new Vector3(2.85f, 2.2f, 5.75f), direction = Vector3.back, mode = DeviceMode.Heat, target = 22 }
                },
                heatSources =
                {
                    new HeatSource
                    {
                        name = "Radiator", position = new Vector3(0, 0.1f, 2.4f), size = new Vector3(0.1f, 0.6f, 1.2f),
                        watts = 1500, water = 70, thermostat = true, target = 22, sensor = new Vector3(3, 1.25f, 1.5f), response = 120
                    }
                },
                sensors =
                {
                    new Sensor { name = "Main room", position = new Vector3(3, 1.25f, 1.5f) },
                    new Sensor { name = "Bedroom", position = new Vector3(7.9f, 1.25f, 4.6f) },
                    new Sensor { name = "Small room", position = new Vector3(7.9f, 1.25f, 1.2f) }
                }
            };
        }
    }
}
