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
            if (type.Kind == OpeningKind.Gap) Assert.Pass("Nothing to draw");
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

        // ---- The plan ----

        static float Wall(string id) => Library.Wall(id).Thickness;
        static float East(Apartment a, int room) => Layout(a, room).Sides.Max(s => s.Start.x);
        static float West(Apartment a, int room) => Layout(a, room).Sides.Min(s => s.Start.x);

        [Test]
        public void ADrawnRoomSharesTheWallItTouches()
        {
            float x = 4 + Wall("E2");
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.DrawRoom(e, new Vector2(x + 3, 0.5f), new Vector2(x, 3), "E2"));
            Assert.AreEqual(2, a.rooms.Count);
            Assert.AreEqual(7.5f, Layout(a, 1).FloorArea, 1e-3f);
            Assert.IsTrue(a.rooms[1].sides[0].ownedByOtherRoom, "The shorter side uses the wall that is there");
            Assert.IsFalse(a.rooms[0].sides[2].ownedByOtherRoom);

            Apartment longer = ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.DrawRoom(e, new Vector2(x, -1), new Vector2(x + 3, 6), "E1"));
            Assert.IsTrue(longer.rooms[0].sides[2].ownedByOtherRoom, "The longer new wall replaces the old one");
            Assert.AreEqual("E2", longer.rooms[1].sides[0].pieces[0].wall, "It keeps the thickness of the gap");
            using var run = new TestRun(longer, 0.2f);
            Assert.AreEqual(0, run.Advance(1).Invalid);
        }

        [Test]
        public void RoomsThatDontFitAreRefused()
        {
            float x = 4 + Wall("E2");
            void Refused(string why, Vector2 from, Vector2 to) => StringAssert.Contains(why, Assert.Throws<LayoutException>(() =>
                ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.DrawRoom(e, from, to, "E2"))).Message);
            Refused("only part", new Vector2(x, 2), new Vector2(x + 3, 6));
            Refused("overlap", new Vector2(2, 2), new Vector2(6, 6));
            Refused("through each other", new Vector2(x + 0.2f, 0), new Vector2(x + 3, 4));
            Refused("at least 1", new Vector2(10, 10), new Vector2(10.5f, 14));
        }

        [TestCase(0.5f)]
        [TestCase(-0.5f)]
        public void SlidingAWallMovesOnlyThatWall(float by)
        {
            Apartment before = Sample, a = ApartmentEdit.Apply(before, e => ApartmentEdit.SlideWall(e, 0, 2, by));
            Assert.AreEqual(West(before, 0), West(a, 0), 1e-3f);
            Assert.AreEqual(East(before, 0) + by, East(a, 0), 1e-3f);
            for (int room = 1; room < 3; room++)
            {
                Assert.AreEqual(West(before, room) + by, West(a, room), 1e-3f, "The rooms behind get smaller");
                Assert.AreEqual(East(before, room), East(a, room), 1e-3f);
            }
            Apartment back = ApartmentEdit.Apply(a, e => ApartmentEdit.SlideWall(e, 0, 2, -by));
            for (int room = 0; room < 3; room++) Assert.AreEqual(Layout(before, room).FloorArea, Layout(back, room).FloorArea, 1e-2f);
        }

        [Test]
        public void AWallThatSlidesAgainstAnotherRoomIsShared()
        {
            float x = 4 + Wall("E2");
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.DrawRoom(e, new Vector2(x + 2, 0), new Vector2(x + 5, 4), "E2"));
            Assert.IsFalse(a.rooms[1].sides[0].ownedByOtherRoom);
            a = ApartmentEdit.Apply(a, e => ApartmentEdit.SlideWall(e, 1, 0, 2));
            Assert.AreEqual(1, a.rooms.SelectMany(r => r.sides).Count(s => s.ownedByOtherRoom));
            Assert.AreEqual(20, Layout(a, 1).FloorArea, 1e-2f);
        }

        [Test]
        public void EveryOwnWallCanSlideOutward()
        {
            Apartment sample = Sample;
            for (int room = 0; room < sample.rooms.Count; room++)
                for (int side = 0; side < sample.rooms[room].sides.Count; side++)
                {
                    if (sample.rooms[room].sides[side].ownedByOtherRoom) continue;
                    LayoutSide old = Layout(sample, room).Sides[side];
                    try
                    {
                        Apartment a = ApartmentEdit.Apply(sample, e => ApartmentEdit.SlideWall(e, room, side, 0.2f));
                        LayoutSide now = Layout(a, room).Sides[side];
                        Assert.AreEqual(0.2f, Vector2.Dot(now.Start - old.Start, old.Outward), 1e-3f, $"Room {room}, side {side}");
                    }
                    catch (LayoutException e)
                    {
                        // Walls of the small rooms end at the main room's wall, which may be too short for them.
                        StringAssert.IsMatch("longer than the wall|reach into|only part", e.Message);
                    }
                }
        }

        [Test]
        public void AnInnerCornerSlidesTheRightWay()
        {
            Apartment l = ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.CutCorner(e, 0, 1, 1, 1));
            float area = Layout(l, 0).FloorArea;
            for (int side = 0; side < 6; side++)
            {
                float length = Layout(l, 0).Sides[side].Length;
                Apartment a = ApartmentEdit.Apply(l, e => ApartmentEdit.SlideWall(e, 0, side, 0.25f));
                Assert.AreEqual(area + 0.25f * length, Layout(a, 0).FloorArea, 1e-2f, $"Side {side}");
            }
        }

        [Test]
        public void ARoomCanBeDraggedAwayAndBack()
        {
            float x = 4 + Wall("E2");
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.DrawRoom(e, new Vector2(x, 0), new Vector2(x + 3, 4), "E2"));
            Apartment apart = ApartmentEdit.Apply(a, e => ApartmentEdit.DragRoom(e, 1, new Vector2(2, 0)));
            Assert.IsFalse(apart.rooms.SelectMany(r => r.sides).Any(s => s.ownedByOtherRoom), "Both have their own walls again");
            Assert.IsTrue(apart.rooms.SelectMany(r => r.sides).SelectMany(s => s.pieces).All(p => p.otherSide == OtherSide.Outdoors));
            Apartment back = ApartmentEdit.Apply(apart, e => ApartmentEdit.DragRoom(e, 1, new Vector2(-2, 0)));
            Assert.AreEqual(1, back.rooms.SelectMany(r => r.sides).Count(s => s.ownedByOtherRoom));
            Assert.AreEqual(a.rooms[1].origin, back.rooms[1].origin);
        }

        [Test]
        public void EdgesSnapToWallsBeforeTheGrid()
        {
            var layout = ApartmentLayout.Build(SampleApartment.Empty());
            float outside = 4 + Wall("E2");
            var beside = ApartmentEdit.PlanLines(layout, 0, 1, 3);
            Assert.AreEqual(outside, ApartmentEdit.Snap(outside + 0.3f, beside, out bool onLine), 1e-3f, "Closer than a wall's thickness");
            Assert.IsTrue(onLine);
            Assert.AreEqual(8.35f, ApartmentEdit.Snap(8.36f, beside, out onLine), 1e-3f);
            Assert.IsFalse(onLine);
            var past = ApartmentEdit.PlanLines(layout, 0, 6, 8);
            Assert.AreEqual(outside + 0.3f, ApartmentEdit.Snap(outside + 0.3f, past, out _), 0.03f, "No wall there to run into");
            Assert.AreEqual((0, 2), ApartmentEdit.WallAt(layout, new Vector2(outside - 0.05f, 1)) is var (r, s, _) ? (r, s) : (-1, -1));
            Assert.IsNull(ApartmentEdit.WallAt(layout, new Vector2(2, 2)));
        }

        // ---- Adding on a wall ----

        [TestCase(0.1f, 0f)]
        [TestCase(1.7f, 1.25f)]
        [TestCase(2f, 1.55f)]
        [TestCase(3.95f, 3.1f)]
        public void AWindowGoesWhereTheWallWasClicked(float click, float start)
        {
            int added = -1;
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e => added = ApartmentEdit.AddOpeningNear(e, 0, 0, "Window_Euro_PVC_One_Sash", click));
            Side side = a.rooms[0].sides[0];
            Assert.IsTrue(side.pieces[added].IsOpening);
            Assert.AreEqual(start, side.pieces.Take(added).Sum(p => p.width), 1e-3f);
            Assert.AreEqual(4, side.Length, 1e-3f);
            Assert.IsTrue(side.pieces.All(p => p.width >= ApartmentEdit.Shortest));
        }

        [Test]
        public void ASecondWindowGoesBesideTheFirst()
        {
            int added = -1;
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e =>
            {
                ApartmentEdit.AddOpeningNear(e, 0, 0, "Window_Euro_PVC_Two_Sash", 2);
                added = ApartmentEdit.AddOpeningNear(e, 0, 0, "Window_Euro_PVC_One_Sash", 2.1f);
            });
            Assert.AreEqual(2.75f, a.rooms[0].sides[0].pieces.Take(added).Sum(p => p.width), 1e-3f);
            StringAssert.Contains("longest free stretch", Assert.Throws<LayoutException>(() =>
                ApartmentEdit.Apply(a, e => ApartmentEdit.AddOpeningNear(e, 0, 0, "Window_Euro_PVC_Two_Sash", 2))).Message);
        }

        [Test]
        public void AnAirConditionerAvoidsDoorsOnBothSidesOfAWall()
        {
            float x = 4 + Wall("E2");
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e =>
            {
                ApartmentEdit.DrawRoom(e, new Vector2(x, 0), new Vector2(x + 3, 4), "E2");
                int door = ApartmentEdit.AddOpeningNear(e, 0, 2, "Door_Balcony_PVC", 3);
                e.rooms[0].sides[2].pieces[door].height = 2.5f;
            });
            Side wall = a.rooms[0].sides[2];
            LayoutSide side = Layout(a, 0).Sides[2];
            int opening = wall.pieces.FindIndex(p => p.IsOpening);
            float middle = wall.pieces.Take(opening).Sum(p => p.width) + 0.45f;
            Vector2 door = side.Start + side.Direction * middle;
            var model = new AirConditioner { position = new Vector3(0, 2.2f, 0) };
            foreach (float inside in new[] { -0.1f, Wall("E2") + 0.1f })
            {
                Vector2 at = door + side.Outward * inside;
                AirConditioner unit = AcPlaces.Hang(a, model, new Vector3(at.x, 0, at.y));
                Assert.GreaterOrEqual(Mathf.Abs(unit.position.z - door.y), 0.45f + model.width / 2 - 1e-3f);
                Assert.AreEqual(inside < 0 ? 4 : x, unit.position.x, 1e-3f, "On the side that was clicked");
            }
        }

        // ---- Heated floors ----

        [Test]
        public void AHeatedFloorFollowsItsRoom()
        {
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.AddHeatedFloor(e, 0, Vector2.one));
            Assert.AreEqual(new Rect(0.2f, 0.2f, 3.6f, 3.6f), a.heatedFloors[0].Area);
            Apartment smaller = ApartmentEdit.Apply(a, e => ApartmentEdit.SlideWall(e, 0, 2, -1));
            Assert.AreEqual(3, smaller.heatedFloors[0].Area.xMax, 1e-3f, "The wall cuts it off");
            Apartment moved = ApartmentEdit.Apply(a, e => ApartmentEdit.DragRoom(e, 0, new Vector2(2, 1)));
            Assert.AreEqual(new Vector2(2.2f, 1.2f), moved.heatedFloors[0].position);
            StringAssert.Contains("overlap", Assert.Throws<LayoutException>(() =>
                ApartmentEdit.Apply(a, e => ApartmentEdit.AddHeatedFloor(e, 0, Vector2.one))).Message);
            StringAssert.Contains("inner corner", Assert.Throws<LayoutException>(() =>
                ApartmentEdit.Apply(a, e => ApartmentEdit.CutCorner(e, 0, 1, 1, 1))).Message);
            Apartment loaded = ScenarioFile.Copy(a);
            Assert.AreEqual(a.heatedFloors[0].Area, loaded.heatedFloors[0].Area);
        }

        [Test]
        public void EdgesOfAHeatedFloorCanBeDragged()
        {
            var layout = ApartmentLayout.Build(SampleApartment.Empty());
            var area = new Rect(1, 1, 2, 2);
            Assert.AreEqual(Vector2Int.zero, ApartmentEdit.EdgesAt(area, new Vector2(2, 2)));
            Assert.AreEqual(new Vector2Int(1, -1), ApartmentEdit.EdgesAt(area, new Vector2(2.95f, 1.05f)));
            Assert.AreEqual(new Rect(1, 1, 2.5f, 2), ApartmentEdit.DragArea(layout, area, new Vector2Int(1, 0), new Vector2(0.51f, 1)));
            Assert.AreEqual(4, ApartmentEdit.DragArea(layout, area, new Vector2Int(1, 0), new Vector2(9, 0)).xMax, 1e-3f, "Up to the wall");
            Assert.AreEqual(new Rect(2, 0, 2, 2), ApartmentEdit.DragArea(layout, area, Vector2Int.zero, new Vector2(1.5f, -1.5f)));
        }

        // ---- Open walls and glass ----

        [Test]
        public void AWallCanGoAndComeBack()
        {
            Apartment before = SampleApartment.Empty();
            Apartment open = ApartmentEdit.Apply(before, e => ApartmentEdit.OpenWall(e, 0, 1));
            Piece gap = open.rooms[0].sides[1].pieces.Single();
            Assert.IsTrue(gap.IsGap && gap.state == OpeningState.Open);
            Assert.AreEqual((4f, 2.7f), (gap.width, gap.height));
            Apartment lower = ApartmentEdit.Apply(open, e => ApartmentEdit.SetCeiling(e, 0, 2.4f));
            Assert.AreEqual(2.4f, lower.rooms[0].sides[1].pieces[0].height, 1e-3f);
            Apartment longer = ApartmentEdit.Apply(open, e => ApartmentEdit.SlideWall(e, 0, 2, 1));
            Assert.AreEqual(5, longer.rooms[0].sides[1].Length, 1e-3f, "An open side still changes its length");
            Apartment back = ApartmentEdit.Apply(open, e => ApartmentEdit.CloseWall(e, 0, 1));
            Assert.AreEqual(before.rooms[0].sides[1].pieces.Single().wall, back.rooms[0].sides[1].pieces.Single().wall);
        }

        [Test]
        public void AWallWithADeviceOnItStays()
        {
            Apartment sample = Sample;
            Vector2 unit = new(sample.airConditioners[0].position.x, sample.airConditioners[0].position.z);
            (int room, int side) = (from r in Enumerable.Range(0, sample.rooms.Count)
                from i in Enumerable.Range(0, sample.rooms[r].sides.Count)
                let s = Layout(sample, r).Sides[i]
                let along = Vector2.Dot(unit - s.Start, s.Direction)
                let away = Vector2.Dot(unit - s.Start, s.Outward)
                // It may hang on the far face of a wall that the neighbouring room owns.
                where !s.Source.ownedByOtherRoom && along > 0 && along < s.Length && away > -0.3f && away < s.Pieces[0].Wall.Thickness + 0.05f
                select (r, i)).First();
            StringAssert.Contains("hangs on this wall", Assert.Throws<LayoutException>(() => ApartmentEdit.Apply(sample, e => ApartmentEdit.OpenWall(e, room, side))).Message);
            StringAssert.Contains("hangs on this wall", Assert.Throws<LayoutException>(() => ApartmentEdit.Apply(sample, e => ApartmentEdit.GlassWall(e, room, side))).Message);
        }

        [Test]
        public void AWholeWallCanBeWindows()
        {
            Apartment a = ApartmentEdit.Apply(SampleApartment.Empty(), e => ApartmentEdit.GlassWall(e, 0, 0));
            Side side = a.rooms[0].sides[0];
            Assert.AreEqual(3, side.pieces.Count);
            Assert.AreEqual(4, side.Length, 1e-3f);
            Assert.IsTrue(side.pieces.All(p => p.IsOpening && !p.IsGap && p.sill == 0 && p.height == 2.7f));
            // Doors stay.
            Apartment door = ApartmentEdit.Apply(SampleApartment.Empty(), e =>
            {
                ApartmentEdit.AddOpeningNear(e, 0, 0, "Door_Balcony_PVC", 2);
                ApartmentEdit.GlassWall(e, 0, 0);
            });
            Assert.AreEqual(1, door.rooms[0].sides[0].pieces.Count(p => p.opening == "Door_Balcony_PVC"));
            Assert.AreEqual(4, door.rooms[0].sides[0].Length, 1e-3f);
        }

        [Test]
        public void ComparingDoorsLeavesOpenWallsOpen()
        {
            Apartment a = ApartmentEdit.Apply(Sample, e => ApartmentEdit.OpenWall(e, 0, 2, 2));
            foreach (ComparisonCase item in Comparison.Variants(a, ComparisonKind.Doors))
                Assert.IsTrue(item.Apartment.rooms[0].sides[2].pieces.Where(p => p.IsGap).All(p => p.state == OpeningState.Open));
        }
    }
}
