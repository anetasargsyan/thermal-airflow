# Development

How to build, change and publish the simulator. The [README](README.md) is the guide for visitors, and the site shows the
same text behind its question mark: the build copies it. Keep it to headings, paragraphs, lists, bold text and links with
full addresses, because that is all the page can show. It leaves out pictures.

## Build and run

- Unity **7000.0.0b1** with Web Build Support. Package versions are in `Packages/packages-lock.json`.
- In Unity, choose **Thermal Airflow > Build Web (local test)**. The output goes to `Builds/Web`.
- Serve it with `python3 -m http.server 8123 --directory Builds/Web` and open `http://localhost:8123` in a desktop browser with WebGPU.

### Putting it on a website

Choose **Thermal Airflow > Build Web (release)**. It takes about 8 minutes the first time and writes `Builds/Release`.
The page unpacks the files itself, so any host for static files works, also one that can't send its own headers, and
the site can be in a subfolder.

The `gh-pages` branch holds the built site for GitHub Pages. Each version replaces its files.

- The site must use HTTPS. Browsers turn WebGPU off without it, except on this computer.
- The page may only contact its own address. A host that adds scripts of its own, such as visitor counts, will find them blocked.
- Upload the new files in `Build/` before `index.html`, so nobody gets a page whose files aren't there yet.
- Scenarios are saved per address. Export everything before moving the site to another one.

At startup the app checks compute shaders, structured buffers, 3D textures and GPU readback against known values, and shows the result.

## Layout

- `Assets/Simulator`: the simulator
  - `Parts`: wall, window, door and device models, textures and materials
  - `Runtime/Apartment`: the wall and opening library, and the room calculations
  - `Runtime/Grid`: turns rooms into voxels and draws them as slices or all at once, with arrows and tracers
  - `Runtime/Scenarios`: editing with undo, saving, files and comparisons
  - `Runtime/UI` and `UI`: the panels on screen and their style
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

## Editing and comparing

- **Edit**: click a room, wall, window or device and type its measurements. The overview shows each side's total length,
  and a selected side shows its pieces. Changes that don't fit are refused with a reason.
- **Plan** (`PlanTool.cs`, `ApartmentEditPlan.cs`) shows the rooms from above. Dragging there draws rooms and moves walls,
  windows, rooms and devices. Edges snap to other walls, and rooms that touch share one wall, owned by the longer side. A
  dragged wall changes only the rooms on both sides of it, unlike a typed length.
- **Add here** puts a window, door or device on the clicked wall, in the free spot nearest to the click
  (`ApartmentEdit.AddOpeningNear`, `AcPlaces.Hang`). A selected window, door or device can be dragged.
- **Heated floors** (`HeatedFloor.cs`) put their heat into the floor's lowest screed node in `Walls.compute`. A thermostat
  above the corners controls them, and they hold back when the surface gets near 29 °C. A floor of type F1 has no insulation, so
  more heat goes down than with F2. Rectangles are cut off where a wall moves over them.
- **Remove this wall** replaces the wall with an opening of kind `Gap`: full height, always open and without a model.
- A wall that gets longer takes the opposite wall and the rooms behind it along. A wider window takes its width from the
  wall beside it.
- What you have open, including the view and the speed, is kept in the browser and comes back on the next visit. The air
  itself starts again from the starting temperature.
- **Start new** opens an empty room. What was open is saved first, unless it is untouched or saved already. Opening or
  importing something else does the same.
- **Save** keeps a named scenario in this browser only. Clearing the site's data deletes it, so export a file as a backup.
  **Export everything** writes one file with the open apartment and every saved scenario. **Import file** opens both kinds
  and never overwrites a saved scenario. Files are JSON with a version number (`ScenarioFile.cs`, `ProjectFile.cs`).
  Nothing is uploaded.
- **AC position** (`AcPlaces.cs`) hangs the unit at every marked place. The verdict uses the average distance of the room
  averages from the unit's target, and calls places equal when they are within 0.1 °C.
- **Compare** runs several cases for the same simulated time with the same voxels. The AC sizes use one rating for both
  heating and cooling, until the makers' figures are known.

## Reading the results

- **Slices** can be level or upright. Point at a slice to read its temperature and air speed.
- **Moving air** shows particles that travel with the simulated air. Orange ones are warmer than the average, blue ones
  colder. In the speed view their colour shows their speed. **Arrows** show its direction on the slice.
- **Sensors** record the temperature at a point. The graph shows every room's average and every sensor.
- The speed buttons set the wanted pace. The panel shows the pace the GPU reaches.

**[How accurate it is](VALIDATION.md)** lists the measured errors and what is left out. Use 10 cm voxels or smaller for
results you want to rely on.

## Changing the models

Replace the FBX or texture files in `Assets/Simulator/Parts`, then choose **Thermal Airflow > Rebuild Parts Catalog**.
Model file names are the library ids that saved apartments use, so keep them. **Thermal Airflow > Render Preview** writes
pictures to `Logs/preview.png` and `Logs/preview-inside.png` without a Web build.
