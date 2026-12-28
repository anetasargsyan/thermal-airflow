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
            float3 _GridOrigin;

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
