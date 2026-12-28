using System;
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
            EditorBuildSettings.scenes = Scenes.Select(s => new EditorBuildSettingsScene(s, true)).ToArray();
            AssetDatabase.SaveAssets();
        }

        /// <summary>Uncompressed, so any static localhost server can serve it.</summary>
        [MenuItem("Thermal Airflow/Build Web (local test)")]
        public static void BuildLocal()
        {
            Build(Scenes, Output);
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

        static void Build(string[] scenes, string output)
        {
            Configure();
            var compression = PlayerSettings.WebGL.compressionFormat;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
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
            }
            finally
            {
                PlayerSettings.WebGL.compressionFormat = compression;
                AssetDatabase.SaveAssets();
            }
        }
    }
}
