# thermal-airflow

A browser-based 3D simulator of airflow and heat in an apartment, built with Unity 7 and WebGPU.
It is an approximate comparison tool, not an HVAC sizing tool.

## Build and run

- Unity **7000.0.0b1** with Web Build Support. Package versions are in `Packages/packages-lock.json`.
- In Unity, choose **Thermal Airflow > Build Web (local test)**. The output goes to `Builds/Web`.
- Serve it with `python3 -m http.server 8123 --directory Builds/Web` and open `http://localhost:8123` in a desktop browser with WebGPU.

At startup the app checks compute shaders, structured buffers, 3D textures and GPU readback against known values, and shows the result.

## Layout

- `Assets/Simulator`: the simulator
- `Assets/ThirdParty/FluidSim3D`: reference fluid shaders (MIT), for testing only
