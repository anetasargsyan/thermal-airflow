#ifndef THERMAL_AIRFLOW_GRID
#define THERMAL_AIRFLOW_GRID

// Matches the packed cells in VoxelGrid.cs.
#define CELL_SOLID 0u
#define CELL_AIR 1u
#define CELL_OUTSIDE 2u
#define CLOSED_X (1u << 10)
#define CLOSED_Y (1u << 11)
#define CLOSED_Z (1u << 12)
#define FIXED_X (1u << 13)
#define NEAR_OPENING (1u << 16)

// A float vector, because materials can't hold an int3. Exact for any grid a GPU can store.
float4 _GridSize;
float _CellSize;
#define GRID_SIZE int3(_GridSize.xyz)

uint CellKind(uint cell) { return cell & 3u; }
uint CellZone(uint cell) { return (cell >> 2) & 255u; }
bool InGrid(int3 c) { return all(c >= 0) && all(c < GRID_SIZE); }
uint CellIndex(int3 c) { return uint(c.x + GRID_SIZE.x * (c.y + GRID_SIZE.y * c.z)); }

#endif
