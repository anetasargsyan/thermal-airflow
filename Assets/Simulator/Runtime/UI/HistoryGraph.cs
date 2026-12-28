using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ThermalAirflow
{
    /// <summary>Temperatures over simulated time, one line per series, with labelled axes.</summary>
    public sealed class HistoryGraph : VisualElement
    {
        public static readonly Color[] Colours =
        {
            new Color32(32, 84, 147, 255), new Color32(196, 88, 28, 255), new Color32(38, 128, 96, 255), new Color32(132, 72, 160, 255),
            new Color32(150, 116, 20, 255), new Color32(184, 50, 92, 255), new Color32(70, 110, 180, 255), new Color32(90, 90, 90, 255)
        };

        readonly VisualElement area;
        readonly List<Label> labels = new();
        History history;
        float low, high;
        double end;

        public HistoryGraph()
        {
            AddToClassList("graph");
            area = this.Put(new VisualElement(), "graph-area");
            area.generateVisualContent += Paint;
            area.RegisterCallback<GeometryChangedEvent>(_ => { if (end > 0) Labels(); });
        }

        public static Color Colour(int series) => Colours[series % Colours.Length];

        public void Show(History source)
        {
            history = source;
            low = float.MaxValue;
            high = float.MinValue;
            end = 60;
            if (source != null)
            {
                foreach (float[] row in source.Values)
                    foreach (float value in row)
                    {
                        if (float.IsNaN(value)) continue;
                        low = Mathf.Min(low, value);
                        high = Mathf.Max(high, value);
                    }
                if (source.Times.Count > 0) end = System.Math.Max(60, source.Times[^1]);
            }
            if (low > high) (low, high) = (19, 21);
            low = Mathf.Floor(low - 0.2f);
            high = Mathf.Max(low + 2, Mathf.Ceil(high + 0.2f));
            Labels();
            area.MarkDirtyRepaint();
        }

        /// <summary>1, 2 or 5 times a power of ten, giving at most the wanted number of steps.</summary>
        public static float NiceStep(float span, int most)
        {
            float raw = span / most, power = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(raw)));
            foreach (float factor in new[] { 1f, 2f, 5f }) if (factor * power >= raw * 0.999f) return factor * power;
            return 10 * power;
        }

        /// <summary>Whole seconds, minutes or hours, so the labels stay readable.</summary>
        static double TimeStep(double span)
        {
            foreach (double step in new double[] { 10, 30, 60, 120, 300, 600, 1800, 3600, 7200, 14400 }) if (span / step <= 7) return step;
            return 86400;
        }

        public static string Clock(double seconds)
        {
            var time = System.TimeSpan.FromSeconds(System.Math.Round(seconds));
            return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
        }

        void Labels()
        {
            int used = 0;
            Label Next()
            {
                if (used == labels.Count) labels.Add(this.Text("", "axis"));
                labels[used].Show(true);
                return labels[used++];
            }
            Rect r = area.layout;
            if (float.IsNaN(r.width)) return;
            float step = NiceStep(high - low, 4);
            for (float t = Mathf.Ceil(low / step) * step; t <= high + 1e-3f; t += step)
            {
                Label label = Next();
                label.text = $"{t:0.#} °C";
                label.style.left = -44;
                label.style.top = Y(t, r.height) - 7;
            }
            double every = TimeStep(end);
            for (double t = 0; t <= end; t += every)
            {
                Label label = Next();
                label.text = Clock(t);
                label.style.left = (float)(t / end) * r.width - 8;
                label.style.top = r.height + 3;
            }
            for (int i = used; i < labels.Count; i++) labels[i].Show(false);
        }

        float Y(float value, float height) => (1 - (value - low) / (high - low)) * height;

        void Paint(MeshGenerationContext context)
        {
            Rect r = area.contentRect;
            Painter2D painter = context.painter2D;
            painter.lineWidth = 1;
            painter.strokeColor = new Color(0, 0, 0, 0.12f);
            float step = NiceStep(high - low, 4);
            for (float t = Mathf.Ceil(low / step) * step; t <= high + 1e-3f; t += step)
            {
                painter.BeginPath();
                painter.MoveTo(new Vector2(0, Y(t, r.height)));
                painter.LineTo(new Vector2(r.width, Y(t, r.height)));
                painter.Stroke();
            }
            if (history == null || history.Values.Count < 2) return;
            painter.lineWidth = 2;
            for (int series = 0; series < history.Values[0].Length; series++)
            {
                painter.strokeColor = Colour(series);
                painter.BeginPath();
                bool drawing = false;
                for (int i = 0; i < history.Values.Count; i++)
                {
                    float value = history.Values[i][series];
                    if (float.IsNaN(value)) { drawing = false; continue; }
                    var point = new Vector2((float)(history.Times[i] / end) * r.width, Y(value, r.height));
                    if (drawing) painter.LineTo(point);
                    else painter.MoveTo(point);
                    drawing = true;
                }
                painter.Stroke();
            }
        }
    }
}
