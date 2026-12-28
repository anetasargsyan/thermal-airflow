// Short streaks along each tracer's path, as long as the way it travelled in the last quarter second.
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
                float width = 0.0011 * distance(_WorldSpaceCameraPos, head);
                float3 along = speed > 1e-4 ? t.velocity / speed : UNITY_MATRIX_V[0].xyz;
                float3 across = normalize(cross(along, view) + 1e-5);
                float len = max(speed * 0.25, 2.0 * width);

                Varyings o;
                float3 world = head + along * ((corner.x - 1.0) * len) + across * (corner.y * width);
                o.position = t.life > 0.0 ? TransformWorldToHClip(world) : float4(0, 0, 0, 1);
                float3 colour = _Mode < 0.5 ? float3(0.05, 0.08, 0.12) : ValueColour(_Mode > 1.5 ? t.temperature : speed);
                float fade = saturate(t.age) * saturate(t.life - t.age);
                o.colour = float4(colour * 0.85, fade * lerp(0.25, 1.0, saturate(speed / 0.1)));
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
