using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Left drag orbits, right or middle drag pans, scroll zooms.</summary>
    [RequireComponent(typeof(Camera))]
    public sealed class OrbitCamera : MonoBehaviour
    {
        public Vector3 target;
        public float distance = 14f, yaw = 25f, pitch = 52f;

        Vector3 lastMouse;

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
            if (!pressed && Input.GetMouseButton(0))
            {
                yaw += delta.x * 0.3f;
                pitch = Mathf.Clamp(pitch - delta.y * 0.3f, 5f, 89f);
            }
            else if (!pressed && (Input.GetMouseButton(1) || Input.GetMouseButton(2)))
            {
                float metresPerPixel = 2f * distance * Mathf.Tan(GetComponent<Camera>().fieldOfView * Mathf.Deg2Rad / 2f) / Screen.height;
                target -= (transform.right * delta.x + transform.up * delta.y) * metresPerPixel;
            }
            distance = Mathf.Clamp(distance * Mathf.Exp(-Input.mouseScrollDelta.y * 0.08f), 1f, 80f);
            Apply();
        }

        void Apply()
        {
            transform.rotation = Quaternion.Euler(pitch, yaw, 0);
            transform.position = target - transform.forward * distance;
        }
    }
}
