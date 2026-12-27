using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DV;
using DV.Booklets.Rendered;
using DV.CabControls;
using DV.Items;
using DV.Utils;
using HarmonyLib;
using Mapify.Core;
using Mapify.Patches;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.Map
{
    /// <summary>
    /// Builds and registers separate physical items for a custom map's illustrated
    /// Route &amp; Freight Map (<see cref="RouteMapPrefabName"/>) and Station &amp; Industry Guide
    /// (<see cref="FreightGuidePrefabName"/>) when <c>switch-books.json</c> is also present,
    /// allowing Derail Valley's stock <c>RouteMap</c> and <c>MapSchematic</c> to carry the
    /// interactive SwitchBook while players carry both books side by side.
    /// </summary>
    internal static class CustomBookletItems
    {
        internal const string RouteMapPrefabName = "Mapify_RouteMap";
        internal const string FreightGuidePrefabName = "Mapify_FreightGuide";

        internal const string RouteMapDisplayName = "Route & Freight Map";
        internal const string FreightGuideDisplayName = "Station & Industry Guide";

        internal const string RouteMapGivenKey = "Mapify_RouteMapGiven";
        internal const string FreightGuideGivenKey = "Mapify_FreightGuideGiven";

        internal const string StockRouteMapPrefab = "RouteMap";
        internal const string StockSchematicPrefab = "MapSchematic";

        private static readonly FieldInfo ItemPrefabNameField = AccessTools.Field(typeof(InventoryItemSpec), "itemPrefabName");
        private static readonly FieldInfo TouchscreenTransformField = AccessTools.Field(typeof(JunctionMap), "touchscreenTransform");

        private static GameObject holder;
        private static GameObject routeMapTemplate;
        private static GameObject freightGuideTemplate;
        private static bool routeMapAttempted;
        private static bool freightGuideAttempted;
        private static readonly List<Material> ownedMaterials = new List<Material>();
        private static readonly List<InventoryItemSpec> registeredSpecs = new List<InventoryItemSpec>();

        /// <summary>
        /// True when the loaded custom map ships interactive switch books alongside static
        /// booklets, so stock paper maps carry the SwitchBook and static booklets become
        /// separate physical items.
        /// </summary>
        internal static bool UseSeparateItems =>
            !Maps.IsDefaultMap
            && SwitchBookRegistry.HasBooks
            && (CustomBookletStore.HasRouteMap || CustomBookletStore.HasSchematicBooklet);

        internal static bool IsKnownPrefab(string path) =>
            path == RouteMapPrefabName || path == FreightGuidePrefabName;

        internal static GameObject GetTemplate(string prefabName)
        {
            if (Maps.IsDefaultMap)
                return null;
            if (prefabName == RouteMapPrefabName)
                return EnsureRouteMapTemplate();
            if (prefabName == FreightGuidePrefabName)
                return EnsureFreightGuideTemplate();
            return null;
        }

        internal static void EnsureRegistered()
        {
            if (!UseSeparateItems)
                return;

            if (CustomBookletStore.HasRouteMap)
                RegisterSpec(EnsureRouteMapTemplate());
            if (CustomBookletStore.HasSchematicBooklet)
                RegisterSpec(EnsureFreightGuideTemplate());
        }

        internal static InventoryItemSpec GetRouteMapSpec()
        {
            GameObject template = EnsureRouteMapTemplate();
            RegisterSpec(template);
            return template != null ? template.GetComponent<InventoryItemSpec>() : null;
        }

        internal static InventoryItemSpec GetFreightGuideSpec()
        {
            GameObject template = EnsureFreightGuideTemplate();
            RegisterSpec(template);
            return template != null ? template.GetComponent<InventoryItemSpec>() : null;
        }

        internal static string GiveToPlayer()
        {
            if (!UseSeparateItems)
                return "No separate custom booklets are active on this map.";
            Transform player = PlayerManager.PlayerTransform;
            StorageController storage = SingletonBehaviour<StorageController>.Instance;
            if (player == null || storage == null)
                return "Load into the map first to spawn the booklets.";

            EnsureRegistered();
            Vector3 forward = Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 basePos = player.position + forward * 0.65f + Vector3.up * 1.15f;
            Quaternion rot = Quaternion.LookRotation(-forward, Vector3.up);

            var spawned = new List<string>();
            if (routeMapTemplate != null)
            {
                PlaceCopy(routeMapTemplate, RouteMapPrefabName, basePos - right * 0.22f, rot, storage);
                spawned.Add(RouteMapDisplayName);
            }
            if (freightGuideTemplate != null)
            {
                PlaceCopy(freightGuideTemplate, FreightGuidePrefabName, basePos + right * 0.22f, rot, storage);
                spawned.Add(FreightGuideDisplayName);
            }
            return spawned.Count > 0
                ? $"Spawned in front of you: {string.Join(" and ", spawned)}."
                : "Could not build the custom booklet templates; see the log.";
        }

        private static void PlaceCopy(GameObject template, string prefabName, Vector3 pos, Quaternion rot, StorageController storage)
        {
            GameObject copy = Object.Instantiate(template, pos, rot);
            copy.name = prefabName;
            copy.SetActive(true);
            var spec = copy.GetComponent<InventoryItemSpec>();
            if (spec != null)
                spec.BelongsToPlayer = true;
            var itemBase = copy.GetComponent<ItemBase>();
            if (itemBase != null)
                storage.AddItemToWorldStorage(itemBase);
        }

        internal static void Clear()
        {
            List<InventoryItemSpec> catalog = Globals.G?.Items?.items;
            if (catalog != null)
            {
                foreach (InventoryItemSpec spec in registeredSpecs)
                    catalog.Remove(spec);
            }
            registeredSpecs.Clear();

            foreach (Material mat in ownedMaterials)
            {
                if (mat != null)
                    Object.Destroy(mat);
            }
            ownedMaterials.Clear();

            if (holder != null)
                Object.Destroy(holder);
            holder = null;
            routeMapTemplate = null;
            freightGuideTemplate = null;
            routeMapAttempted = false;
            freightGuideAttempted = false;
        }

        private static GameObject EnsureHolder()
        {
            if (holder == null)
            {
                holder = new GameObject("[Mapify CustomBookletTemplates]");
                holder.SetActive(false);
                Object.DontDestroyOnLoad(holder);
            }
            return holder;
        }

        private static GameObject FindStockPrefab(string prefabName)
        {
            GameObject loaded = Resources.Load<GameObject>(prefabName);
            if (loaded != null)
                return loaded;
            List<InventoryItemSpec> catalog = Globals.G?.Items?.items;
            if (catalog != null)
            {
                InventoryItemSpec match = catalog.FirstOrDefault(s => s != null && s.ItemPrefabName == prefabName);
                if (match != null)
                    return match.gameObject;
            }
            return null;
        }

        private static GameObject EnsureRouteMapTemplate()
        {
            if (routeMapTemplate != null || routeMapAttempted)
                return routeMapTemplate;
            routeMapAttempted = true;

            Texture2D tex = CustomBookletStore.GetRouteMapTexture();
            if (tex == null)
                return null;

            GameObject source = FindStockPrefab(StockRouteMapPrefab);
            if (source == null)
            {
                Mapify.LogWarning($"Cannot build '{RouteMapPrefabName}': stock prefab '{StockRouteMapPrefab}' not found.");
                return null;
            }

            try
            {
                GameObject parent = EnsureHolder();
                GameObject item = Object.Instantiate(source, parent.transform, false);
                item.name = RouteMapPrefabName;
                // Keep activeSelf=true under the inactive holder so Object.Instantiate(template) spawns active like stock prefabs.
                item.SetActive(true);

                var staticMat = item.GetComponent<RuntimeRenderedStaticMaterialTexture>();
                string prop = staticMat != null && !string.IsNullOrEmpty(staticMat.materialTextureName)
                    ? staticMat.materialTextureName
                    : "_MainTex";
                Renderer[] renderers = staticMat != null && staticMat.renderers != null && staticMat.renderers.Length > 0
                    ? staticMat.renderers
                    : item.GetComponentsInChildren<Renderer>(true);

                foreach (Renderer renderer in renderers)
                {
                    if (renderer == null || renderer.sharedMaterial == null)
                        continue;
                    var mat = new Material(renderer.sharedMaterial) { name = $"{RouteMapPrefabName}_Mat" };
                    mat.SetTexture(prop, tex);
                    renderer.sharedMaterial = mat;
                    ownedMaterials.Add(mat);
                }

                foreach (RenderedTexturesBase gen in item.GetComponentsInChildren<RenderedTexturesBase>(true))
                    Object.DestroyImmediate(gen);

                StripJunctionMaps(item);

                Sprite icon = CustomBookletStore.GetRouteMapIconSprite();
                ConfigureInventorySpec(
                    item,
                    parent.transform,
                    RouteMapPrefabName,
                    RouteMapDisplayName,
                    "Illustrated railroad route and freight map with grades, elevation profile, and station services.",
                    tex,
                    icon);

                routeMapTemplate = item;
                Mapify.LogInfo($"Built separate physical item '{RouteMapPrefabName}' ({RouteMapDisplayName}) from '{StockRouteMapPrefab}'.");
                return routeMapTemplate;
            }
            catch (Exception e)
            {
                Mapify.LogException($"Failed to build '{RouteMapPrefabName}' template", e);
                return null;
            }
        }

        private static GameObject EnsureFreightGuideTemplate()
        {
            if (freightGuideTemplate != null || freightGuideAttempted)
                return freightGuideTemplate;
            freightGuideAttempted = true;

            if (!CustomBookletStore.TryGetSchematicBooklet(out Texture[] pages, out IReadOnlyList<BookletChapterSpec> chapters)
                || pages == null || pages.Length == 0)
                return null;

            GameObject source = FindStockPrefab(StockSchematicPrefab);
            if (source == null)
            {
                Mapify.LogWarning($"Cannot build '{FreightGuidePrefabName}': stock prefab '{StockSchematicPrefab}' not found.");
                return null;
            }

            try
            {
                GameObject parent = EnsureHolder();
                GameObject item = Object.Instantiate(source, parent.transform, false);
                item.name = FreightGuidePrefabName;
                // Keep activeSelf=true under the inactive holder so Object.Instantiate(template) spawns active like stock prefabs.
                item.SetActive(true);

                var staticBooklet = item.GetComponent<RuntimeRenderedStaticTextureBooklet>();
                PageBook book = staticBooklet != null && staticBooklet.pageBook != null
                    ? staticBooklet.pageBook
                    : item.GetComponent<PageBook>();
                if (book == null)
                {
                    Object.Destroy(item);
                    Mapify.LogWarning($"Cannot build '{FreightGuidePrefabName}': '{StockSchematicPrefab}' is missing PageBook.");
                    return null;
                }

                foreach (RenderedTexturesBase gen in item.GetComponentsInChildren<RenderedTexturesBase>(true))
                    Object.DestroyImmediate(gen);

                StripJunctionMaps(item);

                if (item.GetComponent<CustomStaticBookletTag>() == null)
                    item.AddComponent<CustomStaticBookletTag>();

                CustomBookletChapterHelper.ConfigureChapters(item, chapters);

                book.pageTextures = pages;
                book.currentPage = 0;
                book.generateOnStart = true;
                book.destroyTemplate = true;

                Sprite icon = CustomBookletStore.GetSchematicCoverIconSprite();
                ConfigureInventorySpec(
                    item,
                    parent.transform,
                    FreightGuidePrefabName,
                    FreightGuideDisplayName,
                    "Illustrated station yard schematics, industry spot tables, car classes, and operating guide.",
                    pages[0],
                    icon);

                freightGuideTemplate = item;
                Mapify.LogInfo($"Built separate physical item '{FreightGuidePrefabName}' ({FreightGuideDisplayName}, {pages.Length} pages) from '{StockSchematicPrefab}'.");
                return freightGuideTemplate;
            }
            catch (Exception e)
            {
                Mapify.LogException($"Failed to build '{FreightGuidePrefabName}' template", e);
                return null;
            }
        }

        private static void ConfigureInventorySpec(
            GameObject item,
            Transform holderTransform,
            string prefabName,
            string displayName,
            string description,
            Texture coverTexture,
            Sprite icon)
        {
            var spec = item.GetComponent<InventoryItemSpec>();
            if (spec == null)
                return;

            ItemPrefabNameField?.SetValue(spec, prefabName);
            spec.NameOverride = displayName;
            spec.IsEssential = false;
            spec.ImmuneToDumpster = false;

            if (icon != null)
            {
                spec.ItemIconSprite = icon;
                spec.ItemIconSpriteSimple = icon;
                spec.ItemIconSpriteDropped = icon;
            }

            if (spec.PreviewPrefab != null && coverTexture != null)
            {
                GameObject preview = Object.Instantiate(spec.PreviewPrefab, holderTransform, false);
                preview.name = $"{prefabName}_Preview";
                foreach (Renderer renderer in preview.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer == null || renderer.sharedMaterial == null)
                        continue;
                    var mat = new Material(renderer.sharedMaterial) { name = $"{prefabName}_PreviewMat" };
                    mat.mainTexture = coverTexture;
                    renderer.sharedMaterial = mat;
                    ownedMaterials.Add(mat);
                }
                spec.PreviewPrefab = preview;
            }

            var localizer = item.GetComponent<CustomBookletLocalizer>() ?? item.AddComponent<CustomBookletLocalizer>();
            localizer.DisplayName = displayName;
            localizer.Description = description;
        }

        /// <summary>
        /// Completely removes stock <see cref="JunctionMap"/> switch touchscreens from the cloned
        /// static book templates so hovering never highlights bogus switches and
        /// <see cref="ChapterSelector"/> unambiguously finds its bookmark tab strip.
        /// </summary>
        private static void StripJunctionMaps(GameObject root)
        {
            if (root == null)
                return;

            foreach (JunctionMap map in root.GetComponentsInChildren<JunctionMap>(true))
            {
                if (map == null)
                    continue;
                if (map.junctionTouchCollider != null)
                    map.junctionTouchCollider.enabled = false;
                Transform tsTransform = TouchscreenTransformField?.GetValue(map) as Transform;
                if (tsTransform != null && tsTransform.name != "TouchscreenPagesAnchor" && tsTransform.parent?.name != "TouchscreenPagesAnchor")
                    Object.DestroyImmediate(tsTransform.gameObject);
                Object.DestroyImmediate(map);
            }
        }

        private static void RegisterSpec(GameObject template)
        {
            if (template == null)
                return;
            var spec = template.GetComponent<InventoryItemSpec>();
            List<InventoryItemSpec> catalog = Globals.G?.Items?.items;
            if (spec == null || catalog == null)
                return;
            if (!catalog.Contains(spec))
                catalog.Add(spec);
            if (!registeredSpecs.Contains(spec))
                registeredSpecs.Add(spec);
        }
    }

    internal sealed class CustomBookletLocalizer : MonoBehaviour, IInventoryItemLocalizer
    {
        public string DisplayName;
        public string Description;

        private void Awake()
        {
            var spec = GetComponent<InventoryItemSpec>();
            if (spec != null && !string.IsNullOrEmpty(DisplayName))
                spec.NameOverride = DisplayName;
        }

        public string GetNameParam() => DisplayName ?? string.Empty;
        public string GetCustomDescription() => Description ?? string.Empty;
    }
}
