using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    /// <summary>
    /// Runs once at startup and checks that this device can run the simulation: compute shaders,
    /// structured buffers, 3D textures and asynchronous readback, each against known values.
    /// </summary>
    public sealed class ComputeCheck : MonoBehaviour
    {
        const int N = 16;
        const int Cells = N * N * N;
        const int BlurSteps = 20;
        const float TimeoutSeconds = 20f;

        public static bool Finished { get; private set; }
        public static bool Passed { get; private set; }
        public static string Report { get; private set; } = "Checking GPU support...";

        int failures;
        uint[] uintData;
        Vector4[] vectorData;
        bool readbackOk;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Launch()
        {
            Finished = Passed = false;
            Report = "Checking GPU support...";
            var go = new GameObject("GPU compute check");
            DontDestroyOnLoad(go);
            go.AddComponent<ComputeCheck>();
        }

        IEnumerator Start()
        {
            Report = $"{SystemInfo.graphicsDeviceType} | {SystemInfo.graphicsDeviceName}\n" +
                     $"Max buffer {SystemInfo.maxGraphicsBufferSize / (1024 * 1024)} MB, " +
                     $"max buffers per kernel {SystemInfo.maxComputeBufferInputsCompute}, " +
                     $"max workgroup {SystemInfo.maxComputeWorkGroupSize}";

            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
            {
                Record("Compute shaders and async readback available", false);
                Finish();
                yield break;
            }

            var shader = Resources.Load<ComputeShader>("ComputeCheck");
            if (shader == null)
            {
                Record("Compute shader included in build", false);
                Finish();
                yield break;
            }

            using var indices = new ComputeBuffer(Cells, sizeof(uint));
            using var fieldA = new ComputeBuffer(Cells, 16);
            using var fieldB = new ComputeBuffer(Cells, 16);

            // 1. Integer writes.
            int kernel = shader.FindKernel("FillIndex");
            shader.SetBuffer(kernel, "_IndexOut", indices);
            shader.Dispatch(kernel, Cells / 64, 1, 1);
            yield return ReadUints(indices);
            Record("Structured buffer writes", readbackOk && AllUints(i => (uint)(i * 3 + 1)));

            // 2. Repeated ping-pong passes, compared with the same calculation on the CPU.
            var expected = new Vector4[Cells];
            expected[Index(8, 8, 8)] = new Vector4(1000f, 20f, -5f, 1f);
            expected[Index(0, 0, 0)] = new Vector4(100f, 0f, 3f, 2f);
            fieldA.SetData(expected);
            kernel = shader.FindKernel("Blur3D");
            ComputeBuffer read = fieldA, write = fieldB;
            for (int step = 0; step < BlurSteps; step++)
            {
                shader.SetBuffer(kernel, "_FieldIn", read);
                shader.SetBuffer(kernel, "_FieldOut", write);
                shader.Dispatch(kernel, N / 4, N / 4, N / 4);
                (read, write) = (write, read);
                expected = BlurOnCpu(expected);
            }
            yield return ReadVectors(read);
            float worst = 0f;
            double total = 0;
            if (readbackOk)
            {
                for (int i = 0; i < Cells; i++)
                {
                    worst = Mathf.Max(worst, (vectorData[i] - expected[i]).magnitude);
                    total += vectorData[i].x;
                }
            }
            Record($"Ping-pong diffusion (max error {worst:E1}, total {total:F3} of 1100)",
                readbackOk && worst < 1e-3f && Math.Abs(total - 1100) < 0.05);

            // 3. Volume texture written by compute and read back by compute, as the slice views will need.
            var format = GraphicsFormat.R16G16B16A16_SFloat;
            bool textureOk = SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.LoadStore);
            if (textureOk)
            {
                var volume = new RenderTexture(N, N, 0, format)
                {
                    dimension = TextureDimension.Tex3D,
                    volumeDepth = N,
                    enableRandomWrite = true
                };
                volume.Create();
                kernel = shader.FindKernel("WriteTexture");
                shader.SetTexture(kernel, "_VolumeOut", volume);
                shader.Dispatch(kernel, N / 4, N / 4, N / 4);
                kernel = shader.FindKernel("ReadTexture");
                shader.SetTexture(kernel, "_VolumeIn", volume);
                shader.SetBuffer(kernel, "_IndexOut", indices);
                shader.Dispatch(kernel, N / 4, N / 4, N / 4);
                yield return ReadUints(indices);
                textureOk = readbackOk && AllUints(i => (uint)i);
                volume.Release();
                Destroy(volume);
            }
            Record("3D texture write and read", textureOk);
            Finish();
        }

        IEnumerator ReadUints(ComputeBuffer buffer)
        {
            var request = AsyncGPUReadback.Request(buffer);
            yield return Wait(request);
            readbackOk = request.done && !request.hasError;
            uintData = readbackOk ? request.GetData<uint>().ToArray() : null;
        }

        IEnumerator ReadVectors(ComputeBuffer buffer)
        {
            var request = AsyncGPUReadback.Request(buffer);
            yield return Wait(request);
            readbackOk = request.done && !request.hasError;
            vectorData = readbackOk ? request.GetData<Vector4>().ToArray() : null;
        }

        static IEnumerator Wait(AsyncGPUReadbackRequest request)
        {
            // Long frames count as short ones: a computer that slept or a hidden tab isn't a failed check.
            for (float waited = 0; !request.done && waited < TimeoutSeconds; waited += Mathf.Min(Time.unscaledDeltaTime, 0.1f)) yield return null;
        }

        bool AllUints(Func<int, uint> expected)
        {
            for (int i = 0; i < Cells; i++)
                if (uintData[i] != expected(i)) return false;
            return true;
        }

        static int Index(int x, int y, int z)
        {
            x = Mathf.Clamp(x, 0, N - 1);
            y = Mathf.Clamp(y, 0, N - 1);
            z = Mathf.Clamp(z, 0, N - 1);
            return x + N * (y + N * z);
        }

        static Vector4[] BlurOnCpu(Vector4[] source)
        {
            var result = new Vector4[Cells];
            for (int z = 0; z < N; z++)
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                Vector4 centre = source[Index(x, y, z)];
                Vector4 sum = source[Index(x + 1, y, z)] + source[Index(x - 1, y, z)]
                            + source[Index(x, y + 1, z)] + source[Index(x, y - 1, z)]
                            + source[Index(x, y, z + 1)] + source[Index(x, y, z - 1)];
                result[Index(x, y, z)] = centre + 0.1f * (sum - 6f * centre);
            }
            return result;
        }

        void Record(string name, bool ok)
        {
            if (!ok) failures++;
            Report += $"\n{(ok ? "PASS" : "FAIL")}  {name}";
        }

        void Finish()
        {
            Passed = failures == 0;
            Finished = true;
            Report = (Passed ? "GPU check passed" : "GPU check failed: this browser or device can't run the simulation")
                     + "\n" + Report;
            Debug.Log("[ComputeCheck] " + Report);
        }

        void OnGUI()
        {
            // Success only goes to the browser console. A failure has to be visible, because nothing will simulate.
            if (!Finished || Passed) return;
            float scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUI.Box(new Rect(12, 12, 560, 150), GUIContent.none);
            GUI.Label(new Rect(24, 20, 540, 140), Report);
        }
    }
}
