using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class EditTests
    {
        const string Window = "Window_Euro_PVC_One_Sash";

        static Apartment Sample => SampleApartment.Create();
        static LayoutRoom Layout(Apartment a, int room) => ApartmentLayout.Build(a.rooms[room]);

        [Test]
        public void SavedScenarioGivesTheSameSimulation()
        {
            Apartment original = Sample;
            string json = ScenarioFile.Write(original, 0.1f);
            ScenarioFile read = ScenarioFile.Read(json);
            Assert.AreEqual(json, ScenarioFile.Write(read.apartment, read.cellSize), "Saving again changes nothing");
            VoxelGrid Grid(Apartment a) => new(ApartmentLayout.Build(a), a.furniture, 0.2f, a.airConditioners);
            CollectionAssert.AreEqual(Grid(original).Cells, Grid(read.apartment).Cells);
            using var first = new TestRun(original, 0.2f, original.fans.ToArray());
            using var second = new TestRun(read.apartment, 0.2f, read.apartment.fans.ToArray());
            first.Advance(5);
            second.Advance(5);
            CollectionAssert.AreEqual(first.State, second.State);
        }

        [TestCase("", "empty")]
        [TestCase("hello", "damaged")]
        [TestCase("{}", "not a scenario")]
        [TestCase("{\"format\":\"thermal-airflow-scenario\",\"version\":99}", "newer")]
        [TestCase("{\"format\":\"thermal-airflow-scenario\",\"version\":1}", "no rooms")]
        public void BadFilesAreExplained(string json, string expected) =>
            StringAssert.Contains(expected, Assert.Throws<LayoutException>(() => ScenarioFile.Read(json)).Message);

        [TestCase("\"wall\": \"E2\"", "\"wall\": \"X9\"", "Unknown wall")]
        [TestCase("\"ceilingHeight\": 2.7", "\"ceilingHeight\": -1", "ceiling height")]
        [TestCase("\"outdoorTemperature\": 0.0", "\"outdoorTemperature\": 1e30", "outdoor temperature")]
        [TestCase("\"mode\": 1", "\"mode\": 7", "unknown setting")]
        public void BadValuesAreExplained(string good, string bad, string expected)
        {
            string json = System.Text.RegularExpressions.Regex.Replace(ScenarioFile.Write(Sample, 0.1f),
                System.Text.RegularExpressions.Regex.Escape(good) + "\\d*", bad);
            StringAssert.Contains(bad, json);
            StringAssert.Contains(expected, Assert.Throws<LayoutException>(() => ScenarioFile.Read(json)).Message);
        }

        [Test]
        public void WiderWindowTakesItFromTheWall()
        {
            Apartment a = ApartmentEdit.Apply(Sample, x => ApartmentEdit.SetWidth(x, 0, 0, 1, 2));
            Assert.AreEqual(2, a.rooms[0].sides[0].pieces[1].width);
            Assert.AreEqual(5.85f, a.rooms[0].sides[0].Length, 1e-4f);
            var error = Assert.Throws<LayoutException>(() => ApartmentEdit.Apply(Sample, x => ApartmentEdit.SetWidth(x, 0, 0, 1, 7)));
            StringAssert.IsMatch("largest width is 5[.,]85", error.Message);
        }

        [Test]
        public void LongerWallMovesTheRoomsBehindIt()
        {
            Apartment before = Sample;
            Apartment a = ApartmentEdit.Apply(before, x => ApartmentEdit.SetLength(x, 0, 1, before.rooms[0].sides[1].Length + 0.5f));
            Assert.AreEqual(before.rooms[0].sides[3].Length + 0.5f, a.rooms[0].sides[3].Length, 1e-4f, "The wall across follows");
            for (int i = 1; i < 3; i++) Assert.AreEqual(before.rooms[i].origin.x + 0.5f, a.rooms[i].origin.x, 1e-4f);
            Assert.AreEqual(before.furniture[1].position.x + 0.5f, a.furniture[1].position.x, 1e-4f, "The bedroom's wardrobe");
            Assert.AreEqual(before.furniture[0].position.x, a.furniture[0].position.x, "The sofa");
            Assert.AreEqual(before.sensors[1].position.x + 0.5f, a.sensors[1].position.x, 1e-4f);
            Assert.IsTrue(a.rooms[1].sides[0].ownedByOtherRoom);

            a = ApartmentEdit.Apply(before, x => ApartmentEdit.SetLength(x, 0, 0, before.rooms[0].sides[0].Length + 0.5f));
            Assert.AreEqual(before.airConditioners[0].position.z + 0.5f, a.airConditioners[0].position.z, 1e-4f, "The unit stays on its wall");
        }

        [Test]
        public void OpeningsCanBeAddedMovedAndRemoved()
        {
            Apartment start = TestRun.Insulated(TestRun.Box("Room", 0, 3, 4));
            Apartment a = ApartmentEdit.Apply(start, x => ApartmentEdit.AddOpening(x, 0, 0, 0, Window));
            CollectionAssert.AreEqual(new[] { 1.55f, 0.9f, 1.55f }, a.rooms[0].sides[0].pieces.Select(p => p.width));
            a = ApartmentEdit.Apply(a, x => ApartmentEdit.MoveOpening(x, 0, 0, 1, 0));
            CollectionAssert.AreEqual(new[] { 0.9f, 3.1f }, a.rooms[0].sides[0].pieces.Select(p => p.width));
            a = ApartmentEdit.Apply(a, x => ApartmentEdit.MoveOpening(x, 0, 0, 0, 2));
            CollectionAssert.AreEqual(new[] { 2f, 0.9f, 1.1f }, a.rooms[0].sides[0].pieces.Select(p => p.width));
            Assert.Throws<LayoutException>(() => ApartmentEdit.Apply(a, x => ApartmentEdit.MoveOpening(x, 0, 0, 1, 3.5f)));
            a = ApartmentEdit.Apply(a, x => ApartmentEdit.RemovePiece(x, 0, 0, 1));
            Assert.AreEqual(4f, a.rooms[0].sides[0].pieces.Single().width);
            Assert.AreEqual("E2", a.rooms[0].sides[0].pieces[0].wall);
            Assert.AreEqual(1, start.rooms[0].sides[0].pieces.Count, "The original is never touched");
        }

        [Test]
        public void ThickerSharedWallPushesTheNeighbour()
        {
            Apartment a = ApartmentEdit.Apply(TestRun.TwoRooms(OpeningState.Closed), x => ApartmentEdit.SetWallType(x, 0, 2, -1, "I1"));
            Assert.AreEqual(3.15f, a.rooms[1].origin.x, 1e-4f);
            Assert.IsTrue(a.rooms[1].sides[0].ownedByOtherRoom);
        }

        [Test]
        public void RoomsCanBeAddedOnEverySideAndRemoved([Values(0, 1, 2, 3)] int side)
        {
            Apartment start = TestRun.Insulated(TestRun.Box("Room", 0, 3, 4));
            Apartment a = ApartmentEdit.Apply(start, x => ApartmentEdit.AddRoom(x, 0, side, 2, "E2"));
            Assert.AreEqual(1, a.rooms[1].sides.Count(s => s.ownedByOtherRoom));
            Assert.AreEqual(OtherSide.Room, a.rooms[0].sides[side].pieces[0].otherSide);
            Assert.AreEqual((side % 2 == 0 ? 4 : 3) * 2, Layout(a, 1).FloorArea, 1e-3f);
            var grid = new VoxelGrid(ApartmentLayout.Build(a), a.furniture, 0.1f);
            Assert.IsFalse(grid.OpenToOutside);

            Apartment without = ApartmentEdit.Apply(a, x => ApartmentEdit.RemoveRoom(x, 0));
            Assert.IsFalse(without.rooms[0].sides.Any(s => s.ownedByOtherRoom), "The room that stays gets its own wall");
            without = ApartmentEdit.Apply(a, x => ApartmentEdit.RemoveRoom(x, 1));
            Assert.AreEqual(OtherSide.Outdoors, without.rooms[0].sides[side].pieces[0].otherSide);
        }

        [Test]
        public void CuttingACornerMakesAnLShape()
        {
            Apartment start = TestRun.Insulated(TestRun.Box("Room", 0, 3, 4));
            for (int side = 0; side < 4; side++)
            {
                int corner = side;
                Apartment a = ApartmentEdit.Apply(start, x => ApartmentEdit.CutCorner(x, 0, corner, 1, 0.5f));
                Assert.AreEqual(6, a.rooms[0].sides.Count);
                Assert.AreEqual(11.5f, Layout(a, 0).FloorArea, 1e-3f);
                a = ApartmentEdit.Apply(a, x => ApartmentEdit.SetWidth(x, 0, 0, 0, a.rooms[0].sides[0].pieces[0].width + 0.5f));
                Assert.Greater(Layout(a, 0).FloorArea, 11.5f, "It can still be resized");
            }
        }

        [Test]
        public void RoomsMayNotOverlap()
        {
            var error = Assert.Throws<LayoutException>(() => ApartmentEdit.Apply(Sample, x => ApartmentEdit.MoveRoom(x, 1, new Vector2(4, 2.6f))));
            StringAssert.Contains("overlap", error.Message);
            error = Assert.Throws<LayoutException>(() => ApartmentEdit.Apply(Sample, x => ApartmentEdit.SetLength(x, 1, 0, 5)));
            StringAssert.Contains("longer than the wall it shares", error.Message);
        }

        [Test]
        public void DevicesHangOnTheNearestWall([Values(0.1f, 0.2f)] float cell)
        {
            foreach (Vector3 point in new Vector3[] { new(0.4f, 0, 2), new(1.5f, 0, 3.7f), new(2.8f, 0, 2), new(1.5f, 0, 0.2f) })
            {
                Apartment a = TestRun.Insulated(TestRun.Box("Room", 0, 3, 4));
                a.airConditioners.Add(new AirConditioner());
                a.heatSources.Add(new HeatSource { size = new Vector3(1, 0.6f, 0.1f), position = new Vector3(0, 0.1f, 0), sensor = new Vector3(1.5f, 1.2f, 2) });
                ApartmentEdit.PutOnWall(a, a.airConditioners[0], point);
                ApartmentEdit.PutOnWall(a, a.heatSources[0], point);
                Assert.AreEqual(0, ApartmentEdit.RoomAt(ApartmentLayout.Build(a), new Vector2(
                    ApartmentEdit.Middle(a.airConditioners[0]).x, ApartmentEdit.Middle(a.airConditioners[0]).z)));
                using var run = new TestRun(a, cell);
                Assert.IsNotEmpty(a.heatSources[0].FreeCells(run.Grid));
            }
        }

        [Test]
        public void AFullTurnChangesNothing()
        {
            Apartment a = Sample;
            string before = ScenarioFile.Write(a, 0.1f);
            foreach (object thing in ApartmentEdit.Things(a)) for (int i = 0; i < 4; i++) ApartmentEdit.Turn(thing);
            Apartment b = JsonUtility.FromJson<ScenarioFile>(before).apartment;
            foreach ((object x, object y) in ApartmentEdit.Things(a).Zip(ApartmentEdit.Things(b), (x, y) => (x, y)))
                Assert.AreEqual(0, (ApartmentEdit.Middle(x) - ApartmentEdit.Middle(y)).magnitude, 1e-5f);
        }

        /// <summary>Every library window and door at twice its width and 80% of its height.</summary>
        [Test]
        public void ResizedFramesKeepTheirThickness([ValueSource(typeof(Library), nameof(Library.Openings))] OpeningType type)
        {
            var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<PartsCatalog>("Assets/Simulator/Parts/PartsCatalog.asset");
            var frame = new GameObject("Frame").transform;
            var made = new System.Collections.Generic.List<Mesh>();
            try
            {
                Transform model = Object.Instantiate(catalog.Model(type.Id), frame, false).transform;
                Bounds Part(string name) => model.GetComponentsInChildren<Renderer>().First(r => r.name.EndsWith(name)).bounds;
                Bounds All() => model.GetComponentsInChildren<Renderer>().Where(r => r.name.Contains("_Frame_"))
                    .Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
                float jamb = Part("_Frame_Jamb_R").size.x, header = Part("_Frame_Header").size.y;
                Vector3 lever = Part("Handle_Lever").size;
                float width = type.Width * 2, height = type.Height * 0.8f;
                OpeningFit.Fit(model, frame, type, width, height, made);
                Assert.AreEqual(width, All().size.x, 1e-3f);
                Assert.AreEqual(height, All().size.y, 1e-3f);
                Assert.AreEqual(jamb, Part("_Frame_Jamb_R").size.x, 1e-3f);
                Assert.AreEqual(header, Part("_Frame_Header").size.y, 1e-3f);
                Assert.AreEqual(width, Part("_Frame_Jamb_R").max.x, 1e-3f);
                Assert.AreEqual(0, (lever - Part("Handle_Lever").size).magnitude, 1e-3f);
            }
            finally
            {
                Object.DestroyImmediate(frame.gameObject);
                foreach (Mesh mesh in made) Object.DestroyImmediate(mesh);
            }
        }
    }
}
