using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Links library ids to the imported models and the tiling wall materials.</summary>
    public sealed class PartsCatalog : ScriptableObject
    {
        [Serializable]
        public struct Part
        {
            public string id;
            public GameObject model;
        }

        public List<Part> parts = new();
        public Material brick, drywall, floor, ceiling;

        public GameObject Model(string id) =>
            parts.FirstOrDefault(p => p.id == id).model ?? throw new ArgumentException($"No model for '{id}'");

        public Material For(WallLook look) => look == WallLook.Brick ? brick : drywall;
    }
}
