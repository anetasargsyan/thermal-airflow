// One flat arrow per sampled cell, turned to face the camera. Length grows with the square root of speed.
Shader "ThermalAirflow/Arrows"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+15" "RenderType" = "Transparent" }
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
            #include "GridColour.hlsl"

            float4 _First, _Stride, _Number;   // Cells
            float _Fastest, _Spacing;          // m/s, m

            float4 Vertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID) : SV_POSITION
            {
                static const float2 Shape[9] =
                {
                    float2(0, -0.05), float2(0, 0.05), float2(0.62, 0.05), float2(0, -0.05), float2(0.62, 0.05), float2(0.62, -0.05),
                    float2(0.6, 0.17), float2(1, 0), float2(0.6, -0.17)
                };
                int i = int(instance);
                int3 number = int3(_Number.xyz);
                int3 c = int3(_First.xyz) + int3(_Stride.xyz) * int3(i % number.x, (i / number.x) % number.y, i / (number.x * number.y));
                float4 position = float4(0, 0, 0, 1);
                if (InGrid(c))
                {
                    float3 velocity = Centre(c);
                    float speed = length(velocity);
                    if (CellKind(_Cells[CellIndex(c)]) == CELL_AIR && speed > 0.02)
                    {
                        float3 middle = _GridOrigin + (float3(c) + 0.5) * _CellSize;
                        float3 along = velocity / speed;
                        float3 across = normalize(cross(along, normalize(_WorldSpaceCameraPos - middle)) + 1e-5);
                        float size = _Spacing * sqrt(saturate(speed / _Fastest));
                        float2 p = Shape[vertex % 9u];
                        position = TransformWorldToHClip(middle + along * ((p.x - 0.5) * size) + across * (p.y * size));
                    }
                }
                return position;
            }

            float4 Fragment(float4 position : SV_POSITION) : SV_Target { return float4(0.03, 0.04, 0.07, 0.9); }
            ENDHLSL
        }
    }
}
