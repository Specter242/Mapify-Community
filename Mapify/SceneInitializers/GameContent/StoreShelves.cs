using System;
using System.Linq;
using DV.Optimizers;
using DV.Shops;
using Mapify.Core;
using UnityEngine;
using Size = Mapify.Core.ShopLayout.Size;

namespace Mapify.SceneInitializers.GameContent
{
    internal static class StoreShelves
    {
        // B99 StoreShelves mesh, bottom to top. The authored end transforms sit just
        // outside each lip for the price plate. Use the actual deck Y for the merchandise.
        // Leave room for the back panel, end posts, braces and the next row's price tags.
        private static readonly float[] Deck = { 0.1651f, 0.7362f, 1.2747f };
        private static readonly float[] Clearance = { 0.444f, 0.399f, 0.380f };
        private const float FrontInset = 0.016f;

        public static bool HasStockRacks(ShopShelves shop) =>
            shop.shelves != null && shop.shelves.Length > 0 && shop.shelves.All(rack =>
                rack && rack.shelves?.Length == Deck.Length &&
                rack.shelves.All(row => row?.leftEnd && row.rightEnd));

        private sealed class Row
        {
            public readonly Transform Rack;
            public readonly Size Space;
            public readonly Vector3 Lip;
            public int Products;

            public Row(ShelfPlacer rack, int level)
            {
                Rack = rack.transform;
                var shelf = rack.shelves[level];
                Vector3 left = shelf.leftEnd.localPosition;
                Vector3 right = shelf.rightEnd.localPosition;
                Lip = new Vector3((left.x + right.x) / 2, Deck[level], left.z);
                float span = Mathf.Min(1.88f, Mathf.Abs(left.x - right.x));
                Space = new Size(span - 0.04f, shelf.depth - FrontInset - 0.012f, Clearance[level]);
            }
        }

        // Compose only local transforms. Shops can be many kilometers from the origin
        // during setup, where a world-space round trip loses several millimeters.
        private static Matrix4x4 RelativeTo(Transform node, Transform parent)
        {
            Matrix4x4 result = Matrix4x4.identity;
            for (; node != parent; node = node.parent)
                result = Matrix4x4.TRS(node.localPosition, node.localRotation, node.localScale) * result;
            return result;
        }

        private sealed class Display
        {
            private readonly ScanItemCashRegisterModule tag;
            private readonly Transform[] models;
            private readonly Transform[] duplicates;
            private readonly Bounds bounds;
            public Size Size => new Size(bounds.size.x, bounds.size.z, bounds.size.y);

            public Display(ScanItemCashRegisterModule tag)
            {
                this.tag = tag;
                // Stock modules have a ScanItem (label + collider) and one or more
                // identical previews posed in a pile. Pack one complete sample first.
                // Other mods can replace that pile with a multi-part display.
                var children = tag.transform.Cast<Transform>().Where(t => t.name != "ScanItem").ToArray();
                var sample = children.FirstOrDefault(t => t.name.EndsWith(" - preview", StringComparison.Ordinal));
                duplicates = children.Where(t => t != sample && t.name == sample?.name).ToArray();
                models = children.Except(duplicates).ToArray();
                bounds = Measure(models, tag.transform);
            }

            private static Bounds Measure(Transform[] models, Transform root)
            {
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                foreach (var filter in models.SelectMany(t => t.GetComponentsInChildren<MeshFilter>(true)))
                {
                    Mesh mesh = filter.sharedMesh;
                    if (!mesh) continue;
                    Matrix4x4 matrix = RelativeTo(filter.transform, root);
                    Bounds box = mesh.bounds;
                    Vector3 center = matrix.MultiplyPoint3x4(box.center);
                    Vector3 extent = Abs(matrix.GetColumn(0)) * box.extents.x +
                                     Abs(matrix.GetColumn(1)) * box.extents.y +
                                     Abs(matrix.GetColumn(2)) * box.extents.z;
                    min = Vector3.Min(min, center - extent);
                    max = Vector3.Max(max, center + extent);
                }

                if (float.IsInfinity(min.x)) return default;
                // Tilted meshes have empty corners below the actual feet. Many B99
                // previews are not CPU-readable. Use the measured lowest vertex for
                // those stock poses, and the actual vertices for generated models.
                if (models.Length == 1)
                {
                    var filters = models[0].GetComponentsInChildren<MeshFilter>(true);
                    if (filters.All(f => f.sharedMesh && f.sharedMesh.isReadable))
                    {
                        float bottom = float.PositiveInfinity;
                        foreach (var filter in filters)
                        {
                            Matrix4x4 matrix = RelativeTo(filter.transform, root);
                            foreach (var v in filter.sharedMesh.vertices)
                                bottom = Mathf.Min(bottom, matrix.MultiplyPoint3x4(v).y);
                        }
                        if (!float.IsInfinity(bottom)) min.y = bottom;
                    }
                    else min.y += EmptyCorner(models[0].name);
                }
                var result = new Bounds();
                result.SetMinMax(min, max);
                return result;
            }

            private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

            public void Place(Shop shop, Row row, ShopLayout.Slot slot, float scale)
            {
                // When a product has the whole row, line up more of its own
                // previews in the same stable pose, with one centered price plate.
                float pitch = Size.Width * scale + ShopLayout.Gap;
                int extra = row.Products == 1 && models.Length == 1
                    ? Mathf.Min(duplicates.Length, 4, Mathf.FloorToInt(1.1f / pitch) - 1)
                    : 0;
                extra = Mathf.Max(0, extra);
                Vector3 offset = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.max.z) * scale;
                offset.z -= FrontInset;
                foreach (Transform model in models)
                {
                    model.localPosition = offset + model.localPosition * scale;
                    model.localScale *= scale;
                }

                if (extra > 0) models[0].localPosition -= Vector3.right * (extra * pitch / 2);
                for (int i = 0; i < duplicates.Length; i++)
                {
                    Transform copy = duplicates[i];
                    copy.gameObject.SetActive(i < extra);
                    if (i >= extra) continue;
                    copy.localPosition = models[0].localPosition + Vector3.right * ((i + 1) * pitch);
                    copy.localRotation = models[0].localRotation;
                    copy.localScale = models[0].localScale;
                }

                Transform root = shop.transform;
                Transform building = root.parent;
                Matrix4x4 rack = RelativeTo(row.Rack, building);
                Vector3 point = rack.MultiplyPoint3x4(row.Lip + Vector3.right * slot.Center);
                Quaternion inverse = Quaternion.Inverse(root.localRotation);
                tag.transform.SetParent(root, false);
                tag.transform.localPosition = inverse * (point - root.localPosition);
                tag.transform.localRotation = inverse * rack.rotation;

                // ShelfItem.Awake creates a box for the whole donor pile. Reshape
                // that box as well as the metadata, including for RF's cloned tags.
                var item = tag.GetComponent<ShelfItem>();
                if (item != null)
                {
                    item.size.x = Mathf.Max(slot.Width, Size.Width * scale + extra * pitch);
                    item.size.y = Size.Depth * scale + FrontInset;
                    item.height = Mathf.Max(0.08f, Size.Height * scale);
                    foreach (var box in tag.GetComponents<BoxCollider>())
                    {
                        box.size = new Vector3(item.Width, item.height, item.Depth);
                        box.center = new Vector3(0, item.height / 2, -item.Depth / 2);
                    }
                }
                tag.gameObject.SetActive(true);
            }
        }

        public static void Place(Shop shop, ShopShelves shelves)
        {
            var modules = shop?.scanItemResourceModules?.Where(tag => tag != null).ToArray();
            if (modules == null || modules.Length == 0)
            {
                Mapify.LogWarning($"{shop?.name ?? "<null>"}: no scanItemResourceModules to place; skipping shelf layout.");
                return;
            }
            var rows = new[] { 1, 2, 0 }.SelectMany(level =>
                shelves.shelves.Select(rack => new Row(rack, level))).ToArray();
            var displays = modules.Select(tag => new Display(tag)).ToArray();
            if (!ShopLayout.TryPack(displays.Select(d => d.Size).ToArray(), rows.Select(r => r.Space).ToArray(),
                    out var slots, out float scale))
            {
                Mapify.LogWarning($"Unusual inventory at {shop.name} exceeds rack capacity. Using DV shelf placement.");
                shelves.enabled = true;
                return;
            }
            foreach (var slot in slots) rows[slot.Row].Products++;
            var optimizer = shop.GetComponent<PlayerDistanceMultipleGameObjectsOptimizer>();
            for (int i = 0; i < displays.Length; i++)
            {
                displays[i].Place(shop, rows[slots[i].Row], slots[i], scale);
                GameObject module = modules[i].gameObject;
                if (optimizer != null && !optimizer.gameObjectsToDisable.Contains(module))
                    optimizer.gameObjectsToDisable.Add(module);
            }
            Mapify.LogDebug($"{shop.name}: placed {displays.Length} displays at {scale:P0}");
        }

        // Difference in meters between the transformed mesh box and the lowest
        // vertex of the first stock preview. See docs/sources.md.
        private static float EmptyCorner(string preview) => preview switch
        {
            "shovel - preview" => 0.059679f,
            "lighter - preview" => 0.000646f,
            "Stopwatch - preview" => 0.001180f,
            "Flashlight - preview" => 0.011253f,
            "Hammer - preview" => 0.013945f,
            "DuctTape - preview" => 0.002551f,
            "MountSquareVeryLong - preview" => 0.009056f,
            "SwivelLight - preview" => 0.015980f,
            "Hanger - preview" => 0.018833f,
            "PaintCan - preview" => 0.002213f,
            "PaintCan_Sand - preview" => 0.028035f,
            "GoldenShovel - preview" => 0.018483f,
            "ExpertShovel - preview" => 0.008793f,
            "HandDrill - preview" => 0.007770f,
            "SolderingGun - preview" => 0.030072f,
            "CrimpingTool - preview" => 0.000660f,
            "FillerGun - preview" => 0.070925f,
            "Clinometer - preview" => 0.001871f,
            "InfraredThermometer - preview" => 0.000638f,
            "SwitchButton - preview" => 0.002747f,
            "SwitchRotary - preview" => 0.005900f,
            "SwitchAnalog - preview" => 0.011082f,
            "BatteryCharger - preview" => 0.012065f,
            "GooglyEye - preview" => 0.005690f,
            "AutomaticTrainStop - preview" => 0.000728f,
            "WirelessMUController - preview" => 0.024556f,
            "MountStandBig - preview" => 0.074862f,
            "OverheatingProtection - preview" => 0.007616f,
            "SwitchSetter - preview" => 0.010006f,
            "Taillight - preview" => 0.031477f,
            "DefectDetector - preview" => 0.002486f,
            "RemoteSignalBooster - preview" => 0.002529f,
            "ProximitySensor - preview" => 0.070509f,
            "HandheldGameConsole - preview" => 0.003224f,
            "FlagMarkerBlue - preview" => 0.000561f,
            "FlagMarkerCyan - preview" => 0.000561f,
            _ => 0
        };
    }
}
