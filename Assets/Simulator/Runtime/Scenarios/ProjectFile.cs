using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Everything in one file: the open apartment and every scenario saved in this browser.</summary>
    [Serializable]
    public sealed class ProjectFile
    {
        public const string Format = "thermal-airflow-project";
        public const int Version = 1;
        const int MostCharacters = 20_000_000, MostScenarios = 100;

        public string format = Format;
        public int version = Version;
        public ScenarioFile current = new();
        public List<ScenarioFile> saved = new();

        [Serializable]
        sealed class Header
        {
            public string format = "";
            public int version;
        }

        public static bool IsProject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var header = new Header();
                JsonUtility.FromJsonOverwrite(json, header);
                return header.format == Format;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>Saved scenarios that can no longer be read are left out and named.</summary>
        public static string Write(ScenarioFile current, ScenarioStore store, out List<string> unreadable)
        {
            var project = new ProjectFile { current = current };
            unreadable = new List<string>();
            foreach (string name in store.Names)
            {
                try { project.saved.Add(ScenarioFile.Read(store.Read(name))); }
                catch (LayoutException) { unreadable.Add(name); }
            }
            return JsonUtility.ToJson(project, true);
        }

        /// <summary>Throws a <see cref="LayoutException"/> before anything is changed if any part can't be used.</summary>
        public static ProjectFile Read(string json)
        {
            if (json.Length > MostCharacters) throw new LayoutException("The file is too large to be a project.");
            ProjectFile project;
            try { project = JsonUtility.FromJson<ProjectFile>(json); }
            catch (ArgumentException) { throw new LayoutException("The file is damaged and can't be read."); }
            if (project.version > Version) throw new LayoutException("This project was made with a newer version of the app.");
            if (project.saved.Count > MostScenarios) throw new LayoutException("The project has too many scenarios.");
            project.current = ScenarioFile.Read(JsonUtility.ToJson(project.current));
            project.saved = project.saved.Select(s => ScenarioFile.Read(JsonUtility.ToJson(s))).ToList();
            return project;
        }

        /// <summary>Adds the saved scenarios to this browser. One that has the name of a different scenario here gets a new name.</summary>
        public void AddTo(ScenarioStore store)
        {
            foreach (ScenarioFile file in saved)
            {
                string wanted = file.apartment.name;
                for (int number = 2; store.Names.Contains(file.apartment.name) && !Same(store.Read(file.apartment.name), file); number++)
                    file.apartment.name = $"{wanted} ({number})";
                store.Save(file.apartment.name, JsonUtility.ToJson(file));
            }
        }

        static bool Same(string json, ScenarioFile file)
        {
            try { return JsonUtility.ToJson(ScenarioFile.Read(json)) == JsonUtility.ToJson(file); }
            catch (LayoutException) { return false; }
        }
    }
}
