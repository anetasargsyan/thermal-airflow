using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    /// <summary>Builds the visible apartment: one parent object per room, with its sides and pieces below it.</summary>
    public sealed class ApartmentView : MonoBehaviour
    {
        const float SwingAngle = 90f, TiltGap = 0.1f;

        public PartsCatalog catalog;
        readonly List<Mesh> meshes = new();
        readonly List<GameObject> ceilings = new();
        Material coil;

        public IReadOnlyList<LayoutRoom> Layout { get; private set; }

        /// <summary>Throws a <see cref="LayoutException"/> before changing anything if the apartment doesn't fit together.</summary>
        public void Show(Apartment apartment, bool showCeilings = false)
        {
            List<LayoutRoom> layout = ApartmentLayout.Build(apartment);
            Clear();
            Layout = layout;
            foreach (LayoutRoom room in layout) BuildRoom(room);
            foreach (Furniture item in apartment.furniture)
            {
                GameObject box = MeshObject(item.name, transform,
                    ApartmentMeshes.WallBox(0, 0, item.size.x, item.size.y, item.size.z), catalog.floor);
                box.transform.localPosition = item.position;
            }
            foreach (Fan fan in apartment.fans)
            {
                // The model stands on the floor at its own origin and blows towards -z, its room side.
                Transform holder = Child(fan.name, transform);
                Instantiate(catalog.Model("Device_Standing_Fan"), holder, false);
                holder.localPosition = new Vector3(fan.position.x, 0, fan.position.z);
                Vector3 flat = new(fan.direction.x, 0, fan.direction.z);
                if (flat.sqrMagnitude > 0) holder.localRotation = Quaternion.LookRotation(-flat, Vector3.up);
            }
            foreach (AirConditioner unit in apartment.airConditioners)
                Device("Device_AC_Indoor", unit.name, unit.position + Vector3.down * unit.height / 2, unit.direction,
                    new Vector3(unit.width / 1f, unit.height / 0.35f, unit.depth / 0.21f));
            foreach (HeatSource source in apartment.heatSources)
            {
                // The longer horizontal side runs along the wall, and the radiator faces the middle of its room.
                bool alongX = source.size.x >= source.size.z;
                Vector3 middle = source.position + new Vector3(source.size.x, 0, source.size.z) / 2;
                Vector3 inward = RoomMiddle(middle) - middle;
                Vector3 facing = alongX ? new Vector3(0, 0, Mathf.Sign(inward.z)) : new Vector3(Mathf.Sign(inward.x), 0, 0);
                float width = alongX ? source.size.x : source.size.z, depth = alongX ? source.size.z : source.size.x;
                Device("Device_Panel_Radiator", source.name, middle - facing * depth / 2, facing,
                    new Vector3(width / 1f, source.size.y / 0.6f, depth / 0.1f));
            }
            foreach (HeatedFloor floor in apartment.heatedFloors)
            {
                if (coil == null) coil = new Material(catalog.floor) { name = "Heating coil", mainTexture = null, color = new Color(0.75f, 0.1f, 0.08f) };
                MeshObject(floor.name, transform, ApartmentMeshes.Coil(floor.Area), coil);
            }
            ShowCeilings(showCeilings);
        }

        /// <summary>Places a device by the bottom middle of its back. Models face -z, their room side.</summary>
        void Device(string id, string label, Vector3 back, Vector3 facing, Vector3 scale)
        {
            Transform holder = Child(label, transform);
            Transform model = Instantiate(catalog.Model(id), holder, false).transform;
            Bounds bounds = default;
            bool first = true;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
            {
                if (first) bounds = r.bounds;
                else bounds.Encapsulate(r.bounds);
                first = false;
            }
            Vector3 anchor = holder.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.max.z));
            model.localPosition -= anchor;
            holder.localScale = scale;
            holder.localPosition = back;
            holder.localRotation = Quaternion.LookRotation(-new Vector3(facing.x, 0, facing.z), Vector3.up);
        }

        Vector3 RoomMiddle(Vector3 near)
        {
            Vector3 best = near;
            float distance = float.MaxValue;
            foreach (LayoutRoom room in Layout)
            {
                Vector2 sum = Vector2.zero;
                foreach (LayoutSide side in room.Sides) sum += side.Start;
                sum /= room.Sides.Count;
                var middle = new Vector3(sum.x, near.y, sum.y);
                if ((middle - near).sqrMagnitude >= distance) continue;
                distance = (middle - near).sqrMagnitude;
                best = middle;
            }
            return best;
        }

        public void ShowCeilings(bool visible)
        {
            foreach (GameObject ceiling in ceilings) ceiling.SetActive(visible);
        }

        void Clear()
        {
            for (int i = transform.childCount - 1; i >= 0; i--) Remove(transform.GetChild(i).gameObject);
            foreach (Mesh mesh in meshes) Remove(mesh);
            meshes.Clear();
            ceilings.Clear();
        }

        void OnDestroy()
        {
            Clear();
            if (coil != null) Remove(coil);
        }

        static void Remove(Object target)
        {
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }

        void BuildRoom(LayoutRoom room)
        {
            Transform parent = Child(room.Source.name, transform);
            var outline = room.Sides.Select(s => s.Start).ToList();
            MeshObject("Floor", parent, ApartmentMeshes.Slab(outline, 0, true), catalog.floor);
            ceilings.Add(MeshObject("Ceiling", parent,
                ApartmentMeshes.Slab(outline, room.Source.ceilingHeight, false), catalog.ceiling));

            for (int i = 0; i < room.Sides.Count; i++)
            {
                LayoutSide side = room.Sides[i];
                if (side.Source.ownedByOtherRoom) continue;
                Transform holder = Child($"Side {i + 1}, {side.Length:F2} m", parent);
                holder.localPosition = new Vector3(side.Start.x, 0, side.Start.y);
                holder.localRotation = Quaternion.LookRotation(new Vector3(side.Outward.x, 0, side.Outward.y), Vector3.up);
                foreach (LayoutPiece piece in side.Pieces) BuildPiece(piece, holder);

                // Walls grow outward, so every normal corner leaves a square gap to fill.
                LayoutSide next = room.Sides[(i + 1) % room.Sides.Count];
                if (side.Source.endsAtInnerCorner || next.Source.ownedByOtherRoom) continue;
                WallType wall = side.Pieces[^1].Wall;
                MeshObject("Corner", holder, ApartmentMeshes.WallBox(side.Length, 0, next.Pieces[0].Wall.Thickness,
                    room.Source.ceilingHeight, wall.Thickness), catalog.For(wall.Look));
            }
        }

        void BuildPiece(LayoutPiece piece, Transform holder)
        {
            if (piece.Role != PieceRole.Opening)
            {
                MeshObject($"{piece.Role} {piece.Wall.Id}", holder, ApartmentMeshes.WallBox(piece.Along, piece.Bottom,
                    piece.Width, piece.Height, piece.Wall.Thickness), catalog.For(piece.Wall.Look));
                return;
            }

            if (piece.Bottom < ApartmentLayout.Tolerance)
                MeshObject("Threshold", holder, ApartmentMeshes.WallBox(piece.Along, -0.02f, piece.Width, 0.02f,
                    piece.Wall.Thickness), catalog.floor);

            if (piece.Opening.Kind == OpeningKind.Gap) return;

            // The imported root carries its own axis rotation, so position and size go on a parent.
            Transform frame = Child(piece.Opening.Name, holder);
            GameObject model = Instantiate(catalog.Model(piece.Opening.Id), frame, false);
            const float nominalDepth = 0.1f;
            frame.localPosition = new Vector3(piece.Along, piece.Bottom, (piece.Wall.Thickness - nominalDepth) / 2);
            OpeningFit.Fit(model.transform, frame, piece.Opening, piece.Width, piece.Height, meshes);
            Pose(model.transform, frame, piece);
        }

        static void Pose(Transform model, Transform frame, LayoutPiece piece)
        {
            OpeningState state = piece.Source.state;
            if (state == OpeningState.Closed) return;
            foreach (Transform pivot in model.GetComponentsInChildren<Transform>())
            {
                if (state == OpeningState.Open && pivot.name.EndsWith("_Swing"))
                {
                    float direction = pivot.name.Contains("_Sash_R_") ? -1 : 1;
                    pivot.RotateAround(pivot.position, frame.up, direction * SwingAngle);
                }
                else if (state == OpeningState.Tilted && pivot.name.EndsWith("_Tilt"))
                {
                    pivot.RotateAround(pivot.position, frame.right, -Mathf.Asin(Mathf.Min(1, TiltGap / piece.Height)) * Mathf.Rad2Deg);
                }
            }
        }

        static Transform Child(string name, Transform parent)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        GameObject MeshObject(string name, Transform parent, Mesh mesh, Material material)
        {
            meshes.Add(mesh);
            GameObject go = Child(name, parent).gameObject;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }
    }
}
