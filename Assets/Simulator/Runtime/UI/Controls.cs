using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace ThermalAirflow
{
    /// <summary>Small building blocks for the panels.</summary>
    public static class Controls
    {
        public static T Put<T>(this VisualElement parent, T child, params string[] classes) where T : VisualElement
        {
            foreach (string name in classes) child.AddToClassList(name);
            parent.Add(child);
            return child;
        }

        /// <summary>Text lets clicks through, because labels in the view lie on top of the walls they describe.</summary>
        public static Label Text(this VisualElement parent, string text, params string[] classes) => parent.Put(new Label(text) { pickingMode = PickingMode.Ignore }, classes);

        /// <summary>A row of buttons of which one is chosen. Returns a function that marks another one.</summary>
        public static Action<int> Choice(this VisualElement parent, string[] names, int selected, Action<int> chosen)
        {
            VisualElement group = parent.Put(new VisualElement(), "group");
            void Mark(int index)
            {
                for (int i = 0; i < names.Length; i++) group[i].EnableInClassList("selected", i == index);
            }
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                group.Put(new Button(() => { Mark(index); chosen(index); }) { text = names[i], focusable = false }, "choice");
            }
            Mark(selected);
            return Mark;
        }

        /// <summary>A slider with its value written above it.</summary>
        public static VisualElement Number(this VisualElement parent, float low, float high, float step, float value,
            Func<float, string> describe, Action<float> changed)
        {
            var block = new VisualElement();
            Label label = block.Text(describe(value));
            var slider = new Slider(low, high) { value = value, focusable = false };
            slider.RegisterValueChangedCallback(e =>
            {
                float rounded = step > 0 ? UnityEngine.Mathf.Round(e.newValue / step) * step : e.newValue;
                label.text = describe(rounded);
                changed(rounded);
            });
            block.Add(slider);
            parent.Put(block);
            return block;
        }

        /// <summary>A number to type. The change arrives when the user leaves the field or presses Enter.</summary>
        public static FloatField Field(this VisualElement parent, string label, float value, Action<float> changed)
        {
            var field = new FloatField(label) { isDelayed = true, formatString = "0.###" };
            field.SetValueWithoutNotify((float)Math.Round(value, 3));
            field.RegisterValueChangedCallback(e => { if (!float.IsNaN(e.newValue)) changed(e.newValue); });
            return parent.Put(field, "field");
        }

        public static TextField TextInput(this VisualElement parent, string label, string value, Action<string> changed)
        {
            var field = new TextField(label) { isDelayed = true, maxLength = 40 };
            field.SetValueWithoutNotify(value);
            field.RegisterValueChangedCallback(e => changed(e.newValue));
            return parent.Put(field, "field");
        }

        public static DropdownField Pick(this VisualElement parent, string label, IEnumerable<string> names, int selected, Action<int> chosen)
        {
            var field = new DropdownField(label, names.ToList(), selected) { focusable = false };
            field.RegisterValueChangedCallback(_ => chosen(field.index));
            return parent.Put(field, "field");
        }

        public static Button Press(this VisualElement parent, string text, Action pressed) =>
            parent.Put(new Button(pressed) { text = text, focusable = false }, "wide");

        public static Toggle Switch(this VisualElement parent, string text, bool value, Action<bool> changed)
        {
            var toggle = new Toggle { text = text, value = value, focusable = false };
            toggle.RegisterValueChangedCallback(e => changed(e.newValue));
            return parent.Put(toggle, "toggle");
        }

        /// <summary>Centres a label on a place in the 3D view, or hides it when that is behind the camera.</summary>
        public static void PlaceAt(this Label label, IPanel panel, UnityEngine.Vector3 place, UnityEngine.Camera camera)
        {
            bool front = UnityEngine.Vector3.Dot(place - camera.transform.position, camera.transform.forward) > 0;
            label.style.visibility = front ? Visibility.Visible : Visibility.Hidden;
            if (!front) return;
            UnityEngine.Vector2 at = RuntimePanelUtils.CameraTransformWorldToPanel(panel, place, camera);
            label.style.left = at.x - label.layout.width / 2;
            label.style.top = at.y - label.layout.height / 2;
        }

        public static void Show(this VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
