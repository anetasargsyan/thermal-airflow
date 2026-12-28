using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class TemperatureTests
    {
        static HeatSource Heater(float watts, float height = 0.1f) => new()
            { position = new Vector3(1.3f, height, 1.8f), size = new Vector3(0.4f, 0.4f, 0.4f), watts = watts };

        [Test]
        public void UniformAirStaysUniform()
        {
            using var run = new TestRun(TestRun.TwoRooms(OpeningState.Open), 0.1f,
                new Fan { position = new Vector3(2f, 1f, 2f), direction = Vector3.right, flow = 1200 });
            FieldStats stats = run.Advance(20);
            Assert.AreEqual(20, stats.MinTemperature, 1e-3f);
            Assert.AreEqual(20, stats.MaxTemperature, 1e-3f);
        }

        [Test]
        public void HeatInAirMatchesTheHeaterEnergy([Values(0.1f, 0.2f)] float cell)
        {
            Apartment apartment = TestRun.TwoRooms(OpeningState.Open);
            apartment.heatSources.Add(Heater(1000));
            using var run = new TestRun(apartment, cell);
            FieldStats stats = run.Advance(60);
            TestContext.WriteLine($"{run.Heat(20) / 1000:F2} kJ in air and {run.HeatLost / 1000:F2} in walls of 60, {stats.MinTemperature:F2} to {stats.MaxTemperature:F2} °C, fastest {stats.MaxSpeed:F2} m/s");
            Assert.AreEqual(60000, run.Heat(20) + run.HeatLost, 300);
            Assert.Greater(stats.MinTemperature, 19.95f, "Warming never makes air colder");
        }

        [Test]
        public void WarmAirRisesAndCoolAirSinks()
        {
            foreach (float watts in new[] { 1000f, -1000f })
            {
                Apartment apartment = TestRun.Insulated(TestRun.Box("Room", 0, 3, 4));
                apartment.heatSources.Add(Heater(watts, watts > 0 ? 0.1f : 2.1f));
                using var run = new TestRun(apartment, 0.1f);
                run.Advance(40);
                float middle = run.Speed(new Vector3(1.5f, 1.3f, 2f)).y;
                float ceiling = run.Temperature(new Vector3(0.5f, 2.6f, 0.5f)), floor = run.Temperature(new Vector3(0.5f, 0.1f, 0.5f));
                TestContext.WriteLine($"{watts} W: {middle:F2} m/s, ceiling {ceiling:F2} °C, floor {floor:F2} °C");
                Assert.Greater(middle * Mathf.Sign(watts), 0.2f);
                Assert.Greater(ceiling, floor + 0.3f);
            }
        }

        [Test]
        public void ColdAirEntersLowThroughAnOpenDoorway()
        {
            Apartment apartment = TestRun.TwoRooms(OpeningState.Closed);
            Piece door = Piece.Opening("Door_Balcony_PVC");
            door.state = OpeningState.Open;
            apartment.rooms[0].sides[0] = new Side(Piece.Wall("E2", 1.5f), door, Piece.Wall("E2", 1.6f));
            apartment.outdoorTemperature = 0;
            using var run = new TestRun(apartment, 0.1f);
            FieldStats stats = run.Advance(20);
            float low = run.Speed(new Vector3(0.1f, 0.3f, 1.95f)).x, high = run.Speed(new Vector3(0.1f, 2.0f, 1.95f)).x;
            TestContext.WriteLine($"bottom {low:F2} m/s, top {high:F2} m/s, {stats.MinTemperature:F1} to {stats.MaxTemperature:F1} °C");
            Assert.Greater(low, 0.2f, "Cold air flows in at the bottom");
            Assert.Less(high, -0.2f, "Warm air flows out at the top");
            Assert.That(stats.MinTemperature, Is.InRange(-0.3f, 20f));
            Assert.Less(stats.MaxTemperature, 20.3f);
        }
    }
}
