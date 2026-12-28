#ifndef THERMAL_AIRFLOW_GRID_COLOUR
#define THERMAL_AIRFLOW_GRID_COLOUR

// Colours shared by every view of the grid, so the same value always looks the same.
#include "Grid.hlsl"

StructuredBuffer<uint> _Cells;
StructuredBuffer<float4> _State;
float3 _GridOrigin;
float _Mode;      // SliceMode: 0 rooms, 1 air speed, 2 temperature.
float2 _Range;

float4 _Stops[5];  // Colours at even distances along the scale, set from ColourScale.cs so the legend always matches.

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
    float t = saturate((value - _Range.x) / (_Range.y - _Range.x)) * 4.0;
    int i = min(int(t), 3);
    return lerp(_Stops[i].rgb, _Stops[i + 1].rgb, t - float(i));
}

/// Rooms get clearly different hues, so a leak between them shows.
float3 RoomColour(uint zone)
{
    float hue = frac(0.55 + 0.381966 * zone);
    return lerp(1.0, saturate(abs(frac(hue + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0), 0.45);
}

#endif
