using System.Linq;
using NUnit.Framework;

namespace ThermalAirflow.Tests
{
    public class ApartmentLayoutTests
    {
        static Side WorkedExample(string wall) => new(
            Piece.Wall(wall, 0.9f), Piece.Opening("Window_Euro_PVC_Two_Sash"), Piece.Wall(wall, 0.9f),
            Piece.Opening("Door_Balcony_PVC"), Piece.Wall(wall, 0.8f));

        static Room Rectangle(float ns, float ew) => new()
        {
            sides =
            {
                new Side(Piece.Wall("E2", ns)), new Side(Piece.Wall("E2", ew)),
                new Side(Piece.Wall("E2", ns)), new Side(Piece.Wall("E2", ew))
            }
        };

        [TestCase("E1", 285, 1.78f)]
        [TestCase("E2", 375, 0.29f)]
        [TestCase("E3", 235, 3.16f)]
        [TestCase("E4", 325, 0.32f)]
        [TestCase("E5", 335, 0.53f)]
        [TestCase("I1", 150, 2.13f)]
        [TestCase("I2", 100, 0.39f)]
        public void WallTypesMatchThePlan(string id, float millimetres, float u)
        {
            WallType wall = Library.Wall(id);
            Assert.AreEqual(millimetres, wall.Thickness * 1000, 0.01f);
            Assert.AreEqual(u, wall.UValue, 0.0051f);
        }

        [Test]
        public void WorkedExampleMatchesThePlan()
        {
            LayoutSide side = ApartmentLayout.BuildSide(WorkedExample("E2"), 2.7f);
            Assert.AreEqual(5f, side.Length, 1e-4f, "The overview shows one 5 m side");
            Assert.AreEqual(5, side.Source.pieces.Count, "Setup shows the pieces");
            Assert.AreEqual(8, side.Pieces.Count, "The balcony door has no bottom piece");
            float Loss(PieceRole role, bool door) => side.Pieces
                .Where(p => p.Role == role && p.Source.opening.StartsWith("Door") == door).Sum(p => p.HeatLoss(20, -5));
            Assert.AreEqual(51, Loss(PieceRole.Wall, false), 1f, "The plan rounds U to 0.29 first");
            Assert.AreEqual(4, Loss(PieceRole.Top, false), 0.6f);
            Assert.AreEqual(10, Loss(PieceRole.Bottom, false), 0.6f);
            Assert.AreEqual(89, Loss(PieceRole.Opening, false), 0.6f);
            Assert.AreEqual(3, Loss(PieceRole.Top, true), 0.6f);
            Assert.AreEqual(88, Loss(PieceRole.Opening, true), 0.6f);
            Assert.AreEqual(13.5f, side.Pieces.Sum(p => p.Area), 1e-3f);
            Assert.AreEqual(245, side.Pieces.Sum(p => p.HeatLoss(20, -5)), 1f);
            Assert.AreEqual(592, ApartmentLayout.BuildSide(WorkedExample("E1"), 2.7f).Pieces.Sum(p => p.HeatLoss(20, -5)), 1.5f);
        }

        [Test]
        public void RaisingTheCeilingOnlyChangesWallsAndTopPieces()
        {
            LayoutSide low = ApartmentLayout.BuildSide(WorkedExample("E2"), 2.7f);
            LayoutSide high = ApartmentLayout.BuildSide(WorkedExample("E2"), 3f);
            for (int i = 0; i < low.Pieces.Count; i++)
            {
                bool absorbs = low.Pieces[i].Role is PieceRole.Wall or PieceRole.Top;
                Assert.AreEqual(low.Pieces[i].Height + (absorbs ? 0.3f : 0f), high.Pieces[i].Height, 1e-4f);
                Assert.AreEqual(low.Pieces[i].Bottom, high.Pieces[i].Bottom, 1e-4f);
            }
        }

        [Test]
        public void FloorToCeilingWindowHasNoExtraPieces()
        {
            Piece window = Piece.Opening("Window_Euro_PVC_One_Sash");
            window.sill = 0;
            window.height = 2.7f;
            LayoutSide side = ApartmentLayout.BuildSide(new Side(Piece.Wall("E2", 1), window), 2.7f);
            Assert.AreEqual(2, side.Pieces.Count);
        }

        [Test]
        public void TooTallOpeningReportsTheLargestHeight()
        {
            Piece window = Piece.Opening("Window_Euro_PVC_One_Sash");
            window.height = 2f;
            var error = Assert.Throws<LayoutException>(
                () => ApartmentLayout.BuildSide(new Side(Piece.Wall("E2", 1), window), 2.7f));
            StringAssert.Contains(1.8f.ToString("F2"), error.Message);
        }

        [Test]
        public void OpeningCanOverrideItsWallType()
        {
            Piece window = Piece.Opening("Window_Euro_PVC_One_Sash");
            var side = new Side(Piece.Wall("E1", 1), window, Piece.Wall("E2", 1));
            Assert.AreEqual("E1", ApartmentLayout.BuildSide(side, 2.7f).Pieces[1].Wall.Id);
            window.wall = "E5";
            Assert.AreEqual("E5", ApartmentLayout.BuildSide(side, 2.7f).Pieces[1].Wall.Id);
        }

        [Test]
        public void TiltedAndOpenAreasMatchThePlan()
        {
            Piece window = Piece.Opening("Window_Euro_PVC_Two_Sash");
            Assert.AreEqual(0, window.FreeArea());
            window.state = OpeningState.Tilted;
            Assert.AreEqual(0.215f, window.FreeArea(), 1e-4f);
        }

        [Test]
        public void OldWoodenWindowRefusesToTilt()
        {
            Piece window = Piece.Opening("Window_Wood_Old");
            window.state = OpeningState.Tilted;
            Assert.Throws<LayoutException>(() => ApartmentLayout.BuildSide(new Side(Piece.Wall("E2", 1), window), 2.7f));
        }

        [Test]
        public void SidesPointOutOfTheRoom()
        {
            LayoutRoom room = ApartmentLayout.Build(Rectangle(4, 5));
            Assert.AreEqual(20, room.FloorArea, 1e-3f);
            Assert.AreEqual(54, room.Volume, 1e-2f);
            Assert.AreEqual(-1, room.Sides[0].Outward.x, 1e-5f, "The first side is the west wall");
            Assert.AreEqual(1, room.Sides[1].Outward.y, 1e-5f, "The second side is the north wall");
        }

        [Test]
        public void OpenOutlineIsRejected()
        {
            Room room = Rectangle(4, 5);
            room.sides[2].pieces[0].width = 3;
            Assert.Throws<LayoutException>(() => ApartmentLayout.Build(room));
        }

        [Test]
        public void LShapedRoomWorks()
        {
            // 4 × 4 m with a 2 × 1 m notch in the north-east corner.
            var room = new Room();
            foreach (float length in new[] { 4f, 2f, 1f, 2f, 3f, 4f }) room.sides.Add(new Side(Piece.Wall("E2", length)));
            room.sides[2].endsAtInnerCorner = true;
            Assert.AreEqual(14, ApartmentLayout.Build(room).FloorArea, 1e-3f);
        }

        [Test]
        public void WallBoxTexturesRunOnAtRealSize()
        {
            // The top piece above a window that starts 0.9 m along the side and ends 2.3 m above the floor.
            var mesh = ApartmentMeshes.WallBox(0.9f, 2.3f, 1.5f, 0.4f, 0.375f);
            for (int i = 0; i < 4; i++)
            {
                Assert.AreEqual(mesh.vertices[i].x / 2, mesh.uv[i].x, 1e-5f);
                Assert.AreEqual(mesh.vertices[i].y / 2, mesh.uv[i].y, 1e-5f);
                Assert.Less(mesh.normals[i].z, -0.99f, "The first face looks into the room");
            }
            for (int i = 0; i < mesh.vertexCount; i++)
                Assert.Greater(UnityEngine.Vector3.Dot(mesh.normals[i], mesh.vertices[i] - mesh.bounds.center), 0, "Faces point outward");
        }

        [Test]
        public void SampleApartmentHasTheRoadmapRooms()
        {
            float[] areas = ApartmentLayout.Build(SampleApartment.Create()).Select(r => r.FloorArea).ToArray();
            Assert.AreEqual(34, areas[0], 0.05f);
            Assert.AreEqual(13, areas[1], 0.05f);
            Assert.AreEqual(10, areas[2], 0.05f);
        }
    }
}
