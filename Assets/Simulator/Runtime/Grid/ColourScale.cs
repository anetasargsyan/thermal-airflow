using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Five colours at even distances. Shaders and the legend both use these. Values are linear, not sRGB.</summary>
    public static class ColourScale
    {
        /// <summary>Dark blue through teal to yellow, readable without telling red from green.</summary>
        static readonly Vector4[] Speed =
        {
            new(0.10f, 0.13f, 0.32f, 1), new(0.115f, 0.315f, 0.44f, 1), new(0.13f, 0.50f, 0.56f, 1),
            new(0.555f, 0.705f, 0.455f, 1), new(0.98f, 0.91f, 0.35f, 1)
        };

        static readonly Vector4[] Temperature =
        {
            new(0.13f, 0.27f, 0.62f, 1), new(0.55f, 0.76f, 0.90f, 1), new(0.96f, 0.95f, 0.90f, 1),
            new(0.96f, 0.62f, 0.38f, 1), new(0.66f, 0.09f, 0.13f, 1)
        };

        public static Vector4[] Stops(SliceMode mode) => mode == SliceMode.Speed ? Speed : Temperature;

        /// <summary>The colour on screen at a position from 0 to 1 along the scale.</summary>
        public static Color At(SliceMode mode, float t)
        {
            Vector4[] stops = Stops(mode);
            t = Mathf.Clamp01(t) * 4;
            int i = Mathf.Min((int)t, 3);
            return ((Color)Vector4.Lerp(stops[i], stops[i + 1], t - i)).gamma;
        }
    }
}
