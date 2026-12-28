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
  - `Parts`: wall, window, door and device models, textures and materials
  - `Runtime/Apartment`: the wall and opening library, and the room calculations
  - `Runtime/Grid`: turns rooms into voxels and draws them, as a slice or all at once
  - `Runtime/Solver` and `Shaders`: airflow, temperature, walls and devices, all computed on the GPU
  - `Tests`: run them in Unity's Test Runner, in Edit Mode
- `Assets/ThirdParty/FluidSim3D`: reference fluid shaders (MIT), for testing only

## What is simulated

Each step runs in this order: devices, heat carried by air, walls, then airflow with warm air rising.

- **Air** moves on a staggered grid and keeps its volume. Turbulence smaller than a cell is estimated (Smagorinsky).
- **Heat** flows through cell faces, so the energy that leaves one cell enters the next.
- **Walls, floors and ceilings** store heat in layers and lose it to outdoors, neighbours or an unheated space.
- **Air conditioners** take in as much air as they blow out. Their heat is limited by their capacity and thermostat.
- **Radiators and heaters** warm the air around them. Radiator output follows its water temperature (EN 442).

Not simulated: sunlight, humidity, heat radiated between surfaces, defrost cycles and wind. Leaks and tilted windows
change the heat in a room but not its airflow. Floor and ceiling types are placeholders until they are known.

Units are metres, seconds, °C and watts. Fan and AC flow is in m³/h.

## Changing the models

Replace the FBX or texture files in `Assets/Simulator/Parts`, then choose **Thermal Airflow > Rebuild Parts Catalog**.
Model file names are the library ids that saved apartments use, so keep them. **Thermal Airflow > Render Preview** writes
pictures to `Logs/preview.png` and `Logs/preview-inside.png` without a Web build.
