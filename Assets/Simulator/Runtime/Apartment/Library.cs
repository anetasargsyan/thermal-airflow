using System;
using System.Collections.Generic;
using System.Linq;

namespace ThermalAirflow
{
    /// <summary>Conductivity in W/mK, density in kg/m³, specific heat in J/kgK.</summary>
    public sealed class ThermalMaterial
    {
        public readonly string Name;
        public readonly float Conductivity, Density, SpecificHeat;

        public ThermalMaterial(string name, float conductivity, float density, float specificHeat)
        {
            Name = name;
            Conductivity = conductivity;
            Density = density;
            SpecificHeat = specificHeat;
        }
    }

    public readonly struct WallLayer
    {
        public readonly ThermalMaterial Material;
        public readonly float Thickness;

        public WallLayer(ThermalMaterial material, float millimetres)
        {
            Material = material;
            Thickness = millimetres / 1000f;
        }

        public float Resistance => Thickness / Material.Conductivity;
    }

    public enum WallLook { Brick, Drywall }

    public sealed class WallType
    {
        /// <summary>Standard surface resistances in m²K/W. They stand for the thin air layers at each face.</summary>
        public const float InsideSurface = 0.13f, OutsideSurface = 0.04f;

        public readonly string Id, Name;
        public readonly bool Inner;
        public readonly WallLook Look;
        /// <summary>From outside to inside.</summary>
        public readonly WallLayer[] Layers;
        public readonly float Thickness;
        /// <summary>Surface resistance on the room side and the far side, in m²K/W.</summary>
        public readonly float NearSurface, FarSurface;
        /// <summary>m²K/W without surface resistances, for a solver that models the surface air itself.</summary>
        public readonly float LayerResistance;
        /// <summary>W/m²K including both surface resistances. Never combine with a separate surface model.</summary>
        public readonly float UValue;

        public WallType(string id, string name, bool inner, WallLook look, params WallLayer[] layers)
            : this(id, name, inner, look, InsideSurface, inner ? InsideSurface : OutsideSurface, layers) { }

        /// <summary>A floor or ceiling, with the same surface resistance on both sides.</summary>
        public static WallType Slab(string id, string name, float surface, params WallLayer[] layers) =>
            new(id, name, true, WallLook.Drywall, surface, surface, layers);

        WallType(string id, string name, bool inner, WallLook look, float nearSurface, float farSurface, WallLayer[] layers)
        {
            NearSurface = nearSurface;
            FarSurface = farSurface;
            Id = id;
            Name = name;
            Inner = inner;
            Look = look;
            Layers = layers;
            Thickness = layers.Sum(l => l.Thickness);
            LayerResistance = layers.Sum(l => l.Resistance);
            UValue = 1f / (LayerResistance + NearSurface + FarSurface);
        }
    }

    public enum OpeningKind { Window, Door, Gap }

    public enum OpeningState { Closed, Tilted, Open }

    public sealed class OpeningType
    {
        public readonly string Id, Name;
        public readonly OpeningKind Kind;
        public readonly float Width, Height, Sill, UValue;
        public readonly int Sashes;
        public readonly bool CanTilt;

        public OpeningType(string id, string name, OpeningKind kind, float width, float height, float sill,
            float uValue, int sashes = 1, bool canTilt = false)
        {
            Id = id;
            Name = name;
            Kind = kind;
            Width = width;
            Height = height;
            Sill = sill;
            UValue = uValue;
            Sashes = sashes;
            CanTilt = canTilt;
        }
    }

    /// <summary>The starter library from the apartment plan. Ids are saved in scenarios, so never rename them.</summary>
    public static class Library
    {
        public static readonly ThermalMaterial Brick = new("Brick", 0.77f, 1700, 800);
        public static readonly ThermalMaterial Concrete = new("Reinforced concrete", 2.5f, 2400, 840);
        public static readonly ThermalMaterial AeratedBlock = new("Aerated block", 0.18f, 600, 1000);
        public static readonly ThermalMaterial Polystyrene = new("Polystyrene (EPS)", 0.035f, 25, 1400);
        public static readonly ThermalMaterial MineralWool = new("Mineral wool", 0.035f, 30, 1000);
        public static readonly ThermalMaterial Plaster = new("Plaster", 0.57f, 1300, 1000);
        public static readonly ThermalMaterial Render = new("Render", 0.50f, 1300, 1000);
        public static readonly ThermalMaterial Plasterboard = new("Plasterboard", 0.16f, 950, 840);

        public static readonly IReadOnlyList<WallType> Walls = new[]
        {
            new WallType("E1", "Brick, not insulated", false, WallLook.Brick,
                new(Render, 20), new(Brick, 250), new(Plaster, 15)),
            new WallType("E2", "Brick, insulated", false, WallLook.Brick,
                new(Render, 10), new(Polystyrene, 100), new(Brick, 250), new(Plaster, 15)),
            new WallType("E3", "Concrete, not insulated", false, WallLook.Drywall,
                new(Render, 20), new(Concrete, 200), new(Plaster, 15)),
            new WallType("E4", "Concrete, insulated", false, WallLook.Drywall,
                new(Render, 10), new(Polystyrene, 100), new(Concrete, 200), new(Plaster, 15)),
            new WallType("E5", "Aerated block", false, WallLook.Drywall,
                new(Render, 20), new(AeratedBlock, 300), new(Plaster, 15)),
            new WallType("I1", "Inner brick wall", true, WallLook.Brick,
                new(Plaster, 15), new(Brick, 120), new(Plaster, 15)),
            new WallType("I2", "Inner stud wall, insulated", true, WallLook.Drywall,
                new(Plasterboard, 12.5f), new(MineralWool, 75), new(Plasterboard, 12.5f))
        };

        /// <summary>
        /// Floors and ceilings, listed from the far side to the room. Not in the apartment plan: these are common
        /// build-ups chosen as placeholders. Heat flowing down meets more surface resistance than heat flowing up.
        /// </summary>
        public static readonly IReadOnlyList<WallType> Slabs = new[]
        {
            WallType.Slab("F1", "Concrete floor, not insulated", 0.17f,
                new(Concrete, 200), new(Render, 50)),
            WallType.Slab("F2", "Concrete floor, insulated", 0.17f,
                new(Concrete, 200), new(Polystyrene, 50), new(Render, 50)),
            WallType.Slab("C1", "Concrete ceiling, not insulated", 0.10f,
                new(Render, 50), new(Concrete, 200), new(Plaster, 15)),
            WallType.Slab("C2", "Concrete ceiling, insulated", 0.10f,
                new(Polystyrene, 150), new(Concrete, 200), new(Plaster, 15))
        };

        public const string Gap = "No_Wall";

        public static WallType Slab(string id) =>
            Slabs.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException($"Unknown floor or ceiling type '{id}'");

        /// <summary>Ids match the model file names.</summary>
        public static readonly IReadOnlyList<OpeningType> Openings = new[]
        {
            new OpeningType("Window_Euro_PVC_One_Sash", "Euro PVC, one sash", OpeningKind.Window, 0.9f, 1.4f, 0.9f, 1.7f, 1, true),
            new OpeningType("Window_Euro_PVC_Two_Sash", "Euro PVC, two sashes", OpeningKind.Window, 1.5f, 1.4f, 0.9f, 1.7f, 2, true),
            new OpeningType("Window_Euro_PVC_Triple", "Euro PVC, triple glazed", OpeningKind.Window, 0.9f, 1.4f, 0.9f, 1.3f, 1, true),
            new OpeningType("Window_Wood_Old", "Wooden, old", OpeningKind.Window, 1.2f, 1.4f, 0.9f, 4.8f),
            new OpeningType("Window_Wood_Newer", "Wooden, newer", OpeningKind.Window, 1.2f, 1.4f, 0.9f, 2.7f),
            new OpeningType("Door_Balcony_PVC", "Balcony door, PVC, glazed", OpeningKind.Door, 0.9f, 2.3f, 0f, 1.7f),
            new OpeningType("Door_Interior_White", "Inner door, wood", OpeningKind.Door, 0.8f, 2.05f, 0f, 2f),
            new OpeningType("Door_Entrance_Solid", "Entrance door, solid", OpeningKind.Door, 0.9f, 2.05f, 0f, 2f),
            // Nothing at all, so it has no model and is always open.
            new OpeningType(Gap, "Open, no wall", OpeningKind.Gap, 1f, 10f, 0f, 0f)
        };

        public static WallType Wall(string id) =>
            Walls.FirstOrDefault(w => w.Id == id) ?? throw new ArgumentException($"Unknown wall type '{id}'");

        public static OpeningType Opening(string id) =>
            Openings.FirstOrDefault(o => o.Id == id) ?? throw new ArgumentException($"Unknown window or door type '{id}'");
    }
}
