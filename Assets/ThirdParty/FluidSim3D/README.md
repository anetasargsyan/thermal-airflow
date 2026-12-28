# Reference 3D fluid solver

Compute shaders copied unchanged from [Scrawk/GPU-GEMS-3D-Fluid-Simulation](https://github.com/Scrawk/GPU-GEMS-3D-Fluid-Simulation),
commit `6d676c61c85126f35246ebc90568f4957f0a2ce0` (MIT, see `LICENSE.txt`). They are here for testing and comparison only.
The simulator's own solver lives in `Assets/Simulator` and the release build doesn't include this folder.

`Test/ReferenceSolverTest.cs` runs the original smoke simulation loop without its renderer and checks the numbers.
Build it with **Thermal Airflow > Build Reference Solver Test**.

## Result on Unity 7000.0.0b1 with WebGPU (Chromium, Apple M3)

The compute shaders compile and run without changes. After 100 steps on a 32 x 64 x 32 grid every value is finite and the
warm smoke rises from cell height 6.3 to 17.8. Ten pressure iterations only reduce RMS divergence from 5.3E-2 to 3.1E-2.

Not tested: the original ray-cast renderer, which targets the built-in pipeline, and Windows.

What has to change before it can predict room air:

- Pressure and velocity share cell centres, so the pressure step can't remove all divergence. Use a staggered grid.
- Back-traced positions aren't clamped, so fast air near a wall can index outside the buffer.
- Units are cells and arbitrary amounts, with artificial decay of heat, smoke and speed. Use metres, seconds and watts.
- Advection doesn't conserve heat, and vorticity confinement adds energy.
- Grid sizes must be powers of two. Rooms need arbitrary sizes.
