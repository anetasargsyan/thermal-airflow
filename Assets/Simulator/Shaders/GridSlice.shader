Shader "ThermalAirflow/GridSlice"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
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

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
            };

            Varyings Vertex(float3 position : POSITION)
            {
                Varyings o;
                o.world = TransformObjectToWorld(position);
                o.position = TransformWorldToHClip(o.world);
                return o;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                float3 p = (i.world - _GridOrigin) / _CellSize;
                int3 c = int3(floor(p));
                if (!InGrid(c)) discard;
                uint cell = _Cells[CellIndex(c)];
                uint kind = CellKind(cell);
                if (kind == CELL_OUTSIDE) discard;

                float3 colour = float3(0.16, 0.18, 0.20);
                if (kind == CELL_AIR)
                {
                    // Rooms get clearly different hues, so a leak between them shows.
                    float hue = frac(0.55 + 0.381966 * CellZone(cell));
                    colour = lerp(1.0, saturate(abs(frac(hue + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0), 0.45);
                }

                if (kind == CELL_AIR && _Mode > 0.5)
                {
                    float value = _Mode > 1.5 ? _State[CellIndex(c)].w : length(Centre(c));
                    float t = saturate((value - _Range.x) / (_Range.y - _Range.x));
                    return float4(_Mode > 1.5 ? TemperatureColour(t) : SpeedColour(t), 0.95);
                }

                // Grid lines, kept about one pixel wide.
                float2 width = fwidth(p.xz) * 1.0;
                float2 edge = min(frac(p.xz), 1.0 - frac(p.xz));
                colour *= any(edge < width * 0.5) ? 0.75 : 1.0;
                return float4(colour, 0.9);
            }
            ENDHLSL
        }
    }
}
