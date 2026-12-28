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
    }
}
