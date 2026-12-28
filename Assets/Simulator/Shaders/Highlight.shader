// A see-through box around what is selected in the editor, visible through walls.
Shader "ThermalAirflow/Highlight"
{
    Properties { _Color("Colour", Color) = (0.13, 0.42, 0.85, 0.35) }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+20" "RenderType" = "Transparent" }
        Pass
        {
            Cull Back
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            CBUFFER_END

            float4 Vertex(float3 position : POSITION) : SV_POSITION { return TransformObjectToHClip(position); }
            half4 Fragment(float4 position : SV_POSITION) : SV_Target { return _Color; }
            ENDHLSL
        }
    }
}
