using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DV.Booklets.Rendered;
using DV.CabControls;
using DV.Items;
using DV.Shops;
using HarmonyLib;
using Mapify.Core;
using Mapify.Map;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.Patches
{
    /// <summary>
    /// Replaces Derail Valley's world-specific Route Map texture when the loaded custom map
    /// ships <c>booklets/route-map.png</c> WITHOUT <c>switch-books.json</c>. When
    /// <c>switch-books.json</c> is present, the stock Route Map stays an interactive SwitchBook
    /// and the illustrated Route &amp; Freight Map is provided as a separate physical item
    /// (<see cref="CustomBookletItems.RouteMapPrefabName"/>).
    /// </summary>
    [HarmonyPatch(typeof(RuntimeRenderedStaticMaterialTexture), "Awake")]
    public static class RuntimeRenderedStaticMaterialTexture_Awake_Patch
    {
        private static bool Prefix(RuntimeRenderedStaticMaterialTexture __instance)
        {
            if (Maps.IsDefaultMap || !__instance.worldSpecific || SwitchBookRegistry.HasBooks)
                return true;
            if (__instance.worldSpecificPrefab != LevelInfo.WorldSpecificPrefabs.RouteMapRender)
                return true;

            Texture2D tex = CustomBookletStore.GetRouteMapTexture();
            if (tex == null)
                return true;

            if (__instance.renderers == null || __instance.renderers.Length == 0)
            {
                Mapify.LogWarning("RouteMap RuntimeRenderedStaticMaterialTexture has no renderers; falling back to default render.");
                return true;
            }

            string prop = string.IsNullOrEmpty(__instance.materialTextureName) ? "_MainTex" : __instance.materialTextureName;
            foreach (Renderer renderer in __instance.renderers)
            {
                if (renderer != null)
                    renderer.material.SetTexture(prop, tex);
            }

            // Disable stock vanilla JunctionMap switch hover/click colliders that don't match static PNG booklets.
            CustomBookletHoverGuard.DisableJunctionMaps(__instance.gameObject);

            // Skip vanilla RouteMapStaticRender; CustomBookletStore owns the shared texture lifetime.
            return false;
        }
    }

    /// <summary>
    /// Replaces Derail Valley's world-specific Station &amp; Industry Schematic booklet pages and
    /// chapter tabs when the loaded custom map ships <c>booklets/schematic.json</c> WITHOUT
    /// <c>switch-books.json</c>. When <c>switch-books.json</c> is present, the stock Station
    /// Booklet stays an interactive SwitchBook and the illustrated Station &amp; Industry Guide
    /// is provided as a separate physical item (<see cref="CustomBookletItems.FreightGuidePrefabName"/>).
    /// </summary>
    [HarmonyPatch(typeof(RuntimeRenderedStaticTextureBooklet), "Awake")]
    public static class RuntimeRenderedStaticTextureBooklet_Awake_Patch
    {
        private static bool Prefix(RuntimeRenderedStaticTextureBooklet __instance)
        {
            if (Maps.IsDefaultMap || !__instance.worldSpecific || SwitchBookRegistry.HasBooks)
                return true;
            if (__instance.worldSpecificPrefab != LevelInfo.WorldSpecificPrefabs.SchematicMapRender)
                return true;

            if (!CustomBookletStore.TryGetSchematicBooklet(out Texture[] pages, out IReadOnlyList<BookletChapterSpec> chapters))
                return true;

            PageBook book = __instance.pageBook != null ? __instance.pageBook : __instance.GetComponent<PageBook>();
            if (book == null)
            {
                Mapify.LogWarning("MapSchematic booklet is missing PageBook; falling back to default render.");
                return true;
            }

            if (__instance.gameObject.GetComponent<CustomStaticBookletTag>() == null)
                __instance.gameObject.AddComponent<CustomStaticBookletTag>();

            CustomBookletChapterHelper.ConfigureChapters(__instance.gameObject, chapters);
            // Disable stock vanilla JunctionMap switch hover/click colliders while keeping chapter tabs active.
            CustomBookletHoverGuard.DisableJunctionMaps(__instance.gameObject);
            book.generateOnStart = false;

            var runner = __instance.gameObject.AddComponent<CustomSchematicBookletRunner>();
            runner.Initialize(book, pages);

            // Skip vanilla 61-page MapSchematicStaticRender; CustomBookletStore owns the shared textures.
            return false;
        }
    }

    internal static class CustomBookletChapterHelper
    {
        public static void ConfigureChapters(GameObject booklet, IReadOnlyList<BookletChapterSpec> chapters)
        {
            if (booklet == null || chapters == null || chapters.Count == 0)
                return;

            var selector = booklet.GetComponent<ChapterSelector>();
            if (selector == null)
                return;

            selector.allChapters = chapters
                .Select(c => new ChapterSelector.PageBookChapter(c.StartingPage, c.EndingPage, c.AllowChapterSelector))
                .ToList();

            int selectable = chapters.Count(c => c.AllowChapterSelector);
            TouchscreenBase tabTouchscreen = FindChapterTouchscreen(booklet);
            if (tabTouchscreen != null && selectable > 0)
                tabTouchscreen.forcedGridSize = new Vector2Int(selectable, 1);
        }

        private static TouchscreenBase FindChapterTouchscreen(GameObject booklet)
        {
            TouchscreenBase[] screens = booklet.GetComponentsInChildren<TouchscreenBase>(includeInactive: true);
            foreach (TouchscreenBase screen in screens)
            {
                if (screen != null && screen.transform.parent != null && screen.transform.parent.name == "TouchscreenPagesAnchor")
                    return screen;
            }
            return screens.Length > 0 ? screens[0] : null;
        }
    }

    /// <summary>
    /// Offers the separate illustrated Route &amp; Freight Map and Station &amp; Industry Guide
    /// once per save (both new saves and existing saves on their next load) whenever the loaded
    /// custom map ships both interactive switch books and static booklets.
    /// </summary>
    [HarmonyPatch(typeof(StartingItemsController), "GetStartingItemsPrefabs")]
    public static class StartingItemsController_GetStartingItemsPrefabs_Patch
    {
        private static void Postfix(SaveGameData data, ref List<StartingItems.StartingItem> __result)
        {
            if (Maps.IsDefaultMap || !SwitchBookRegistry.HasBooks || data == null || __result == null)
                return;

            try
            {
                CustomBookletItems.EnsureRegistered();
                var existing = __result.Select(i => i.item?.ItemPrefabName).Where(n => !string.IsNullOrEmpty(n)).ToList();
                List<StartingItems.StartingItem> updated = null;

                OfferOne(
                    data,
                    ref updated,
                    __result,
                    existing,
                    CustomBookletStore.HasRouteMap,
                    CustomBookletItems.RouteMapGivenKey,
                    CustomBookletItems.RouteMapPrefabName,
                    CustomBookletItems.GetRouteMapSpec);

                OfferOne(
                    data,
                    ref updated,
                    __result,
                    existing,
                    CustomBookletStore.HasSchematicBooklet,
                    CustomBookletItems.FreightGuideGivenKey,
                    CustomBookletItems.FreightGuidePrefabName,
                    CustomBookletItems.GetFreightGuideSpec);

                if (updated != null)
                    __result = updated;
            }
            catch (Exception e)
            {
                Mapify.LogException("Failed to offer separate custom booklets in starting items", e);
            }
        }

        private static void OfferOne(
            SaveGameData data,
            ref List<StartingItems.StartingItem> updated,
            List<StartingItems.StartingItem> original,
            List<string> existingNames,
            bool assetAvailable,
            string givenKey,
            string prefabName,
            Func<InventoryItemSpec> getSpec)
        {
            bool alreadyGiven = data.GetBool(givenKey) == true;
            if (!CustomBookletGrantPolicy.ShouldOfferItem(
                    isCustomMap: true,
                    hasSwitchBooks: true,
                    assetAvailable: assetAvailable,
                    alreadyGiven: alreadyGiven,
                    startingPrefabNames: existingNames,
                    targetPrefabName: prefabName))
                return;

            InventoryItemSpec spec = getSpec();
            if (spec == null || spec.ItemPrefabName != prefabName)
                return;

            if (updated == null)
                updated = new List<StartingItems.StartingItem>(original);

            updated.Add(new StartingItems.StartingItem
            {
                item = spec,
                preferredRelativeSlot = 0,
                backpackPriority = true,
                allowDuplicates = true,
            });
            existingNames.Add(prefabName);
            data.SetBool(givenKey, true);
        }
    }

    /// <summary>
    /// Resolves <see cref="CustomBookletItems"/> prefabs at Derail Valley's saved-item and
    /// purchased-item load sites without patching <c>Resources.Load</c> globally. Chains
    /// cleanly between Realistic Firing (which rewrites <c>Resources.Load</c>) and Comms Tablet
    /// (which wraps any 1-arg <c>static Object *Load*(string)</c>).
    /// </summary>
    [HarmonyPatch]
    internal static class CustomBookletItemLoadingPatch
    {
        private static Func<string, Object> fallback1;
        private static readonly List<Func<string, int, Object>> fallback2 = new List<Func<string, int, Object>>();

        internal static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(StartingItemsController), "InstantiateItem");
            yield return AccessTools.EnumeratorMoveNext(
                AccessTools.DeclaredMethod(typeof(GlobalShopController), "InstantiatePurchasedItems"));
        }

        [HarmonyAfter("RealisticFiring")]
        [HarmonyBefore("CommsTablet")]
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
            Redirect(instructions, original);

        internal static Object LoadPrefab(string path)
        {
            if (CustomBookletItems.IsKnownPrefab(path))
                return CustomBookletItems.GetTemplate(path);
            return fallback1 != null ? fallback1(path) : Resources.Load(path);
        }

        internal static Object LoadPrefabIndexed(string path, int loaderIndex, int fallbackIndex)
        {
            if (CustomBookletItems.IsKnownPrefab(path))
                return CustomBookletItems.GetTemplate(path);
            return fallback2[fallbackIndex](path, loaderIndex);
        }

        internal static bool IsSingleArgLoader(MethodInfo method)
        {
            if (method == null || !method.IsStatic || method.IsGenericMethodDefinition || method.ReturnType != typeof(Object))
                return false;
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != 1 || parameters[0].ParameterType != typeof(string))
                return false;
            if (method.DeclaringType == typeof(Resources))
                return method.Name == nameof(Resources.Load);
            return method.Name.Contains("Load")
                && method.DeclaringType?.Assembly != typeof(CustomBookletItemLoadingPatch).Assembly
                && method.DeclaringType?.Assembly != typeof(Object).Assembly;
        }

        internal static bool IsIndexedLoader(MethodInfo method)
        {
            if (method == null || !method.IsStatic || method.IsGenericMethodDefinition || method.ReturnType != typeof(Object))
                return false;
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != 2 || parameters[0].ParameterType != typeof(string) || parameters[1].ParameterType != typeof(int))
                return false;
            return method.Name.Contains("Load")
                && method.DeclaringType?.Assembly != typeof(CustomBookletItemLoadingPatch).Assembly
                && method.DeclaringType?.Assembly != typeof(Object).Assembly;
        }

        internal static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo load1 = AccessTools.DeclaredMethod(typeof(CustomBookletItemLoadingPatch), nameof(LoadPrefab));
            MethodInfo load2 = AccessTools.DeclaredMethod(typeof(CustomBookletItemLoadingPatch), nameof(LoadPrefabIndexed));
            int redirected = 0;

            foreach (CodeInstruction instruction in instructions)
            {
                if (!(instruction.operand is MethodInfo called)
                    || (instruction.opcode != OpCodes.Call && instruction.opcode != OpCodes.Callvirt))
                {
                    yield return instruction;
                    continue;
                }

                if (IsSingleArgLoader(called))
                {
                    // Prefer wrapping a richer mod loader (e.g. RealisticFiring) over bare Resources.Load.
                    if (fallback1 == null || called.DeclaringType != typeof(Resources))
                        fallback1 = AccessTools.MethodDelegate<Func<string, Object>>(called);
                    redirected++;
                    yield return new CodeInstruction(instruction) { opcode = OpCodes.Call, operand = load1 };
                    continue;
                }

                if (IsIndexedLoader(called))
                {
                    fallback2.Add(AccessTools.MethodDelegate<Func<string, int, Object>>(called));
                    redirected++;
                    yield return new CodeInstruction(OpCodes.Ldc_I4, fallback2.Count - 1)
                        .MoveLabelsFrom(instruction)
                        .MoveBlocksFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Call, load2);
                    continue;
                }

                yield return instruction;
            }

            if (redirected == 0 && !SkinManagerCustomBookletLoadingPatch.Prepare())
            {
                string where = $"{original?.DeclaringType?.Name}.{original?.Name}";
                Mapify.LogWarning($"Custom booklet item loader found no prefab load in {where}; saved custom booklets may not reload.");
            }
        }
    }

    /// <summary>
    /// Wraps Skin Manager's replacement item loaders when Skin Manager is installed.
    /// </summary>
    [HarmonyPatch]
    internal static class SkinManagerCustomBookletLoadingPatch
    {
        private static readonly (string Type, string Method)[] Loaders =
        {
            ("SkinManagerMod.Patches.ShopPatches", "InstantiatePaintCan"),
            ("SkinManagerMod.Patches.InventoryPatches", "CustomInstantiateItem"),
        };

        private static List<MethodBase> Targets()
        {
            Assembly assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "SkinManagerMod");
            if (assembly == null)
                return new List<MethodBase>();
            return Loaders
                .Select(l => assembly.GetType(l.Type, false))
                .Select((type, i) => type == null ? null : (MethodBase)AccessTools.DeclaredMethod(type, Loaders[i].Method))
                .Where(m => m != null)
                .ToList();
        }

        internal static bool Prepare() => Targets().Count > 0;

        internal static IEnumerable<MethodBase> TargetMethods() => Targets();

        [HarmonyAfter("RealisticFiring")]
        [HarmonyBefore("CommsTablet")]
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
            CustomBookletItemLoadingPatch.Redirect(instructions, original);
    }

    /// <summary>
    /// Marker placed on physical paper booklets driven by <see cref="CustomBookletStore"/> so
    /// <see cref="SwitchBookPatches"/> leaves their chapter tabs untouched while continuing to
    /// supply interactive switch books to Comms Tablet and stock paper books.
    /// </summary>
    internal sealed class CustomStaticBookletTag : MonoBehaviour { }

    /// <summary>
    /// Generates the PageBook in Start() — after every Awake() on the booklet (including PageBook
    /// and ItemBase) has finished, even when instantiated inactive inside player inventory.
    /// </summary>
    internal sealed class CustomSchematicBookletRunner : MonoBehaviour
    {
        private PageBook book;
        private Texture[] pages;

        public void Initialize(PageBook pageBook, Texture[] pageTextures)
        {
            book = pageBook;
            pages = pageTextures;
        }

        private void Start()
        {
            if (book != null && pages != null && pages.Length > 0 && !book.PagesGenerated)
            {
                book.pageTextures = pages;
                book.Generate();
            }
            Destroy(this);
        }
    }

    /// <summary>
    /// Disables vanilla Derail Valley <see cref="JunctionMap"/> switch touchscreens and colliders
    /// on static custom PNG booklets so hovering the booklet never highlights bogus vanilla switches.
    /// Leaves <see cref="ChapterSelector"/>'s bookmark tab strip untouched.
    /// </summary>
    internal static class CustomBookletHoverGuard
    {
        private static readonly FieldInfo TouchscreenTransformField =
            AccessTools.Field(typeof(JunctionMap), "touchscreenTransform");

        public static void DisableJunctionMaps(GameObject root)
        {
            if (root == null)
                return;

            JunctionMap[] maps = root.GetComponentsInChildren<JunctionMap>(includeInactive: true);
            foreach (JunctionMap map in maps)
            {
                if (map == null)
                    continue;

                map.enabled = false;

                if (map.junctionTouchCollider != null)
                    map.junctionTouchCollider.enabled = false;

                Transform tsTransform = TouchscreenTransformField?.GetValue(map) as Transform;
                if (tsTransform != null)
                {
                    foreach (TouchscreenBase ts in tsTransform.GetComponentsInChildren<TouchscreenBase>(includeInactive: true))
                    {
                        if (ts != null)
                        {
                            ts.InteractionAllowed = false;
                            ts.enabled = false;
                        }
                    }
                    foreach (Collider col in tsTransform.GetComponentsInChildren<Collider>(includeInactive: true))
                    {
                        if (col != null)
                            col.enabled = false;
                    }
                    tsTransform.gameObject.SetActive(false);
                }
            }
        }
    }
}
