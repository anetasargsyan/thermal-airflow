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
