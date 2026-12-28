using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class VoxelGridTests
    {
        static VoxelGrid Build(Apartment apartment, float cell) =>
            new(ApartmentLayout.Build(apartment), apartment.furniture, cell);

        /// <summary>Two 3 × 4 m rooms side by side, joined by a door in a 10 cm wall.</summary>
        static Apartment TwoRooms(OpeningState door)
        {
            Piece opening = Piece.Opening("Door_Interior_White", OtherSide.Room);
            opening.state = door;
            var left = new Room
            {
                name = "Left",
                sides =
                {
                    new Side(Piece.Wall("E2", 4)), new Side(Piece.Wall("E2", 3)),
                    new Side(Piece.Wall("I2", 1.6f, OtherSide.Room), opening, Piece.Wall("I2", 1.6f, OtherSide.Room)),
                    new Side(Piece.Wall("E2", 3))
                }
            };
            var right = new Room
            {
                name = "Right",
                origin = new Vector2(3.1f, 0),
                sides = { Side.Shared(4), new Side(Piece.Wall("E2", 3)), new Side(Piece.Wall("E2", 4)), new Side(Piece.Wall("E2", 3)) }
            };
            return new Apartment { rooms = { left, right } };
        }

        static HashSet<int> ReachedZones(VoxelGrid grid, Vector3 from)
        {
            bool[] reached = grid.Reachable(grid.WorldToCell(from));
            return Enumerable.Range(0, grid.Count).Where(i => reached[i]).Select(grid.Zone).ToHashSet();
        }

        [Test]
        public void DimensionsMatchTheRoomInMetres([Values(0.05f, 0.1f, 0.2f)] float cell)
        {
            var room = new Room
            {
                sides =
                {
                    new Side(Piece.Wall("E1", 4)), new Side(Piece.Wall("E1", 5)),
                    new Side(Piece.Wall("E1", 4)), new Side(Piece.Wall("E1", 5))
                }
            };
            VoxelGrid grid = Build(new Apartment { rooms = { room } }, cell);
            float volume = grid.AirCells * cell * cell * cell;
            int layers = Mathf.RoundToInt(grid.AirCells / (4 / cell * (5 / cell)));
            Assert.AreEqual(20 * layers * cell, volume, 0.01f, "Floor area is exact");
            Assert.AreEqual(2.7f, layers * cell, cell / 2 + 1e-4f, "Height is within half a cell");
            Assert.IsTrue(ReachedZones(grid, new Vector3(1, 1, 1)).SetEquals(new[] { 0 }), "A closed room doesn't leak");
        }

        [Test]
        public void RoomsConnectOnlyThroughAnOpenDoor([Values(0.05f, 0.1f, 0.2f)] float cell)
        {
            var inside = new Vector3(1, 1, 1);
            Assert.IsTrue(ReachedZones(Build(TwoRooms(OpeningState.Closed), cell), inside).SetEquals(new[] { 0 }));

            VoxelGrid open = Build(TwoRooms(OpeningState.Open), cell);
            Assert.IsTrue(ReachedZones(open, inside).SetEquals(new[] { 0, 1 }));

            // Every open face where one room's air meets the other's has to lie in the doorway.
            float area = 0;
            for (int z = 0; z < open.Size.z; z++)
            for (int y = 0; y < open.Size.y; y++)
            for (int x = 0; x < open.Size.x - 1; x++)
            {
                int here = open.Zone(open.Index(x, y, z)), next = open.Zone(open.Index(x + 1, y, z));
                if (here == next || !open.IsOpen(x, y, z, 1)) continue;
                Vector3 c = open.Centre(x, y, z);
                Assert.That(c.z, Is.InRange(1.6f, 2.4f));
                Assert.Less(c.y, 2.05f);
                area += cell * cell;
            }
            Assert.AreEqual(0.8f * 2.05f, area, 0.8f * cell / 2 + 1e-3f);
        }

        [Test]
        public void OpenWindowReachesOutsideButTiltedAndClosedDoNot([Values(0.1f, 0.2f)] float cell)
        {
            foreach (OpeningState state in new[] { OpeningState.Closed, OpeningState.Tilted, OpeningState.Open })
            {
                Apartment apartment = SampleApartment.Create();
                apartment.rooms[0].sides[1].pieces[1].state = state;
                bool outside = ReachedZones(Build(apartment, cell), new Vector3(3, 1.5f, 3)).Contains(VoxelGrid.OutsideZone);
                Assert.AreEqual(state == OpeningState.Open, outside, state.ToString());
            }
        }

        [Test]
        public void SurfaceAreasMatchTheDrawing()
        {
            Apartment apartment = SampleApartment.Create();
            apartment.furniture.Clear(); // Furniture hides the wall behind it, and an open door has no surface.
            apartment.rooms[0].sides[2].pieces[1].state = OpeningState.Closed;
            VoxelGrid grid = Build(apartment, 0.05f);
            foreach (Surface surface in grid.Surfaces)
                Assert.AreEqual(surface.Area, surface.GridArea, 0.05f * Mathf.Sqrt(surface.Area) * 2.5f + (surface.IsFloor ? 1.5f : 0.05f),
                    surface.Piece?.Role + " " + surface.Room.Source.name);
            float walls = grid.Surfaces.Where(s => s.Piece != null).Sum(s => s.Area);
            Assert.AreEqual(walls, grid.Surfaces.Where(s => s.Piece != null).Sum(s => s.GridArea), walls * 0.04f);
        }

        [Test]
        public void SharedWallIsSeenFromBothRooms()
        {
            VoxelGrid grid = Build(TwoRooms(OpeningState.Closed), 0.1f);
            int wall = grid.Surfaces.FindIndex(s => s.Piece != null && s.Piece.Wall.Id == "I2" && s.Piece.Role == PieceRole.Wall);
            int[] counts = { 0, 0 };
            foreach (SurfaceFace face in grid.Faces.Where(f => f.Surface == wall)) counts[face.Zone]++;
            Assert.Greater(counts[0], 0);
            Assert.AreEqual(counts[0], counts[1]);
        }

        [Test]
        public void FurnitureIsSolid()
        {
            VoxelGrid grid = Build(SampleApartment.Create(), 0.1f);
            Vector3Int sofa = grid.WorldToCell(new Vector3(1, 0.4f, 1.5f)), above = grid.WorldToCell(new Vector3(1, 1.2f, 1.5f));
            Assert.AreEqual(CellKind.Solid, grid.Kind(grid.Index(sofa.x, sofa.y, sofa.z)));
            Assert.AreEqual(CellKind.Air, grid.Kind(grid.Index(above.x, above.y, above.z)));
        }
    }
}
