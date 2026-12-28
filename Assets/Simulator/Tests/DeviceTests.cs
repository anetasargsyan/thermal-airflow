using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class DeviceTests
    {
        static AirConditioner Unit(DeviceMode mode, float target) => new()
            { position = new Vector3(1.5f, 2.2f, 0), direction = Vector3.forward, mode = mode, target = target, response = 0 };

        static Apartment OneRoom(params AirConditioner[] units)
        {
            Apartment apartment = TestRun.Insulated(TestRun.Box("Room", 0, 3, 4));
            apartment.airConditioners.AddRange(units);
            return apartment;
        }

        [TestCase(DeviceMode.Cool, 0.1f)]
        [TestCase(DeviceMode.Heat, 0.1f)]
        [TestCase(DeviceMode.Cool, 0.2f)]
        public void AirConditionerDeliversItsCapacity(DeviceMode mode, float cell)
        {
            bool cooling = mode == DeviceMode.Cool;
            AirConditioner unit = Unit(mode, cooling ? 0 : 50);
            using var run = new TestRun(OneRoom(unit), cell);
            FieldStats stats = run.Advance(30);
            DeviceStatus status = run.Devices.ReadStatus()[0];
            double expected = (cooling ? -unit.coolingCapacity : unit.heatingCapacity) * 30, found = run.Heat(20) + run.HeatLost;
            TestContext.WriteLine($"{mode} {cell}: expected {expected / 1000:F2} kJ, unit {status.Delivered / 1000:F2}, room {found / 1000:F2}; " +
                $"supply {status.Supply:F1} °C, air {stats.MinTemperature:F1} to {stats.MaxTemperature:F1} °C, volume error {stats.RmsDivergence:E1} 1/s");
            Assert.AreEqual(expected, status.Delivered, 100);
            Assert.AreEqual(expected, found, System.Math.Abs(expected) * 0.01);
        }

        /// <summary>Intake and outlet balance, so a closed room neither gains nor loses air.</summary>
        [Test]
        public void AirConditionerAddsNoAir([Values(0f, 30f, 90f)] float louver, [Values(0.05f, 0.1f, 0.2f)] float cell)
        {
            AirConditioner unit = Unit(DeviceMode.Cool, 20);
            unit.louver = louver;
            Apartment apartment = OneRoom(unit);
            var grid = new VoxelGrid(ApartmentLayout.Build(apartment), apartment.furniture, cell, apartment.airConditioners);
            var faces = new List<FixedFace>();
            unit.AddFaces(grid, faces, new List<int>(), new List<int>());
            float into = 0, outOf = 0;
            foreach (FixedFace face in faces)
            {
                // The unit's cells are solid, so a face belongs to the unit's outside on its other side.
                bool airAbove = grid.Kind(face.Cell) == CellKind.Air;
                float leaving = airAbove ? face.Speed : -face.Speed;
                if (leaving > 0) outOf += leaving; else into -= leaving;
            }
            Assert.AreEqual(unit.flow / 3600, outOf * cell * cell, 1e-4f);
            Assert.AreEqual(outOf, into, 1e-3f);

            using var run = new TestRun(apartment, cell);
            FieldStats stats = run.Advance(cell < 0.1f ? 2 : 10);
            Assert.Less(stats.RmsDivergence, 1e-3f);
            Assert.AreEqual(20, stats.MinTemperature, 1e-2f, "At its target the unit only moves air");
            Assert.Greater(stats.MaxSpeed, 0.5f);
        }

        [Test]
        public void WorksOnEveryWall()
        {
            foreach ((Vector3 at, Vector3 facing) in new[]
            {
                (new Vector3(1.5f, 2.2f, 0), Vector3.forward), (new Vector3(1.5f, 2.2f, 4), Vector3.back),
                (new Vector3(0, 2.2f, 2), Vector3.right), (new Vector3(3, 2.2f, 2), Vector3.left)
            })
            {
                AirConditioner unit = Unit(DeviceMode.Cool, 0);
                (unit.position, unit.direction) = (at, facing);
                using var run = new TestRun(OneRoom(unit), 0.1f);
                run.Advance(5);
                // The jet leaves at an angle, so look for it below the unit rather than at one height.
                float jet = Enumerable.Range(15, 6).Max(y => Vector3.Dot(run.Speed(new Vector3(at.x, y * 0.1f + 0.05f, at.z) + facing * 0.45f), facing));
                TestContext.WriteLine($"facing {facing}: {jet:F2} m/s into the room, {(run.Heat(20) + run.HeatLost) / 1000:F2} kJ of -12.5");
                Assert.Greater(jet, 0.3f);
                Assert.AreEqual(-12500, run.Heat(20) + run.HeatLost, 200);
            }
        }

        [Test]
        public void SeveralUnitsAddUp()
        {
            AirConditioner left = Unit(DeviceMode.Cool, 0), right = Unit(DeviceMode.Heat, 50);
            left.position.x = 0.7f;
            right.position.x = 2.3f;
            using var run = new TestRun(OneRoom(left, right), 0.1f);
            run.Advance(15);
            DeviceStatus[] status = run.Devices.ReadStatus();
            Assert.AreEqual(-37500, status[0].Delivered, 100);
            Assert.AreEqual(48000, status[1].Delivered, 100);
            Assert.AreEqual(10500, run.Heat(20) + run.HeatLost, 300);
        }

        [Test]
        public void ThermostatStopsAtItsTarget()
        {
            Apartment apartment = OneRoom();
            apartment.heatSources.Add(new HeatSource
            {
                position = new Vector3(0.1f, 0.1f, 1.5f), size = new Vector3(0.2f, 0.6f, 1), watts = 6000,
                thermostat = true, target = 23, sensor = new Vector3(2, 1.2f, 2)
            });
            using var run = new TestRun(apartment, 0.2f);
            run.Advance(150);
            DeviceStatus status = run.Devices.ReadStatus()[0];
            TestContext.WriteLine($"felt {status.Sensed:F2} °C, power {status.Power:F0} W");
            Assert.That(status.Sensed, Is.InRange(21.5f, 23.5f));
            Assert.Less(status.Power, 5000);
        }

        [Test]
        public void RadiatorOutputFollowsItsWater()
        {
            float Power(float water)
            {
                Apartment apartment = OneRoom();
                apartment.heatSources.Add(new HeatSource
                    { position = new Vector3(0.1f, 0.1f, 1.5f), size = new Vector3(0.1f, 0.6f, 1), watts = 1000, water = water });
                using var run = new TestRun(apartment, 0.2f);
                run.Advance(0.05f);
                return run.Devices.ReadStatus()[0].Power;
            }

            Assert.AreEqual(1000, Power(70), 1);
            Assert.AreEqual(1000 * Mathf.Pow(0.5f, 1.3f), Power(45), 1);
        }

        [Test]
        public void SwitchedOffDevicesLeaveTheAirAlone()
        {
            Apartment apartment = OneRoom(Unit(DeviceMode.Off, 0));
            apartment.heatSources.Add(new HeatSource { on = false, position = new Vector3(1, 0.1f, 1) });
            using var run = new TestRun(apartment, 0.2f, new Fan { on = false, position = new Vector3(1.5f, 1, 2) });
            FieldStats stats = run.Advance(5);
            Assert.AreEqual(0, stats.MaxSpeed, 1e-4f);
            Assert.AreEqual(20, stats.MaxTemperature, 1e-3f);
        }

        [Test]
        public void SettingsChangeWhileRunning()
        {
            AirConditioner unit = Unit(DeviceMode.Cool, 0);
            using var run = new TestRun(OneRoom(unit), 0.2f);
            run.Advance(5);
            unit.mode = DeviceMode.Off;
            run.ApplySettings();
            run.Advance(5);
            DeviceStatus status = run.Devices.ReadStatus()[0];
            Assert.AreEqual(0, status.Power, 1e-3f);
            Assert.AreEqual(-12500, status.Delivered, 50);
            unit.mode = DeviceMode.Heat;
            unit.target = 50;
            run.ApplySettings();
            run.Advance(5);
            Assert.AreEqual(3500, run.Devices.ReadStatus()[0].Delivered, 80);
        }
    }
}
