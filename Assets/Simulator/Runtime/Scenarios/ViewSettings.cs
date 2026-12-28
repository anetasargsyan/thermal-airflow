using System;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>How the simulation is looked at: display, camera and speed. Saved together with the apartment.</summary>
    [Serializable]
    public sealed class ViewSettings
    {
        /// <summary>False in files made before views were saved.</summary>
        public bool known;
        public GridShape shape;
        public SliceDirection direction;
        public SliceMode mode;
        public float height, x, z, opacity, cubeSize, hideDegrees, hideSpeed;
        public bool arrows, tracers;
        public float speed;
        public Vector3 cameraTarget;
        public float cameraDistance, cameraYaw, cameraPitch;

        public static ViewSettings From(GridSliceView view, FlowView flow, OrbitCamera camera, float speed) => new()
        {
            known = true, shape = view.shape, direction = view.direction, mode = view.mode, height = view.height, x = view.x, z = view.z,
            opacity = view.opacity, cubeSize = view.cubeSize, hideDegrees = view.hideDegrees, hideSpeed = view.hideSpeed,
            arrows = flow.arrows, tracers = flow.tracers, speed = speed,
            cameraTarget = camera.target, cameraDistance = camera.distance, cameraYaw = camera.yaw, cameraPitch = camera.pitch
        };

        /// <summary>Files come from outside. A strange view is corrected instead of refused, because it can't do harm.</summary>
        public void Correct()
        {
            static float Within(float value, float low, float high, float otherwise) => float.IsNaN(value) ? otherwise : Mathf.Clamp(value, low, high);
            if (!Enum.IsDefined(typeof(GridShape), shape)) shape = GridShape.Slice;
            if (!Enum.IsDefined(typeof(SliceDirection), direction)) direction = SliceDirection.Horizontal;
            if (!Enum.IsDefined(typeof(SliceMode), mode)) mode = SliceMode.Temperature;
            height = Within(height, -100, 100, 1.1f);
            x = Within(x, -100, 100, 1);
            z = Within(z, -100, 100, 1);
            opacity = Within(opacity, 0.02f, 0.95f, 0.7f);
            cubeSize = Within(cubeSize, 0.1f, 1, 0.35f);
            hideDegrees = Within(hideDegrees, 0, 5, 0);
            hideSpeed = Within(hideSpeed, 0, 1, 0);
            speed = Within(speed, 1, 20, 1);
            for (int i = 0; i < 3; i++) cameraTarget[i] = Within(cameraTarget[i], -200, 200, 0);
            cameraDistance = Within(cameraDistance, 1, 80, 14);
            cameraYaw = Within(cameraYaw, -36000, 36000, 25);
            cameraPitch = Within(cameraPitch, 5, 89, 52);
        }

        public void Apply(GridSliceView view, FlowView flow, OrbitCamera camera)
        {
            (view.shape, view.direction, view.mode) = (shape, direction, mode);
            (view.height, view.x, view.z) = (height, x, z);
            (view.opacity, view.cubeSize, view.hideDegrees, view.hideSpeed) = (opacity, cubeSize, hideDegrees, hideSpeed);
            (flow.arrows, flow.tracers) = (arrows, tracers);
            (camera.target, camera.distance, camera.yaw, camera.pitch) = (cameraTarget, cameraDistance, cameraYaw, cameraPitch);
        }
    }
}
