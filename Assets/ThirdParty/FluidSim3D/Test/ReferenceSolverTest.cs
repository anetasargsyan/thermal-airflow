using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow.ReferenceTest
{
    /// <summary>
    /// Runs the unmodified reference shaders in the order SmokeFluidSim.cs uses, then checks that the
    /// result is finite, that warm smoke rises, and how much divergence the pressure step leaves.
    /// </summary>
    public sealed class ReferenceSolverTest : MonoBehaviour
    {
        const int W = 32, H = 64, D = 32, Threads = 8, Steps = 100;
        const float Dt = 0.1f;

        public ComputeShader impulse, advect, buoyancy, vorticity, confinement;
        public ComputeShader divergence, jacobi, projection, obstacles;

        static readonly Vector4 Size = new Vector4(W, H, D, 0);
        ComputeBuffer[] density, temperature, velocity, pressure;
        ComputeBuffer temp3, solid;
        string report = "Running reference solver...";

        IEnumerator Start()
        {
            density = Pair(4); temperature = Pair(4); velocity = Pair(12); pressure = Pair(4);
            temp3 = Zeroed(12); solid = Zeroed(4);

            obstacles.SetBuffer(0, "_Write", solid);
            Run(obstacles, 0);

            Vector3[] before = null;
            for (int step = 0; step < Steps; step++)
            {
                Advect(1, temperature, "1f", 0.995f);
                Advect(1, density, "1f", 0.999f);
                Advect(0, velocity, "3f", 0.995f);
                Buoyancy();
                Impulse(density, 1f);
                Impulse(temperature, 10f);
                Confinement();
                if (step == Steps - 1)
                {
                    var r = AsyncGPUReadback.Request(velocity[0]);
                    while (!r.done) yield return null;
                    if (!r.hasError) before = r.GetData<Vector3>().ToArray();
                }
                Project(10);
                if (step % 5 == 0) yield return null;
            }

            var rd = AsyncGPUReadback.Request(density[0]);
            while (!rd.done) yield return null;
            // Readback data only stays valid for one frame, so copy it before waiting on the next request.
            float[] smoke = rd.hasError ? null : rd.GetData<float>().ToArray();
            var rv = AsyncGPUReadback.Request(velocity[0]);
            while (!rv.done) yield return null;

            bool ok = smoke != null && !rv.hasError && before != null;
            if (ok)
            {
                var after = rv.GetData<Vector3>().ToArray();
                double mass = 0, moment = 0, maxSpeed = 0;
                bool finite = true;
                for (int i = 0; i < smoke.Length; i++)
                {
                    finite &= !float.IsNaN(smoke[i]) && !float.IsInfinity(smoke[i]);
                    float speed = after[i].magnitude;
                    finite &= !float.IsNaN(speed) && !float.IsInfinity(speed);
                    mass += smoke[i];
                    moment += smoke[i] * (i / W % H);
                    maxSpeed = Math.Max(maxSpeed, speed);
                }
                double height = moment / Math.Max(mass, 1e-9);
                double sourceHeight = 0.1 * (H - 1);
                double divBefore = Divergence(before), divAfter = Divergence(after);
                ok = finite && mass > 0 && height > sourceHeight + 3 && maxSpeed > 0.01 && divAfter < divBefore;
                report = $"finite {finite}, smoke {mass:F1}, mean height {height:F1} cells (source {sourceHeight:F1}), " +
                         $"max speed {maxSpeed:F2} cells/s\nRMS divergence {divBefore:E2} before, {divAfter:E2} after 10 pressure iterations";
            }
            else report = "readback error";
            report = (ok ? "PASS" : "FAIL") + "  reference solver, " + SystemInfo.graphicsDeviceType + "\n" + report;
            Debug.Log("[ReferenceSolverTest] " + report);
        }

        static ComputeBuffer Zeroed(int stride)
        {
            var b = new ComputeBuffer(W * H * D, stride);
            b.SetData(new byte[W * H * D * stride]);
            return b;
        }

        static ComputeBuffer[] Pair(int stride) => new[] { Zeroed(stride), Zeroed(stride) };
        static void Swap(ComputeBuffer[] b) => (b[0], b[1]) = (b[1], b[0]);

        static void Run(ComputeShader s, int kernel)
        {
            s.SetVector("_Size", Size);
            s.Dispatch(kernel, W / Threads, H / Threads, D / Threads);
        }

        void Advect(int kernel, ComputeBuffer[] field, string suffix, float dissipate)
        {
            advect.SetFloat("_DeltaTime", Dt);
            advect.SetFloat("_Dissipate", dissipate);
            advect.SetFloat("_Forward", 1f);
            advect.SetFloat("_Decay", 0f);
            advect.SetBuffer(kernel, "_Read" + suffix, field[0]);
            advect.SetBuffer(kernel, "_Write" + suffix, field[1]);
            advect.SetBuffer(kernel, "_Velocity", velocity[0]);
            advect.SetBuffer(kernel, "_Obstacles", solid);
            Run(advect, kernel);
            Swap(field);
        }

        void Buoyancy()
        {
            buoyancy.SetVector("_Up", Vector3.up);
            buoyancy.SetFloat("_Buoyancy", 1f);
            buoyancy.SetFloat("_AmbientTemperature", 0f);
            buoyancy.SetFloat("_Weight", 0.0125f);
            buoyancy.SetFloat("_DeltaTime", Dt);
            buoyancy.SetBuffer(0, "_Write", velocity[1]);
            buoyancy.SetBuffer(0, "_Velocity", velocity[0]);
            buoyancy.SetBuffer(0, "_Density", density[0]);
            buoyancy.SetBuffer(0, "_Temperature", temperature[0]);
            Run(buoyancy, 0);
            Swap(velocity);
        }

        void Impulse(ComputeBuffer[] field, float amount)
        {
            impulse.SetFloat("_Radius", 0.04f);
            impulse.SetFloat("_Amount", amount);
            impulse.SetFloat("_DeltaTime", Dt);
            impulse.SetVector("_Pos", new Vector4(0.5f, 0.1f, 0.5f, 0f));
            impulse.SetBuffer(0, "_Read", field[0]);
            impulse.SetBuffer(0, "_Write", field[1]);
            Run(impulse, 0);
            Swap(field);
        }

        void Confinement()
        {
            vorticity.SetBuffer(0, "_Write", temp3);
            vorticity.SetBuffer(0, "_Velocity", velocity[0]);
            Run(vorticity, 0);
            confinement.SetFloat("_DeltaTime", Dt);
            confinement.SetFloat("_Epsilon", 1f);
            confinement.SetBuffer(0, "_Write", velocity[1]);
            confinement.SetBuffer(0, "_Read", velocity[0]);
            confinement.SetBuffer(0, "_Vorticity", temp3);
            Run(confinement, 0);
            Swap(velocity);
        }

        void Project(int iterations)
        {
            divergence.SetBuffer(0, "_Write", temp3);
            divergence.SetBuffer(0, "_Velocity", velocity[0]);
            divergence.SetBuffer(0, "_Obstacles", solid);
            Run(divergence, 0);
            jacobi.SetBuffer(0, "_Divergence", temp3);
            jacobi.SetBuffer(0, "_Obstacles", solid);
            for (int i = 0; i < iterations; i++)
            {
                jacobi.SetBuffer(0, "_Write", pressure[1]);
                jacobi.SetBuffer(0, "_Pressure", pressure[0]);
                Run(jacobi, 0);
                Swap(pressure);
            }
            projection.SetBuffer(0, "_Obstacles", solid);
            projection.SetBuffer(0, "_Pressure", pressure[0]);
            projection.SetBuffer(0, "_Velocity", velocity[0]);
            projection.SetBuffer(0, "_Write", velocity[1]);
            Run(projection, 0);
            Swap(velocity);
        }

        /// <summary>RMS central-difference divergence over cells at least two away from the walls.</summary>
        static double Divergence(Vector3[] v)
        {
            double sum = 0;
            int count = 0;
            for (int z = 2; z < D - 2; z++)
            for (int y = 2; y < H - 2; y++)
            for (int x = 2; x < W - 2; x++)
            {
                int i = x + W * (y + H * z);
                double d = 0.5 * (v[i + 1].x - v[i - 1].x + v[i + W].y - v[i - W].y + v[i + W * H].z - v[i - W * H].z);
                sum += d * d;
                count++;
            }
            return Math.Sqrt(sum / count);
        }

        void OnGUI() => GUI.Label(new Rect(12, 12, 900, 120), report);

        void OnDestroy()
        {
            foreach (var pair in new[] { density, temperature, velocity, pressure })
                if (pair != null) foreach (var b in pair) b?.Release();
            temp3?.Release();
            solid?.Release();
        }
    }
}
