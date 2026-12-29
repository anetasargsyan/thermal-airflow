using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Left drag orbits, right or middle drag pans, scroll zooms.</summary>
    [RequireComponent(typeof(Camera))]
    public sealed class OrbitCamera : MonoBehaviour
    {
        public Vector3 target;
        public float distance = 14f, yaw = 25f, pitch = 52f;

        /// <summary>Set by panels, so using a slider doesn't turn the view.</summary>
        [System.NonSerialized] public bool pointerOverPanel;

        Vector3 lastMouse;
        bool dragging;
        bool plan;
        Vector3 planTarget;
        float planSize;

        /// <summary>Looks straight down with north up. The 3D view stays as it was and comes back afterwards.</summary>
        public void SetPlan(bool on, Bounds bounds)
        {
            if (plan == on) return;
            plan = on;
            GetComponent<Camera>().orthographic = on;
            planTarget = bounds.center;
            planSize = Mathf.Max(bounds.size.z, bounds.size.x / GetComponent<Camera>().aspect, 7) * 0.8f;
            Apply();
        }

        public void Frame(Bounds bounds)
        {
            target = bounds.center;
            distance = bounds.size.magnitude * 0.9f;
            Apply();
        }

        void Update()
        {
            Vector3 delta = Input.mousePosition - lastMouse;
            lastMouse = Input.mousePosition;
            bool pressed = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
            if (pressed) dragging = !pointerOverPanel;
            if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2)) dragging = false;
            if (plan)
            {
                if (dragging && !pressed && !Input.GetMouseButton(0)) planTarget -= new Vector3(delta.x, 0, delta.y) * (2 * planSize / Screen.height);
                if (!pointerOverPanel) planSize = Mathf.Clamp(planSize * Mathf.Exp(-Input.mouseScrollDelta.y * 0.08f), 1.5f, 60f);
                Apply();
                return;
            }
            if (dragging && !pressed && Input.GetMouseButton(0))
            {
                yaw += delta.x * 0.3f;
                pitch = Mathf.Clamp(pitch - delta.y * 0.3f, 5f, 89f);
            }
            else if (dragging && !pressed && (Input.GetMouseButton(1) || Input.GetMouseButton(2)))
            {
                float metresPerPixel = 2f * distance * Mathf.Tan(GetComponent<Camera>().fieldOfView * Mathf.Deg2Rad / 2f) / Screen.height;
                target -= (transform.right * delta.x + transform.up * delta.y) * metresPerPixel;
            }
            if (!pointerOverPanel) distance = Mathf.Clamp(distance * Mathf.Exp(-Input.mouseScrollDelta.y * 0.08f), 1f, 80f);
            Apply();
        }

        void Apply()
        {
            if (plan)
            {
                transform.SetPositionAndRotation(new Vector3(planTarget.x, 30, planTarget.z), Quaternion.Euler(90, 0, 0));
                GetComponent<Camera>().orthographicSize = planSize;
                return;
            }
            transform.rotation = Quaternion.Euler(pitch, yaw, 0);
            transform.position = target - transform.forward * distance;
        }
    }
}
