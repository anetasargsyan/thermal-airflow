using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    public enum SliceMode { Rooms, Speed, Temperature }

    public enum GridShape { Hidden, Slice, All }

    /// <summary>Draws one horizontal layer or every voxel straight from the GPU buffer, without an object per cell.</summary>
    public sealed class GridSliceView : MonoBehaviour
    {
        public Shader shader, volumeShader;
        public GridShape shape = GridShape.Slice;
        /// <summary>Height of the slice above the floor in metres.</summary>
        public float height = 1.1f;

        public SliceMode mode = SliceMode.Temperature;
        /// <summary>Speed in m/s at the top of the colour scale.</summary>
        public float fastest = 1f;
        /// <summary>°C at the ends of the temperature scale.</summary>
        public float coldest = 15f, warmest = 30f;

        /// <summary>All voxels: how much of the light a cube that stands out blocks.</summary>
        public float opacity = 0.7f;
        /// <summary>All voxels: width of each cube as a share of its voxel. 1 fills the room like coloured glass.</summary>
        public float cubeSize = 0.35f;
        /// <summary>All voxels: leave out air within this many °C of the average, or slower than this many m/s.</summary>
        public float hideDegrees, hideSpeed;
        /// <summary>Average air temperature in °C, which counts as ordinary.</summary>
        public float ordinary = 20f;

        Material material, volumeMaterial;
        Mesh quad, box;
        GridBuffers buffers;

        public void Show(GridBuffers source)
        {
            buffers = source;
            if (material == null) material = new Material(shader);
            if (volumeMaterial == null) volumeMaterial = new Material(volumeShader);
            if (box == null)
            {
                box = new Mesh
                {
                    vertices = new[]
                    {
                        new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0),
                        new Vector3(0, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 1, 1), new Vector3(0, 1, 1)
                    },
                    triangles = new[]
                    {
                        0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4,
                        3, 6, 2, 3, 7, 6, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5
                    }
                };
                box.RecalculateBounds();
            }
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
            if (buffers == null || shape == GridShape.Hidden) return;
            VoxelGrid grid = buffers.Grid;
            Material used = shape == GridShape.All ? volumeMaterial : material;
            used.SetBuffer("_Cells", buffers.Cells);
            used.SetBuffer("_State", buffers.State);
            used.SetFloat("_Mode", (int)mode);
            used.SetVector("_Range", mode == SliceMode.Speed ? new Vector4(0, fastest) : new Vector4(coldest, warmest));
            used.SetVector("_GridOrigin", grid.Origin);
            used.SetFloat("_CellSize", grid.CellSize);
            used.SetVector("_GridSize", new Vector4(grid.Size.x, grid.Size.y, grid.Size.z));
            var settings = new RenderParams(used) { shadowCastingMode = ShadowCastingMode.Off };
            if (shape == GridShape.All)
            {
                bool speed = mode == SliceMode.Speed;
                used.SetFloat("_Opacity", Mathf.Clamp(opacity, 0, 0.99f));
                used.SetFloat("_Fill", cubeSize);
                used.SetFloat("_Hide", speed ? hideSpeed : hideDegrees);
                used.SetFloat("_Ordinary", speed ? 0 : ordinary);
                used.SetFloat("_Contrast", speed ? fastest : (warmest - coldest) / 4);
                Graphics.RenderMesh(settings, box, 0,
                    Matrix4x4.TRS(grid.Origin, Quaternion.identity, (Vector3)grid.Size * grid.CellSize));
                return;
            }
            // Centred in its layer, so rounding can't flip it between two.
            float layer = (Mathf.Clamp(Mathf.FloorToInt(height / grid.CellSize), 0, grid.Size.y - 1) + 0.5f) * grid.CellSize;
            var matrix = Matrix4x4.TRS(new Vector3(grid.Origin.x, layer, grid.Origin.z), Quaternion.identity,
                new Vector3(grid.Size.x * grid.CellSize, 1, grid.Size.z * grid.CellSize));
            Graphics.RenderMesh(settings, quad, 0, matrix);
        }

        void LateUpdate() => Draw();

        void OnDestroy()
        {
            foreach (Object item in new Object[] { material, volumeMaterial, quad, box })
                if (Application.isPlaying) Destroy(item);
                else DestroyImmediate(item);
        }
    }
}
