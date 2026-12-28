using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    /// <summary>Shows where the air goes: arrows at fixed places, and tracers that travel with it.</summary>
    public sealed class FlowView : MonoBehaviour
    {
        const int Tracers = 6000, TracerStride = 48;

        public Shader arrowShader, tracerShader;
        public ComputeShader tracerCompute;
        public bool arrows, tracers = true;
        /// <summary>Metres between arrows.</summary>
        public float spacing = 0.3f;

        GridBuffers buffers;
        ComputeBuffer particles;
        Material arrowMaterial, tracerMaterial;
        int seed;

        public ComputeBuffer Particles => particles;

        public void Show(GridBuffers source)
        {
            buffers = source;
            particles?.Release();
            particles = null;
            if (source == null) return;
            if (arrowMaterial == null) arrowMaterial = new Material(arrowShader);
            if (tracerMaterial == null) tracerMaterial = new Material(tracerShader);
            particles = new ComputeBuffer(Tracers, TracerStride);
            // Age and life start at 0, and the first advance replaces every tracer that is past its life.
            particles.SetData(new float[Tracers * TracerStride / 4]);
        }

        /// <summary>Call after every solver step with the same dt, so tracers move at the air's own speed.</summary>
        public void Advance(float dt)
        {
            if (!tracers || particles == null) return;
            buffers.SetGrid(tracerCompute);
            tracerCompute.SetFloat("_DeltaTime", dt);
            tracerCompute.SetInt("_TracerCount", Tracers);
            tracerCompute.SetInt("_Seed", ++seed);
            tracerCompute.SetBuffer(0, "_Cells", buffers.Cells);
            tracerCompute.SetBuffer(0, "_State", buffers.State);
            tracerCompute.SetBuffer(0, "_TracersOut", particles);
            tracerCompute.Dispatch(0, (Tracers + 63) / 64, 1, 1);
        }

        public void Draw()
        {
            if (buffers == null) return;
            VoxelGrid grid = buffers.Grid;
            var view = GetComponent<GridSliceView>();
            var bounds = new Bounds(grid.Origin + (Vector3)grid.Size * grid.CellSize / 2, (Vector3)grid.Size * grid.CellSize);
            if (arrows)
            {
                view.SetGrid(arrowMaterial);
                int stride = Mathf.Max(1, Mathf.RoundToInt(spacing / grid.CellSize));
                var number = new Vector3Int();
                Vector3 first = Vector3.zero;
                for (int i = 0; i < 3; i++)
                {
                    first[i] = stride / 2;
                    number[i] = (grid.Size[i] + stride - 1 - stride / 2) / stride;
                }
                if (view.shape != GridShape.All)
                {
                    first[view.Axis] = view.Layer;
                    number[view.Axis] = 1;
                }
                arrowMaterial.SetVector("_First", first);
                arrowMaterial.SetVector("_Stride", Vector3.one * stride);
                arrowMaterial.SetVector("_Number", (Vector3)number);
                arrowMaterial.SetFloat("_Fastest", view.fastest);
                arrowMaterial.SetFloat("_Spacing", stride * grid.CellSize * 1.2f);
                Graphics.RenderPrimitives(new RenderParams(arrowMaterial) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off },
                    MeshTopology.Triangles, 9, number.x * number.y * number.z);
            }
            if (!tracers) return;
            view.SetGrid(tracerMaterial);
            tracerMaterial.SetBuffer("_Tracers", particles);
            tracerMaterial.SetFloat("_Ordinary", view.ordinary);
            Graphics.RenderPrimitives(new RenderParams(tracerMaterial) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off },
                MeshTopology.Triangles, 6, Tracers);
        }

        void LateUpdate() => Draw();

        void OnDestroy()
        {
            particles?.Release();
            foreach (Material material in new[] { arrowMaterial, tracerMaterial })
                if (Application.isPlaying) Destroy(material);
                else DestroyImmediate(material);
        }
    }
}
