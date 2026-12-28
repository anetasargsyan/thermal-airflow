// Short streaks along each tracer's path, as long as the way it travelled in the last quarter second. Outside the speed
// view they show heat: air near the average stays faint, and warmer or colder air gets stronger, larger and coloured.
Shader "ThermalAirflow/Tracers"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+20" "RenderType" = "Transparent" }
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
            #include "Tracers.hlsl"

            StructuredBuffer<Tracer> _Tracers;
            float _Ordinary;   // The average temperature, °C

            /// Same hues as the legend without its pale middle, which can't be seen on a bright wall.
            float3 HeatColour(float difference)
            {
                float3 cold = lerp(float3(0.10, 0.50, 0.95), float3(0.02, 0.08, 0.60), saturate(-difference / 8.0));
                float3 warm = lerp(float3(1.00, 0.45, 0.05), float3(0.75, 0.02, 0.04), saturate(difference / 8.0));
                return lerp(float3(0.75, 0.78, 0.80), difference < 0.0 ? cold : warm, saturate((abs(difference) - 0.15) / 0.85));
            }

            struct Varyings
            {
                float4 position : SV_POSITION;
                float4 colour : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
            {
                static const float2 Corners[6] = { float2(0, -1), float2(0, 1), float2(1, 1), float2(0, -1), float2(1, 1), float2(1, -1) };
                Tracer t = _Tracers[instance];
                float2 corner = Corners[vertex % 6u];
                float speed = length(t.velocity);
                float3 head = _GridOrigin + t.position * _CellSize;
                float3 view = normalize(_WorldSpaceCameraPos - head);
                bool heat = _Mode < 0.5 || _Mode > 1.5;
                float difference = t.temperature - _Ordinary;
                float strong = heat ? saturate((abs(difference) - 0.15) / 0.85) : 0.0;
                float width = lerp(0.0011, 0.0019, strong) * distance(_WorldSpaceCameraPos, head);
                float3 along = speed > 1e-4 ? t.velocity / speed : UNITY_MATRIX_V[0].xyz;
                float3 across = normalize(cross(along, view) + 1e-5);
                float len = max(speed * 0.25, 2.0 * width);

                Varyings o;
                float3 world = head + along * ((corner.x - 1.0) * len) + across * (corner.y * width);
                o.position = t.life > 0.0 ? TransformWorldToHClip(world) : float4(0, 0, 0, 1);
                float3 colour = heat ? HeatColour(difference) : ValueColour(speed) * 0.85;
                float fade = saturate(t.age) * saturate(t.life - t.age);
                o.colour = float4(colour, fade * max(strong, lerp(0.25, heat ? 0.6 : 1.0, saturate(speed / 0.1))));
                o.uv = corner;
                return o;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                return float4(i.colour.rgb, i.colour.a * lerp(0.1, 1.0, i.uv.x));
            }
            ENDHLSL
        }
    }
}
