using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using ThermalAirflow.ReferenceTest;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow.EditorTools
{
    /// <summary>Menu and command-line entry points for the WebGPU build.</summary>
    public static class WebBuild
    {
        const string Output = "Builds/Web";
        static readonly string[] Scenes = { "Assets/Scenes/Main.unity" };

        [MenuItem("Thermal Airflow/Apply Web Settings")]
        public static void Configure()
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
            // WebGPU only: WebGL 2 has no compute shaders, so falling back to it would load an app that can't simulate.
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.WebGPU });
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.template = "PROJECT:Simulator";
            // The page has its own loading bar. Unity puts its splash screen back if the licence doesn't allow this.
            PlayerSettings.SplashScreen.show = false;
            Debug.Log($"[WebBuild] Unity's splash screen is {(PlayerSettings.SplashScreen.show ? "on" : "off")}");
            EditorBuildSettings.scenes = Scenes.Select(s => new EditorBuildSettingsScene(s, true)).ToArray();
            AssetDatabase.SaveAssets();
        }

        /// <summary>Uncompressed, so any static localhost server can serve it.</summary>
        [MenuItem("Thermal Airflow/Build Web (local test)")]
        public static void BuildLocal()
        {
            Build(Scenes, Output);
        }

        /// <summary>
        /// For a website: compressed, optimised for size, and named after its contents so browsers can keep the files.
        /// The page unpacks the files itself, so any static host works, also one that can't send headers such as GitHub Pages.
        /// Takes much longer than a local build.
        /// </summary>
        [MenuItem("Thermal Airflow/Build Web (release)")]
        public static void BuildRelease()
        {
            const string output = "Builds/Release";
            // Old files have other names, so they would pile up.
            if (Directory.Exists(output)) Directory.Delete(output, true);
            var optimization = UnityEditor.WebGL.UserBuildSettings.codeOptimization;
            bool hashes = PlayerSettings.WebGL.nameFilesAsHashes, fallback = PlayerSettings.WebGL.decompressionFallback;
            UnityEditor.WebGL.UserBuildSettings.codeOptimization = UnityEditor.WebGL.WasmCodeOptimization.DiskSizeLTO;
            PlayerSettings.WebGL.nameFilesAsHashes = PlayerSettings.WebGL.decompressionFallback = true;
            try
            {
                Build(Scenes, output, WebGLCompressionFormat.Brotli);
                // Unity lets only the owner read compressed files, which a web server may not be. New files get normal rights.
                foreach (string file in Directory.GetFiles(output, "*.unityweb", SearchOption.AllDirectories))
                {
                    byte[] data = File.ReadAllBytes(file);
                    File.Delete(file);
                    File.WriteAllBytes(file, data);
                }
                // GitHub Pages would otherwise run the files through its page generator.
                File.WriteAllText(output + "/.nojekyll", "");
            }
            finally
            {
                UnityEditor.WebGL.UserBuildSettings.codeOptimization = optimization;
                PlayerSettings.WebGL.nameFilesAsHashes = hashes;
                PlayerSettings.WebGL.decompressionFallback = fallback;
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>Builds only the reference solver test, so its shaders never reach the simulator build.</summary>
        [MenuItem("Thermal Airflow/Build Reference Solver Test")]
        public static void BuildReferenceTest()
        {
            const string root = "Assets/ThirdParty/FluidSim3D/";
            const string scenePath = root + "Test/ReferenceSolverTest.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var test = new GameObject("Reference solver test").AddComponent<ReferenceSolverTest>();
            ComputeShader Load(string name) =>
                AssetDatabase.LoadAssetAtPath<ComputeShader>($"{root}Shaders/{name}.compute")
                ?? throw new BuildFailedException("Missing reference shader " + name);
            test.impulse = Load("ApplyImpulse");
            test.advect = Load("ApplyAdvection");
            test.buoyancy = Load("ApplyBuoyancy");
            test.vorticity = Load("ComputeVorticity");
            test.confinement = Load("ComputeConfinement");
            test.divergence = Load("ComputeDivergence");
            test.jacobi = Load("ComputeJacobi");
            test.projection = Load("ComputeProjection");
            test.obstacles = Load("ComputeObstacles");
            EditorSceneManager.SaveScene(scene, scenePath);
            Build(new[] { scenePath }, "Builds/ReferenceTest");
        }

        static void Build(string[] scenes, string output, WebGLCompressionFormat format = WebGLCompressionFormat.Disabled)
        {
            Configure();
            var compression = PlayerSettings.WebGL.compressionFormat;
            PlayerSettings.WebGL.compressionFormat = format;
            try
            {
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = output,
                    target = BuildTarget.WebGL,
                    targetGroup = BuildTargetGroup.WebGL,
                    options = BuildOptions.None
                });
                Debug.Log($"[WebBuild] {report.summary.result}, {report.summary.totalErrors} errors, " +
                          $"{report.summary.totalSize / (1024 * 1024)} MB, {report.summary.totalTime}");
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("Web build failed: " + report.summary.result);
                // The page shows it as its guide.
                File.Copy("README.md", output + "/README.md", true);
            }
            finally
            {
                PlayerSettings.WebGL.compressionFormat = compression;
                AssetDatabase.SaveAssets();
            }
        }
    }
}
