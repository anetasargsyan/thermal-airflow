using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ThermalAirflow.EditorTools
{
    /// <summary>Creates the parts catalog and connects the Main scene. Safe to run again after changing parts.</summary>
    public static class SceneSetup
    {
        const string Parts = "Assets/Simulator/Parts/";

        [MenuItem("Thermal Airflow/Rebuild Parts Catalog")]
        public static void Run()
        {
            var catalog = LoadOrCreate(Parts + "PartsCatalog.asset", ScriptableObject.CreateInstance<PartsCatalog>);
            catalog.parts = Directory.GetFiles(Parts + "Models", "*.fbx").OrderBy(f => f, System.StringComparer.Ordinal)
                .Select(f => new PartsCatalog.Part
                {
                    id = Path.GetFileNameWithoutExtension(f),
                    model = AssetDatabase.LoadAssetAtPath<GameObject>(f)
                }).ToList();
            catalog.brick = Textured("Brick");
            catalog.drywall = Textured("Drywall");
            catalog.floor = Plain("Floor", new Color(0.62f, 0.60f, 0.56f));
            catalog.ceiling = Plain("Ceiling", new Color(0.9f, 0.9f, 0.88f));
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/Main.unity");
            var app = Object.FindFirstObjectByType<SimulatorApp>();
            if (app == null) app = new GameObject("Simulator").AddComponent<SimulatorApp>();
            app.GetComponent<ApartmentView>().catalog = catalog;
            if (!app.TryGetComponent(out GridSliceView slice)) slice = app.gameObject.AddComponent<GridSliceView>();
            slice.shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Simulator/Shaders/GridSlice.shader");
            slice.volumeShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Simulator/Shaders/GridVolume.shader");
            ComputeShader Compute(string name) =>
                AssetDatabase.LoadAssetAtPath<ComputeShader>($"Assets/Simulator/Shaders/{name}.compute");
            app.shaders = new SimulationShaders
            {
                airflow = Compute("Airflow"), temperature = Compute("Temperature"), walls = Compute("Walls"), devices = Compute("Devices"), measure = Compute("Measure")
            };
            if (!app.TryGetComponent(out FlowView flow)) flow = app.gameObject.AddComponent<FlowView>();
            flow.arrowShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Simulator/Shaders/Arrows.shader");
            flow.tracerShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Simulator/Shaders/Tracers.shader");
            flow.tracerCompute = Compute("Tracers");
            var panelSettings = LoadOrCreate("Assets/Simulator/UI/PanelSettings.asset", ScriptableObject.CreateInstance<PanelSettings>);
            panelSettings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/Simulator/UI/Theme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1440, 860);
            panelSettings.match = 1;
            EditorUtility.SetDirty(panelSettings);
            if (!app.TryGetComponent(out UIDocument document)) document = app.gameObject.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            if (!app.TryGetComponent(out SimulatorPanels panels)) panels = app.gameObject.AddComponent<SimulatorPanels>();
            panels.highlight = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Simulator/Shaders/Highlight.shader");
            panels.style = AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/Simulator/UI/Simulator.uss");
            Camera camera = Camera.main;
            app.orbitCamera = camera.TryGetComponent(out OrbitCamera orbit) ? orbit : camera.gameObject.AddComponent<OrbitCamera>();
            Light(camera);
            Quality();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>Soft, neutral light, so strong colour is left for the temperature view.</summary>
        static void Light(Camera camera)
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.80f, 0.83f, 0.85f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.72f, 0.74f, 0.77f);
            RenderSettings.ambientEquatorColor = new Color(0.60f, 0.61f, 0.62f);
            RenderSettings.ambientGroundColor = new Color(0.45f, 0.44f, 0.42f);
            Light sun = Object.FindFirstObjectByType<Light>();
            sun.color = new Color(1f, 0.98f, 0.95f);
            sun.intensity = 1.8f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.6f;
        }

        static void Quality()
        {
            // URP is designed for linear colour. Gamma makes the matt materials far too dark.
            PlayerSettings.colorSpace = ColorSpace.Linear;
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline;
            pipeline.msaaSampleCount = 4;
            pipeline.shadowDistance = 40;
            var serialized = new SerializedObject(pipeline);
            serialized.FindProperty("m_SoftShadowsSupported").boolValue = true;
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(pipeline);
            AssetDatabase.SaveAssets();
        }

        public static void RunAndPreview()
        {
            Run();
            Preview();
        }

        static T LoadOrCreate<T>(string path, System.Func<T> create) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;
            asset = create();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        static Material Plain(string name, Color colour)
        {
            Material material = LoadOrCreate(Parts + $"Materials/{name}.mat",
                () => new Material(Shader.Find("Universal Render Pipeline/Lit")));
            material.SetColor("_BaseColor", colour);
            material.SetFloat("_Smoothness", 0.1f);
            EditorUtility.SetDirty(material);
            return material;
        }

        static Material Textured(string name)
        {
            Material material = Plain(name, Color.white);
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Parts + $"Textures/{name}_Color.png"));
            material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Parts + $"Textures/{name}_Normal.png"));
            material.EnableKeyword("_NORMALMAP");
            return material;
        }

        /// <summary>Renders the sample apartment to Logs/preview.png, for checking a change without a Web build.</summary>
        [MenuItem("Thermal Airflow/Render Preview")]
        public static void Preview()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Main.unity");
            var app = Object.FindFirstObjectByType<SimulatorApp>();
            Apartment sample = SampleApartment.Create();
            sample.rooms[0].sides[0].pieces[1].state = OpeningState.Tilted;
            sample.rooms[0].sides[1].pieces[1].state = OpeningState.Open;
            sample.rooms[0].sides[2].pieces[1].state = OpeningState.Open;
            app.Load(sample);
            var target = new RenderTexture(1600, 1000, 24) { antiAliasing = 4 };
            Camera camera = Camera.main;
            camera.targetTexture = target;
            app.GetComponent<GridSliceView>().Draw();
            camera.Render(); // The first frame in batch mode can draw materials before their textures are ready.
            void Shoot(string file)
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                File.WriteAllBytes(file, image.EncodeToPNG());
            }
            Shoot("Logs/preview.png");
            app.Simulate(20);
            app.GetComponent<GridSliceView>().Draw();
            Shoot("Logs/preview-grid.png");
            var view = app.GetComponent<GridSliceView>();
            view.shape = GridShape.All;
            foreach (SliceMode mode in new[] { SliceMode.Temperature, SliceMode.Speed })
            {
                view.mode = mode;
                view.Draw();
                Shoot($"Logs/preview-voxels-{mode}.png");
            }
            view.mode = SliceMode.Temperature;
            view.hideDegrees = 1.5f;
            view.Draw();
            Shoot("Logs/preview-voxels-standing-out.png");
            view.shape = GridShape.Slice;
            view.mode = SliceMode.Speed;
            view.direction = SliceDirection.AcrossX;
            var flowView = app.GetComponent<FlowView>();
            flowView.arrows = true;
            view.Draw();
            flowView.Draw();
            Shoot("Logs/preview-flow.png");
            view.shape = GridShape.Hidden;
            camera.transform.SetPositionAndRotation(new Vector3(5.2f, 1.6f, 0.6f), Quaternion.Euler(3, -48, 0));
            Shoot("Logs/preview-inside.png");
            camera.targetTexture = null;
        }
    }
}
