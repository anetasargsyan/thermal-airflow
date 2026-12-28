using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Saves and opens scenario files on the user's computer. Nothing is uploaded.</summary>
    public static class BrowserFiles
    {
        const int MostBytes = 20_000_000;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void ThermalAirflowSaveFile(string name, string text);
        [DllImport("__Internal")] static extern void ThermalAirflowOpenFile(int mostBytes, Action<IntPtr> callback);

        [DllImport("__Internal")] static extern void ThermalAirflowShowGuide();
        public static void ShowGuide() => ThermalAirflowShowGuide();

        static Action<string> opened;

        [AOT.MonoPInvokeCallback(typeof(Action<IntPtr>))]
        static void Received(IntPtr text) => opened?.Invoke(Marshal.PtrToStringUTF8(text));

        public static void Save(string name, string text) => ThermalAirflowSaveFile(FileName(name), text);

        public static void Open(Action<string> done)
        {
            opened = done;
            ThermalAirflowOpenFile(MostBytes, Received);
        }
#elif UNITY_EDITOR
        public static void ShowGuide() => Application.OpenURL("file://" + Path.GetFullPath("README.md"));

        public static void Save(string name, string text)
        {
            string path = UnityEditor.EditorUtility.SaveFilePanel("Export scenario", "", FileName(name), "json");
            if (path != "") File.WriteAllText(path, text);
        }

        public static void Open(Action<string> done)
        {
            string path = UnityEditor.EditorUtility.OpenFilePanel("Import scenario", "", "json");
            if (path != "" && new FileInfo(path).Length <= MostBytes) done(File.ReadAllText(path));
        }
#else
        public static void ShowGuide() => throw new NotSupportedException();

        public static void Save(string name, string text) =>
            File.WriteAllText(Path.Combine(Application.persistentDataPath, FileName(name)), text);

        public static void Open(Action<string> done) => throw new NotSupportedException();
#endif

        public static string FileName(string name)
        {
            var clean = new System.Text.StringBuilder();
            foreach (char c in name.Trim()) clean.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-');
            return (clean.Length == 0 ? "scenario" : clean.ToString()) + ".json";
        }
    }
}
