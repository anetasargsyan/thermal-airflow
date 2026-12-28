using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace ThermalAirflow.Tests
{
    public class ViewTests
    {
        static T Shader<T>(string file) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>("Assets/Simulator/Shaders/" + file);

        [Test]
        public void ReadingsMatchTheField()
        {
            Apartment apartment = TestRun.TwoRooms(OpeningState.Open);
            apartment.heatSources.Add(new HeatSource { position = new Vector3(1, 0.1f, 1), watts = 2000 });
            using var run = new TestRun(apartment, 0.1f);
            run.Advance(15);
            Vector3[] places = { new(1.25f, 1.55f, 1.25f), new(4.55f, 1.05f, 2.05f), new(3.05f, 2.6f, 0.5f), new(-9, 0, 0) };
            Reading reading = run.Runner.Measurements.Read(places);
            for (int room = 0; room < 2; room++)
            {
                float[] cells = Enumerable.Range(0, run.Grid.Count)
                    .Where(i => run.Grid.Kind(i) == CellKind.Air && run.Grid.Zone(i) == room).Select(i => run.State[i].w).ToArray();
                Assert.AreEqual(cells.Average(), reading.Rooms[room].Mean, 2e-3f);
                Assert.AreEqual(cells.Min(), reading.Rooms[room].Lowest);
                Assert.AreEqual(cells.Max(), reading.Rooms[room].Highest);
            }
            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(reading.Points[i].Valid);
                Assert.AreEqual(run.Temperature(places[i]), reading.Points[i].Temperature);
                Assert.AreEqual(0, (run.Speed(places[i]) - reading.Points[i].Velocity).magnitude, 1e-5f);
            }
            Assert.IsFalse(reading.Points[2].Valid, "Inside a wall");
            Assert.IsFalse(reading.Points[3].Valid, "Outside the grid");
        }

        /// <summary>Draws a slice of known temperatures and compares the picture with the legend's colours.</summary>
        [Test]
        public void SliceShowsTheLegendsColours([Values] SliceDirection direction)
        {
            using var run = new TestRun(TestRun.Insulated(TestRun.Box("Room", 0, 3, 3)), 0.1f);
            VoxelGrid grid = run.Grid;
            var state = new Vector4[grid.Count];
            for (int i = 0; i < state.Length; i++) state[i].w = 15 + 5 * (i % 4);
            run.Runner.Buffers.State.SetData(state);
            var holder = new GameObject("View");
            var camera = new GameObject("Camera").AddComponent<Camera>();
            var target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                var view = holder.AddComponent<GridSliceView>();
                view.shader = Shader<Shader>("GridSlice.shader");
                view.volumeShader = Shader<Shader>("GridVolume.shader");
                (view.direction, view.height, view.x, view.z) = (direction, 1.25f, 1.25f, 1.25f);
                view.Show(run.Runner.Buffers);
                var point = new Vector3(1.25f, 1.25f, 1.25f);
                Vector3Int c = grid.WorldToCell(point);
                Vector3 facing = Vector3.zero;
                facing[view.Axis] = -1;
                camera.transform.position = point - facing;
                camera.transform.rotation = Quaternion.LookRotation(facing, view.Axis == 1 ? Vector3.forward : Vector3.up);
                camera.orthographic = true;
                camera.orthographicSize = 0.02f;
                camera.nearClipPlane = 0.01f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.targetTexture = target;
                view.Draw();
                camera.Render();
                RenderTexture.active = target;
                var image = new Texture2D(64, 64, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                Color shown = image.GetPixel(32, 32);
                float value = state[grid.Index(c.x, c.y, c.z)].w;
                // The slice lets 5% of the black background through.
                Color expected = (ColourScale.At(SliceMode.Temperature, (value - view.coldest) / (view.warmest - view.coldest)).linear * 0.95f).gamma;
                TestContext.WriteLine($"{value} °C: {shown}, legend {expected}");
                for (int i = 0; i < 3; i++) Assert.AreEqual(expected[i], shown[i], 0.02f);
                Assert.IsTrue(view.Hit(camera.ScreenPointToRay(new Vector3(32, 32)), out Vector3 hit));
                Assert.AreEqual(c, grid.WorldToCell(hit));
            }
            finally
            {
                RenderTexture.active = null;
                UnityEngine.Object.DestroyImmediate(holder);
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
                target.Release();
            }
        }

        static float[] Tracers(FlowView view)
        {
            var data = new float[view.Particles.count * 12];
            view.Particles.GetData(data);
            return data;
        }

        [Test]
        public void TracersFollowTheAirAndRestInStillAir()
        {
            var holder = new GameObject("Flow");
            try
            {
                holder.AddComponent<GridSliceView>();
                var view = holder.AddComponent<FlowView>();
                view.arrowShader = Shader<Shader>("Arrows.shader");
                view.tracerShader = Shader<Shader>("Tracers.shader");
                view.tracerCompute = Shader<ComputeShader>("Tracers.compute");
                using var still = new TestRun(TestRun.Insulated(TestRun.Box("Room", 0, 3, 4)), 0.1f);
                view.Show(still.Runner.Buffers);
                view.Advance(0.05f);
                view.Advance(0.05f);
                float[] before = Tracers(view);
                for (int i = 0; i < 20; i++) view.Advance(0.05f);
                float[] after = Tracers(view);
                int alive = 0;
                for (int i = 0; i < before.Length; i += 12)
                {
                    if (before[i + 7] <= 0 || after[i + 3] < before[i + 3]) continue;
                    alive++;
                    for (int k = 0; k < 3; k++) Assert.AreEqual(before[i + k], after[i + k]);
                }
                Assert.Greater(alive, view.Particles.count / 2);

                using var moving = new TestRun(TestRun.TwoRooms(OpeningState.Closed), 0.1f,
                    new Fan { position = new Vector3(1.5f, 1.2f, 2), direction = Vector3.right });
                moving.Advance(5);
                view.Show(moving.Runner.Buffers);
                for (int i = 0; i < 3; i++) view.Advance(0.02f);
                before = Tracers(view);
                view.Advance(0.02f);
                after = Tracers(view);
                int moved = 0;
                for (int i = 0; i < before.Length; i += 12)
                {
                    if (before[i + 7] <= 0 || after[i + 3] < before[i + 3]) continue;
                    var travelled = new Vector3(after[i] - before[i], after[i + 1] - before[i + 1], after[i + 2] - before[i + 2]) * 0.1f;
                    var velocity = new Vector3(after[i + 4], after[i + 5], after[i + 6]);
                    if (velocity.magnitude < 0.3f) continue;
                    if ((travelled - velocity * 0.02f).magnitude < 1e-4f) moved++;
                }
                TestContext.WriteLine($"{alive} at rest in still air, {moved} moved at the air's speed");
                Assert.Greater(moved, 100);
                for (int i = 0; i < 500; i++) view.Advance(0.02f);
                after = Tracers(view);
                for (int i = 0; i < after.Length; i += 12)
                {
                    if (after[i + 7] <= 0) continue;
                    int cell = moving.Grid.Index((int)after[i], (int)after[i + 1], (int)after[i + 2]);
                    Assert.AreEqual(CellKind.Air, moving.Grid.Kind(cell), "Tracers never enter walls");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(holder);
            }
        }

        [Test]
        public void HistoryCoversTheWholeRun()
        {
            var history = new History(1, 100);
            for (double t = 0; t < 5000; t += 0.25) history.Add(t, new[] { (float)t });
            Assert.Less(history.Times.Count, 100);
            Assert.AreEqual(0, history.Times[0]);
            Assert.Greater(history.Times[^1], 5000 - 2 * history.Interval);
            for (int i = 0; i < history.Times.Count; i++) Assert.AreEqual((float)history.Times[i], history.Values[i][0]);
        }

        [TestCase(20f, 4, 5f)]
        [TestCase(3f, 4, 1f)]
        [TestCase(0.7f, 4, 0.2f)]
        public void AxisStepsAreRound(float span, int most, float expected) =>
            Assert.AreEqual(expected, HistoryGraph.NiceStep(span, most), 1e-5f);
    }
}
