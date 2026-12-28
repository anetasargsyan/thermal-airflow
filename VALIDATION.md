# How accurate the simulator is

Measured on an Apple M3 with the sample apartment (57 m², AC and radiator heating, 0 °C outdoors), unless noted.

**In short:** heat is accounted for and the basic physics matches exact answers. Use 10 cm voxels for results you want to
rely on. 20 cm is for quick looks only. Nothing has been compared with a real apartment yet, so treat absolute temperatures
as estimates, and differences between cases as more reliable than the temperatures themselves. Don't size equipment with it.

## Against exact answers

| Check | Result |
|---|---|
| Heat spreading through still air for 4 hours | Change is off by 0.07% at 5 cm, 0.10% at 10 cm, 0.38% at 20 cm |
| Air leaking in, 0.5 room volumes an hour for an hour | 12.131 °C, exact 12.131 °C |
| Steady heat loss through every wall, window, floor and ceiling | Within 1% of area × U-value × temperature difference (tested limit) |
| Wall warming up, compared with a calculation using 2 mm slices | Within 5% after 1 and 6 hours (tested limit) |
| 1000 W for 5 minutes in a closed room | 300.00 of 300 kJ found in the air and walls, at 10 and 20 cm |
| AC heat arriving in the room | Within 0.4% of what the unit delivered |

## Voxel size

After 1 minute, averaged over the last 20 seconds:

| Voxels | Main room | Bedroom | Small room | Heat delivered | Heat loss |
|---|---|---|---|---|---|
| 20 cm | 19.93 °C | 19.55 °C | 19.56 °C | 75 kJ | 1623 W |
| 10 cm | 20.07 °C | 19.61 °C | 19.63 °C | 102 kJ | 1760 W |
| 5 cm | 20.11 °C | 19.58 °C | 19.68 °C | 103 kJ | 1840 W |

After 5 minutes, averaged over the last minute:

| Voxels | Main room | Bedroom | Small room | Sensor in main room | Heat delivered | Heat loss |
|---|---|---|---|---|---|---|
| 20 cm | 20.30 °C | 19.27 °C | 18.96 °C | 20.90 °C | 525 kJ | 1603 W |
| 10 cm | 20.41 °C | 19.28 °C | 19.07 °C | 20.16 °C | 601 kJ | 1804 W |

- 10 cm and 5 cm agree within 0.05 °C on room averages and 1% on delivered heat. Heat loss still differs by 4%.
- With 20 cm voxels, some of the AC's warm air is drawn straight back into its intake, so the unit throttles down too early
  and delivers less heat (27% less after 1 minute, 13% less after 5).
- Single points differ more than room averages: 0.7 °C at the main room's sensor between 20 and 10 cm.
- 5 cm was only checked for 1 minute, because it takes about 8 minutes of computing.

The AC's outlet is modelled 10 cm high at every voxel size. Before this was fixed, the speed of its air depended on the
voxels, and the delivered heat after 1 minute ranged from 51 kJ at 20 cm to 145 kJ at 5 cm.

## Time step and pressure

- Steps of a half and a quarter of the normal length change room averages by at most 0.10 °C and delivered heat by 2.5%
  (20 cm, 5 minutes). Moving air is chaotic, so small differences like these are expected.
- The pressure solve uses 30 pass pairs. 15, 20 and 90 change room averages by at most 0.06 °C. With 10 the simulation
  became unstable, so don't go below 15.
- Running the same case twice gives the same numbers to every digit shown.

## In the browser

Chrome on the same Mac:

| Check | Result |
|---|---|
| Speed at 10 cm (150,000 air cells) | Real time at 60 frames per second, at most about 1.9× real time |
| Speed at 5 cm | About 0.1× real time at 20 frames per second |
| Graphics memory at 10 cm | 21.5 MB in buffers, unchanged after 24 restarts |
| Tab in the background | Simulated time pauses, then carries on |
| Window from 900 × 600 to 1920 × 1080 | Panels and graph follow |
| No WebGPU, or lost graphics device | The page explains it, and offers a reload after a loss |

The speeds were measured before the AC outlet changed. Windows has not been tested.

## What is left out

- Heat radiation between surfaces, sunlight, humidity, people and appliances.
- Furniture blocks air but stores no heat.
- Air leaks are spread evenly through the rooms instead of entering at gaps.
- Anything thinner than a voxel, such as gaps under doors and the edges of an AC's jet.
- Defrosting, and how an AC's capacity changes with the weather, until the maker's data is known.
- The apartment's shape, wall types and device ratings are placeholders.

## Comparing with your thermometers

For each session, note the time, outdoor temperature, AC mode, target and fan speed, which doors and windows are open, and
each thermometer's position, height and reading every 5 to 10 minutes for at least an hour. Put sensors in the same places
in the app, run the same length of time, and compare. Until then the error against reality is unknown.

## Repeating the measurements

`ValidationTests` holds the exact-answer checks, which run with the other tests. Its `Report...` tests only run when chosen
by name in the Test Runner, take up to 10 minutes, and write their tables to `Logs/validation.md`.
