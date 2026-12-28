using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    public enum SliceMode { Rooms, Speed, Temperature }

    /// <summary>Draws one horizontal layer of the grid straight from the GPU buffer, without an object per cell.</summary>
    public sealed class GridSliceView : MonoBehaviour
    {
        public Shader shader;
        /// <summary>Height of the slice above the floor in metres.</summary>
        public float height = 1.1f;

        public SliceMode mode = SliceMode.Temperature;
        /// <summary>Speed in m/s at the top of the colour scale.</summary>
        public float fastest = 1f;
        /// <summary>°C at the ends of the temperature scale.</summary>
        public float coldest = 15f, warmest = 30f;

        Material material;
        Mesh quad;
        GridBuffers buffers;

        public void Show(GridBuffers source)
        {
            buffers = source;
            if (material == null) material = new Material(shader);
            if (quad == null)
            {
                quad = new Mesh
                {
                    vertices = new[] { Vector3.zero, Vector3.forward, new Vector3(1, 0, 1), Vector3.right },
                    triangles = new[] { 0, 1, 2, 0, 2, 3 },
                    bounds = new Bounds(new Vector3(0.5f, 0, 0.5f), Vector3.one)
                };
            }
        }

        public void Draw()
        {
            if (buffers == null) return;
            VoxelGrid grid = buffers.Grid;
            material.SetBuffer("_Cells", buffers.Cells);
            material.SetBuffer("_State", buffers.State);
            material.SetFloat("_Mode", (int)mode);
            material.SetVector("_Range", mode == SliceMode.Speed ? new Vector4(0, fastest) : new Vector4(coldest, warmest));
            material.SetVector("_GridOrigin", grid.Origin);
            material.SetFloat("_CellSize", grid.CellSize);
            material.SetVector("_GridSize", new Vector4(grid.Size.x, grid.Size.y, grid.Size.z));
            // Centred in its layer, so rounding can't flip it between two.
            float layer = (Mathf.Clamp(Mathf.FloorToInt(height / grid.CellSize), 0, grid.Size.y - 1) + 0.5f) * grid.CellSize;
            var matrix = Matrix4x4.TRS(new Vector3(grid.Origin.x, layer, grid.Origin.z), Quaternion.identity,
                new Vector3(grid.Size.x * grid.CellSize, 1, grid.Size.z * grid.CellSize));
            Graphics.RenderMesh(new RenderParams(material) { shadowCastingMode = ShadowCastingMode.Off }, quad, 0, matrix);
        }

        void LateUpdate() => Draw();

        void OnDestroy()
        {
            if (Application.isPlaying) { Destroy(material); Destroy(quad); }
            else { DestroyImmediate(material); DestroyImmediate(quad); }
        }
    }
}
