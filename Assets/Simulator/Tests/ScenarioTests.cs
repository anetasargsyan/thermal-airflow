using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class ScenarioTests
    {
        [Test]
        public void UndoAndRedoWalkThroughEveryChange()
        {
            var session = new EditSession(SampleApartment.Create());
            string first = ScenarioFile.Write(session.Apartment, 0.1f);
            session.Selected = Selection.OfThing(0);
            Assert.IsTrue(session.DoThing((_, x) => ApartmentEdit.Move(x, Vector3.right)));
            Assert.IsTrue(session.Do(a => ApartmentEdit.SetLength(a, 0, 1, 6.5f)));
            string last = ScenarioFile.Write(session.Apartment, 0.1f);
            Assert.IsFalse(session.Do(a => ApartmentEdit.SetLength(a, 0, 1, 1)), "Too short for its windows");
            Assert.IsNotNull(session.Problem);
            Assert.AreEqual(last, ScenarioFile.Write(session.Apartment, 0.1f), "A refused change leaves no trace");
            session.Undo();
            session.Undo();
            Assert.AreEqual(first, ScenarioFile.Write(session.Apartment, 0.1f));
            Assert.IsFalse(session.CanUndo);
            session.Redo();
            session.Redo();
            Assert.AreEqual(last, ScenarioFile.Write(session.Apartment, 0.1f));
        }

        [Test]
        public void DeletingTheSelectionClearsIt()
        {
            var session = new EditSession(SampleApartment.Create());
            session.Selected = Selection.OfThing(ApartmentEdit.Things(session.Apartment).Count() - 1);
            session.DoThing(ApartmentEdit.Remove);
            Assert.AreEqual(SelectionKind.None, session.Selected.Kind);
        }

        [Test]
        public void ClickingFindsWhatIsUnderThePointer()
        {
            Apartment a = SampleApartment.Create();
            var layout = ApartmentLayout.Build(a);
            Selection Down(float x, float z, Selection now = default) => ApartmentPicker.Pick(a, layout, new Ray(new Vector3(x, 10, z), Vector3.down), now);
            Assert.AreEqual(Selection.OfRoom(0), Down(3, 1));
            Assert.AreEqual(Selection.OfRoom(1), Down(8, 5));
            Assert.AreEqual(Selection.OfThing(0), Down(1, 1), "The sofa");
            Assert.AreEqual(Selection.OfSide(0, 0), Down(-0.2f, 1), "First the whole wall");
            Assert.AreEqual(Selection.OfPiece(0, 0, 0), Down(-0.2f, 1, Selection.OfSide(0, 0)), "Then its piece");
            Assert.AreEqual(SelectionKind.None, Down(-5, -5).Kind);
            Selection window = ApartmentPicker.Pick(a, layout, new Ray(new Vector3(3, 1.5f, 3), Vector3.left), default);
            Assert.AreEqual(Selection.OfPiece(0, 0, 1), window, "A window is selected directly");
        }

        [Test]
        public void SavedScenariosCanBeListedReadAndDeleted()
        {
            var store = new ScenarioStore("ThermalAirflowTest" + Guid.NewGuid());
            try
            {
                store.Save("b", "2");
                store.Save("a", "1");
                store.Save("b", "3");
                CollectionAssert.AreEqual(new[] { "a", "b" }, store.Names);
                Assert.AreEqual("3", store.Read("b"));
            }
            finally
            {
                store.Delete("a");
                store.Delete("b");
                Assert.IsEmpty(store.Names);
            }
        }

        [TestCase("Main room: 0/5 °C", "Main-room--0-5--C.json")]
        [TestCase("../../x", "------x.json")]
        [TestCase("", "scenario.json")]
        public void FileNamesAreSafe(string name, string expected) => Assert.AreEqual(expected, BrowserFiles.FileName(name));

        [Test]
        public void EveryComparisonCanRun([Values] ComparisonKind kind)
        {
            Apartment source = SampleApartment.Create();
            string before = ScenarioFile.Write(source, 0.2f);
            var cases = Comparison.Variants(source, kind);
            Assert.GreaterOrEqual(cases.Count, 2);
            Assert.AreEqual(before, ScenarioFile.Write(source, 0.2f));
            foreach (ComparisonCase item in cases)
            {
                ApartmentEdit.Check(item.Apartment);
                using var run = new TestRun(item.Apartment, 0.2f, item.Apartment.fans.ToArray());
                Assert.AreEqual(0, run.Advance(1).Invalid, item.Name);
            }
        }

        [Test]
        public void ComparedCasesStopAtExactlyTheSameTime()
        {
            using var run = new TestRun(SampleApartment.Create(), 0.2f);
            run.Runner.StopAt = 1.2345;
            run.Runner.Speed = 1000;
            for (int i = 0; i < 1000 && !run.Runner.Stopped; i++) run.Runner.Update(0.01f);
            Assert.AreEqual(1.2345, run.Runner.Time, 1e-5);
        }

        static ScenarioFile File(string name, float height = 1.3f)
        {
            var file = new ScenarioFile { apartment = SampleApartment.Create(), cellSize = 0.2f };
            file.apartment.name = name;
            file.view = new ViewSettings { known = true, shape = GridShape.All, mode = SliceMode.Speed, height = height, opacity = 0.5f, cubeSize = 0.4f, speed = 5, cameraDistance = 12, cameraPitch = 40 };
            return file;
        }

        [Test]
        public void AFileBringsBackTheViewAndEveryDeviceSetting()
        {
            ScenarioFile file = File("Mine");
            file.apartment.airConditioners[0].mode = DeviceMode.Cool;
            file.apartment.outdoorTemperature = 31;
            string json = JsonUtility.ToJson(file);
            ScenarioFile read = ScenarioFile.Read(json);
            Assert.AreEqual(json, JsonUtility.ToJson(read));
            Assert.AreEqual(GridShape.All, read.view.shape);
            Assert.AreEqual(DeviceMode.Cool, read.apartment.airConditioners[0].mode);
        }

        [Test]
        public void StrangeViewsAreCorrectedAndOldFilesHaveNone()
        {
            ScenarioFile file = File("Mine", float.PositiveInfinity);
            (file.view.shape, file.view.speed, file.view.cameraDistance) = ((GridShape)99, -3, float.NaN);
            file.view.Correct();
            Assert.AreEqual((GridShape.Slice, 1f, 14f, 100f), (file.view.shape, file.view.speed, file.view.cameraDistance, file.view.height));
            string old = System.Text.RegularExpressions.Regex.Replace(ScenarioFile.Write(SampleApartment.Create(), 0.1f, false), ",\"view\":\\{.*$", "}");
            StringAssert.DoesNotContain("view", old);
            Assert.IsFalse(ScenarioFile.Read(old).view.known);
        }

        [Test]
        public void AProjectFileMovesEverythingToAnotherBrowser()
        {
            ScenarioStore here = new("ThermalAirflowTest" + Guid.NewGuid()), there = new("ThermalAirflowTest" + Guid.NewGuid());
            try
            {
                foreach (string name in new[] { "Flat", "House" }) here.Save(name, JsonUtility.ToJson(File(name)));
                here.Save("Broken", "{");
                string json = ProjectFile.Write(File("Open now"), here, out var unreadable);
                CollectionAssert.AreEqual(new[] { "Broken" }, unreadable);
                Assert.IsTrue(ProjectFile.IsProject(json));
                Assert.IsFalse(ProjectFile.IsProject(here.Read("Flat")));

                there.Save("Flat", JsonUtility.ToJson(File("Flat", 0.5f)));
                for (int i = 0; i < 2; i++)
                {
                    ProjectFile project = ProjectFile.Read(json);
                    project.AddTo(there);
                    Assert.AreEqual("Open now", project.current.apartment.name);
                    CollectionAssert.AreEqual(new[] { "Flat", "Flat (2)", "House" }, there.Names, "Nothing is overwritten or added twice");
                }
                Assert.AreEqual(0.5f, ScenarioFile.Read(there.Read("Flat")).view.height);
                Assert.Throws<LayoutException>(() => ProjectFile.Read(json.Replace("\"startTemperature\": 20", "\"startTemperature\": 900")));
            }
            finally
            {
                foreach (ScenarioStore store in new[] { here, there }) foreach (string name in store.Names) store.Delete(name);
            }
        }

        [Test]
        public void StartingNewKeepsWorkButNotCopies()
        {
            var store = new ScenarioStore("ThermalAirflowTest" + Guid.NewGuid());
            try
            {
                Assert.IsNull(store.Keep(new ScenarioFile { apartment = SampleApartment.Create() }), "Nobody changed it");
                Assert.IsNull(store.Keep(new ScenarioFile { apartment = SampleApartment.Empty() }));
                ScenarioFile mine = File("Home");
                Assert.AreEqual("Home", store.Keep(mine));
                Assert.IsNull(store.Keep(mine), "Saved already");
                mine.apartment.outdoorTemperature = 33;
                Assert.AreEqual("Home (2)", store.Keep(mine), "The first one stays as it was");
                Assert.AreEqual("Home", mine.apartment.name);
                Assert.AreEqual(0, ScenarioFile.Read(store.Read("Home")).apartment.outdoorTemperature);
                ScenarioFile second = ScenarioFile.Read(store.Read("Home (2)"));
                Assert.AreEqual((33f, "Home (2)"), (second.apartment.outdoorTemperature, second.apartment.name));
            }
            finally
            {
                foreach (string name in store.Names) store.Delete(name);
            }
        }

        [Test]
        public void SuggestedAcPlacesAreFreeAndCanRun()
        {
            Apartment a = SampleApartment.Create();
            string before = JsonUtility.ToJson(a);
            AirConditioner model = AcPlaces.Model(a, 0);
            var places = AcPlaces.Suggest(a, model);
            Assert.GreaterOrEqual(places.Count, 3, "The sample has several outer walls");
            var cases = AcPlaces.Cases(a, 0, places);
            Assert.AreEqual(places.Count + 1, cases.Count);
            Assert.AreEqual(before, JsonUtility.ToJson(a), "Comparing changes nothing");
            foreach (ComparisonCase item in cases)
            {
                Assert.AreEqual(1, item.Apartment.airConditioners.Count);
                ApartmentEdit.Check(item.Apartment);
                using var run = new TestRun(item.Apartment, 0.2f, item.Apartment.fans.ToArray());
                Assert.AreEqual(0, run.Advance(1).Invalid, item.Name);
            }
        }

        [Test]
        public void AcPlacesNeedFreeWall()
        {
            Apartment a = SampleApartment.Create();
            AirConditioner model = AcPlaces.Model(a, 0);
            // The window in the first wall runs from 2.2 to 3.7 m and up to 2.3 m, the unit hangs from 2.05 m.
            StringAssert.Contains("window", Assert.Throws<LayoutException>(() => AcPlaces.At(a, model, new Vector3(0.1f, 0, 2.9f))).Message);
            AirConditioner free = AcPlaces.At(a, model, new Vector3(0.1f, 0, 1));
            Assert.AreEqual(0, free.position.x, 1e-3f);
            Assert.IsTrue(AcPlaces.Same(free, AcPlaces.At(a, model, new Vector3(0.1f, 0, 1.2f))));
            a.airConditioners[0].mode = DeviceMode.Off;
            Assert.Throws<LayoutException>(() => AcPlaces.Cases(a, 0, new[] { new Vector3(0.1f, 0, 1) }));
        }

        [Test]
        public void AnEmptyApartmentCanComparePlacesAndTakeOne()
        {
            Apartment a = SampleApartment.Empty();
            var cases = AcPlaces.Cases(a, 0, AcPlaces.Suggest(a, AcPlaces.Model(a, 0)));
            Assert.AreEqual(4, cases.Count, "One for each wall, and none for a unit that isn't there");
            var session = new EditSession(a);
            Assert.IsTrue(session.Do(x => AcPlaces.Put(x, 0, cases[1].Unit)));
            Assert.AreEqual(cases[1].Unit.position, session.Apartment.airConditioners[0].position);
        }

        [Test]
        public void TheVerdictNamesTheBestPlace()
        {
            Apartment a = SampleApartment.Empty();
            var cases = AcPlaces.Cases(a, 0, AcPlaces.Suggest(a, AcPlaces.Model(a, 0)).Take(2).ToList());
            void Result(int i, float mean) => cases[i].Result = new ComparisonResult { RoomNames = new[] { "Room 1" }, Rooms = new[] { new RoomReading { Mean = mean } } };
            Result(0, 20);
            Result(1, 21);
            var comparison = new Comparison(cases, 600);
            Assert.AreEqual("", AcPlaces.Verdict(comparison), "Still running");
            comparison.Stop();
            StringAssert.Contains(cases[1].Name, AcPlaces.Verdict(comparison));
            Result(0, 21.05f);
            StringAssert.Contains("hardly matters", AcPlaces.Verdict(comparison));
        }
    }
}
