using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Named scenarios kept in this browser. Clearing the site's data deletes them, so exporting is the backup.</summary>
    public sealed class ScenarioStore
    {
        [Serializable]
        sealed class Index { public List<string> names = new(); }

        readonly string prefix;

        public ScenarioStore(string prefix = "ThermalAirflow") => this.prefix = prefix;

        string IndexKey => prefix + ".scenarios";
        string CurrentKey => prefix + ".current";
        string Key(string name) => prefix + ".scenario." + name;

        Index Load()
        {
            string json = PlayerPrefs.GetString(IndexKey, "");
            return json == "" ? new Index() : JsonUtility.FromJson<Index>(json);
        }

        public IReadOnlyList<string> Names => Load().names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        public void Save(string name, string json)
        {
            Index index = Load();
            if (!index.names.Contains(name)) index.names.Add(name);
            PlayerPrefs.SetString(Key(name), json);
            PlayerPrefs.SetString(IndexKey, JsonUtility.ToJson(index));
            PlayerPrefs.Save();
        }

        public string Read(string name) => PlayerPrefs.GetString(Key(name), "");

        /// <summary>
        /// Saves an apartment that is about to be replaced, so work is never lost. Returns the name it was saved under, or
        /// null if it is untouched or saved already. A different apartment with the same name is kept too.
        /// </summary>
        public string Keep(ScenarioFile file)
        {
            string json = JsonUtility.ToJson(file.apartment), name = file.apartment.name;
            if (new[] { SampleApartment.Create(), SampleApartment.Empty() }.Any(a => JsonUtility.ToJson(a) == json)) return null;
            foreach (string saved in Names)
            {
                try { if (JsonUtility.ToJson(ScenarioFile.Read(Read(saved)).apartment) == json) return null; }
                catch (LayoutException) { }
            }
            string free = name;
            for (int number = 2; Names.Contains(free); number++) free = $"{name} ({number})";
            Apartment copy = ScenarioFile.Copy(file.apartment);
            copy.name = free;
            Save(free, JsonUtility.ToJson(new ScenarioFile { apartment = copy, cellSize = file.cellSize, view = file.view }));
            return free;
        }

        public void Delete(string name)
        {
            Index index = Load();
            index.names.Remove(name);
            PlayerPrefs.DeleteKey(Key(name));
            PlayerPrefs.SetString(IndexKey, JsonUtility.ToJson(index));
            PlayerPrefs.Save();
        }

        /// <summary>What was open last, so a reload carries on from there.</summary>
        public string Current
        {
            get => PlayerPrefs.GetString(CurrentKey, "");
            set
            {
                PlayerPrefs.SetString(CurrentKey, value);
                PlayerPrefs.Save();
            }
        }
    }
}
