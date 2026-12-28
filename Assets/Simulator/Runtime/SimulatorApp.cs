using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Entry point in the Main scene.</summary>
    [RequireComponent(typeof(ApartmentView))]
    public sealed class SimulatorApp : MonoBehaviour
    {
        public OrbitCamera orbitCamera;

        void Start() => Load(SampleApartment.Create());

        public void Load(Apartment apartment)
        {
            var view = GetComponent<ApartmentView>();
            view.Show(apartment);
            Renderer[] renderers = view.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            orbitCamera.Frame(bounds);
            Debug.Log($"[Simulator] {apartment.name}: " + string.Join(", ",
                view.Layout.Select(r => $"{r.Source.name} {r.FloorArea:F1} m²")));
        }
    }
}
