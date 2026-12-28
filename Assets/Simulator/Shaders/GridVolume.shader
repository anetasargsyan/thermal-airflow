// Every voxel at once: follows each view ray from cell to cell and adds up see-through cubes, nearest first.
Shader "ThermalAirflow/GridVolume"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" "RenderType" = "Transparent" }
        Pass
        {
            // The far sides of the box, so it still draws with the camera inside. Solid cells stop the ray, which
            // hides air behind walls without needing the depth of the scene.
            Cull Front
            ZWrite Off
            ZTest Always
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "GridColour.hlsl"

            float _Opacity;    // Share of light a cube that stands out blocks.
            float _Hide;       // Voxels closer than this to ordinary air are left out.
            float _Ordinary;   // °C or m/s
            float _Fill;       // Width of each cube as a share of its voxel.
            float _Contrast;   // Difference from ordinary air that gets full opacity.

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
                float3 eye = (_WorldSpaceCameraPos - _GridOrigin) / _CellSize;
                float3 ray = normalize(i.world - _WorldSpaceCameraPos);
                ray = float3(abs(ray.x) < 1e-5 ? 1e-5 : ray.x, abs(ray.y) < 1e-5 ? 1e-5 : ray.y, abs(ray.z) < 1e-5 ? 1e-5 : ray.z);
                float3 toLow = -eye / ray, toHigh = (float3(GRID_SIZE) - eye) / ray;
                float3 nearest = min(toLow, toHigh), farthest = max(toLow, toHigh);
                float start = max(0.0, max(nearest.x, max(nearest.y, nearest.z)));
                float end = min(farthest.x, min(farthest.y, farthest.z));
                if (end <= start) discard;

                int3 c = clamp(int3(floor(eye + ray * (start + 1e-3))), 0, GRID_SIZE - 1);
                int3 step = int3(sign(ray));
                float3 perCell = abs(1.0 / ray);
                float3 next = (float3(c) + max(float3(step), 0.0) - eye) / ray;
                float at = start;
                float3 colour = 0.0;
                float light = 1.0;

                int limit = GRID_SIZE.x + GRID_SIZE.y + GRID_SIZE.z;
                [loop] for (int n = 0; n < limit; n++)
                {
                    if (!InGrid(c) || light < 0.02) break;
                    uint cell = _Cells[CellIndex(c)];
                    uint kind = CellKind(cell);
                    // The top layer can be solid where the ceiling ends partway through it.
                    if (kind == CELL_SOLID && c.y < GRID_SIZE.y - 1) break;
                    float leave = min(next.x, min(next.y, next.z));
                    if (kind == CELL_AIR)
                    {
                        float strength = 0.35;
                        float3 shown;
                        if (_Mode > 0.5)
                        {
                            float value = Value(c);
                            float difference = abs(value - _Ordinary);
                            strength = difference < _Hide ? 0.0 : lerp(0.12, 1.0, saturate(difference / _Contrast));
                            shown = ValueColour(value);
                        }
                        else shown = RoomColour(CellZone(cell));

                        // Each voxel holds a smaller cube, so the ones behind show through the gaps.
                        float3 middle = float3(c) + 0.5 - eye;
                        float3 a = (middle - 0.5 * _Fill) / ray, b = (middle + 0.5 * _Fill) / ray;
                        float3 enter = min(a, b), exit = max(a, b);
                        float hit = max(max(enter.x, max(enter.y, enter.z)), at);
                        float past = min(exit.x, min(exit.y, exit.z));
                        if (past > hit)
                        {
                            // Lighter tops and darker sides make the cubes readable.
                            shown *= enter.y >= hit ? 1.0 : enter.x >= hit ? 0.8 : 0.66;
                            float depth = _Fill > 0.98 ? past - hit : 1.0;
                            float blocked = 1.0 - pow(1.0 - _Opacity * strength, depth);
                            colour += light * blocked * shown;
                            light *= 1.0 - blocked;
                        }
                    }
                    at = leave;
                    if (next.x <= next.y && next.x <= next.z) { c.x += step.x; next.x += perCell.x; }
                    else if (next.y <= next.z) { c.y += step.y; next.y += perCell.y; }
                    else { c.z += step.z; next.z += perCell.z; }
                }
                return float4(colour, 1.0 - light);
            }
            ENDHLSL
        }
    }
}
