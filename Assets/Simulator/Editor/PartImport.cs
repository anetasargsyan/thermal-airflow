using System.IO;
using UnityEditor;
using UnityEngine;

namespace ThermalAirflow.EditorTools
{
    /// <summary>Import rules for the apartment part models and their tiling textures.</summary>
    sealed class PartImport : AssetPostprocessor
    {
        const string Root = "Assets/Simulator/Parts/";

        public override uint GetVersion() => 2;

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Root)) return;
            var importer = (ModelImporter)assetImporter;
            importer.bakeAxisConversion = true;
            importer.importAnimation = false;
            // Windows and doors are fitted to other sizes while the app runs.
            importer.isReadable = true;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importCameras = importer.importLights = false;
        }

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root)) return;
            var importer = (TextureImporter)assetImporter;
            if (Path.GetFileNameWithoutExtension(assetPath).EndsWith("_Normal"))
                importer.textureType = TextureImporterType.NormalMap;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.anisoLevel = 8;
        }

        [MenuItem("Thermal Airflow/Log Part Models")]
        public static void LogParts()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Root + "Models" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                Bounds? bounds = null;
                var text = new System.Text.StringBuilder();
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    text.Append($"\n    {t.name} pos {t.localPosition:F3} rot {t.localEulerAngles:F1} scale {t.localScale:F2}");
                    if (!t.TryGetComponent(out MeshRenderer r)) continue;
                    if (bounds is { } b) { b.Encapsulate(r.bounds); bounds = b; } else bounds = r.bounds;
                    foreach (Material m in r.sharedMaterials)
                        text.Append($" [{m.name} {m.shader.name} {(m.HasColor("_BaseColor") ? m.GetColor("_BaseColor").ToString("F2") : "")} queue {m.renderQueue}]");
                }
                Debug.Log($"[Part] {Path.GetFileNameWithoutExtension(path)} min {bounds?.min:F3} max {bounds?.max:F3}{text}\n[/Part]");
                Object.DestroyImmediate(root);
            }
        }
    }
}
