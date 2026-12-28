#ifndef THERMAL_AIRFLOW_GRID_COLOUR
#define THERMAL_AIRFLOW_GRID_COLOUR

// Colours shared by every view of the grid, so the same value always looks the same.
#include "Grid.hlsl"

StructuredBuffer<uint> _Cells;
StructuredBuffer<float4> _State;
float3 _GridOrigin;
float _Mode;      // SliceMode: 0 rooms, 1 air speed, 2 temperature.
float2 _Range;

float3 SpeedColour(float t)
{
    // Dark blue through teal to yellow, readable without telling red from green.
    float3 low = lerp(float3(0.10, 0.13, 0.32), float3(0.13, 0.50, 0.56), saturate(t * 2.0));
    return lerp(low, float3(0.98, 0.91, 0.35), saturate(t * 2.0 - 1.0));
}

float3 TemperatureColour(float t)
{
    float3 cold = lerp(float3(0.13, 0.27, 0.62), float3(0.55, 0.76, 0.90), saturate(t * 4.0));
    cold = lerp(cold, float3(0.96, 0.95, 0.90), saturate(t * 4.0 - 1.0));
    float3 warm = lerp(cold, float3(0.96, 0.62, 0.38), saturate(t * 4.0 - 2.0));
    return lerp(warm, float3(0.66, 0.09, 0.13), saturate(t * 4.0 - 3.0));
}

float3 Centre(int3 c)
{
    float3 low = _State[CellIndex(c)].xyz;
    int3 last = GRID_SIZE - 1;
    return 0.5 * (low + float3(_State[CellIndex(min(c + int3(1, 0, 0), last))].x,
                               _State[CellIndex(min(c + int3(0, 1, 0), last))].y,
                               _State[CellIndex(min(c + int3(0, 0, 1), last))].z));
}

/// Speed in m/s or temperature in °C, whichever is shown.
float Value(int3 c) { return _Mode > 1.5 ? _State[CellIndex(c)].w : length(Centre(c)); }

float3 ValueColour(float value)
{
    float t = saturate((value - _Range.x) / (_Range.y - _Range.x));
    return _Mode > 1.5 ? TemperatureColour(t) : SpeedColour(t);
}

/// Rooms get clearly different hues, so a leak between them shows.
float3 RoomColour(uint zone)
{
    float hue = frac(0.55 + 0.381966 * zone);
    return lerp(1.0, saturate(abs(frac(hue + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0), 0.45);
}

#endif
