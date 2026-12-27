using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DV.CabControls;
using DV.Items;
using DV.RenderTextureSystem.BookletRender;
using HarmonyLib;
using Mapify.Core;
using Mapify.Map;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Mapify.Patches
{
    /// <summary>
    /// Replaces Derail Valley's switch books (Route Map, Station Booklet, and their runtime junction
    /// data) when a custom map supplies <c>switch-books.json</c>. Runs before vanilla-only map mods
    /// so Comms Tablet, DV's paper books, and other readers see the custom map's pages and switches.
    /// </summary>
    internal static class SwitchBookPatches
    {
        private const string WrapperPath = "Template Canvas/BackgroundImage/OuterWrapper";
        private static readonly FieldInfo InteractionColliderField = AccessTools.Field(typeof(TouchscreenBase), "interactionCollider");
        private static readonly FieldInfo LocalInteractionHalfSizeField = AccessTools.Field(typeof(TouchscreenBase), "localInteractionHalfSize");

        private static bool Active => !Maps.IsDefaultMap && SwitchBookRegistry.HasBooks;

        internal sealed class Drawn : MonoBehaviour { }

        internal sealed class CustomTabs : MonoBehaviour
        {
            public int SelectableCount;
        }

        internal sealed class OwnedTabColumn : MonoBehaviour
        {
            private Sprite sprite;
            private Texture2D texture;

            public void Own(Sprite newSprite, Texture2D newTexture)
            {
                Release();
                sprite = newSprite;
                texture = newTexture;
            }

            private void OnDestroy() => Release();

            private void Release()
            {
                if (sprite != null)
                {
                    Object.Destroy(sprite);
                    sprite = null;
                }
                if (texture != null)
                {
                    Object.Destroy(texture);
                    texture = null;
                }
            }
        }

        // ---- JunctionGeneratedDataRuntime ----

        [HarmonyPatch(typeof(JunctionGeneratedDataRuntime), nameof(JunctionGeneratedDataRuntime.GetPageData))]
        [HarmonyPriority(Priority.High)]
        [HarmonyBefore("Interchanges", "CommsTablet", "DoubleTrack", "DoubleTrackMaps")]
        private static class JunctionGeneratedDataRuntime_GetPageData_Patch
        {
            private static bool Prefix(JunctionMap.JunctionMapType junctionMapType, ref JunctionGeneratedDataRuntime.JunctionPageData[] __result)
            {
                if (!Active)
                    return true;
                try
                {
                    var pages = SwitchBookRegistry.GetPageData(junctionMapType);
                    if (pages == null)
                        return true;
                    __result = pages;
                    return false;
                }
                catch (Exception error)
                {
                    Mapify.LogException("Switch books: GetPageData failed", error);
                    return true;
                }
            }
        }

        [HarmonyPatch(typeof(JunctionGeneratedDataRuntime), nameof(JunctionGeneratedDataRuntime.GetMapGridSize))]
        [HarmonyPriority(Priority.High)]
        [HarmonyBefore("Interchanges", "CommsTablet", "DoubleTrack", "DoubleTrackMaps")]
        private static class JunctionGeneratedDataRuntime_GetMapGridSize_Patch
        {
            private static bool Prefix(JunctionMap.JunctionMapType junctionMapType, ref Vector2Int __result)
            {
                if (!Active)
                    return true;
                Vector2Int size = SwitchBookRegistry.GetGridSize(junctionMapType);
                if (size.x <= 0 || size.y <= 0)
                    return true;
                __result = size;
                return false;
            }
        }

        // ---- ChapterSelector ----

        [HarmonyPatch(typeof(ChapterSelector), "Start")]
        [HarmonyPriority(Priority.High)]
        [HarmonyBefore("Interchanges", "CommsTablet", "DoubleTrack", "DoubleTrackMaps")]
        private static class ChapterSelector_Start_Patch
        {
            private static void Prefix(ChapterSelector __instance, List<ChapterSelector.PageBookChapter> ___allChapters)
            {
                if (!Active || ___allChapters == null || __instance.GetComponent<CustomTabs>() != null || __instance.GetComponent<CustomStaticBookletTag>() != null)
                    return;
                try
                {
                    JunctionMap map = __instance.GetComponent<JunctionMap>();
                    if (map == null || map.junctionMapType != JunctionMap.JunctionMapType.Station)
                        return;

                    List<ChapterSelector.PageBookChapter> chapters = SwitchBookRegistry.BuildChapters();
                    if (chapters.Count == 0)
                        return;

                    ___allChapters.Clear();
                    ___allChapters.AddRange(chapters);
                    __instance.gameObject.AddComponent<CustomTabs>().SelectableCount = chapters.Count(c => c.allowChapterSelector);
                }
                catch (Exception error)
                {
                    Mapify.LogException("Switch books: ChapterSelector.Start failed", error);
                }
            }
        }

        [HarmonyPatch(typeof(ChapterSelector), "OnTouchscreenInitialized")]
        [HarmonyPriority(Priority.High)]
        [HarmonyBefore("Interchanges", "CommsTablet", "DoubleTrack", "DoubleTrackMaps")]
        private static class ChapterSelector_OnTouchscreenInitialized_Patch
        {
            private static void Prefix(ChapterSelector __instance)
            {
                if (!Active || __instance.GetComponent<CustomStaticBookletTag>() != null)
                    return;
                try
                {
                    CustomTabs tabs = __instance.GetComponent<CustomTabs>();
                    TouchscreenBase touchscreen = __instance.BookmarksTouchscreen;
                    if (tabs == null || touchscreen == null || tabs.SelectableCount <= 0)
                        return;
                    if (touchscreen.gridSize.x == tabs.SelectableCount)
                        return;

                    BoxCollider collider = InteractionColliderField?.GetValue(touchscreen) as BoxCollider;
                    if (collider == null || collider.transform != touchscreen.transform)
                    {
                        Mapify.LogWarning("Switch books: booklet tab strip collider not on touchscreen; skipping resize");
                        return;
                    }

                    int oldCount = touchscreen.gridSize.x;
                    float sectionWidth = touchscreen.sectionSize.x;
                    Vector3 size = collider.size;
                    SwitchBookTabStripResize resize = SwitchBookTabStrip.Resize(
                        sectionWidth, oldCount, tabs.SelectableCount, touchscreen.flipHorizontalCoords, size.x, size.z);

                    size.x = resize.NewColliderSizeX;
                    collider.size = size;
                    touchscreen.gridSize = new Vector2Int(tabs.SelectableCount, touchscreen.gridSize.y);
                    touchscreen.transform.localPosition += touchscreen.transform.localRotation * new Vector3(resize.ShiftLocalX, 0f, 0f);
                    LocalInteractionHalfSizeField?.SetValue(touchscreen, new Vector2(resize.HalfSizeX, resize.HalfSizeZ));
                    Mapify.LogDebug($"Switch books: resized booklet tab strip from {oldCount} to {tabs.SelectableCount} tabs");
                }
                catch (Exception error)
                {
                    Mapify.LogException("Switch books: resizing booklet tab strip failed", error);
                }
            }
        }

        // ---- StaticPagesRender ----

        [HarmonyPatch(typeof(StaticPagesRender), "GetStaticTemplatePaperData")]
        [HarmonyPriority(Priority.High)]
        [HarmonyBefore("Interchanges", "CommsTablet", "DoubleTrack", "DoubleTrackMaps")]
        private static class StaticPagesRender_GetStaticTemplatePaperData_Patch
        {
            private static void Prefix(StaticPagesRender __instance)
            {
                if (!Active || __instance.GetComponent<Drawn>() != null)
                    return;
                try
                {
                    string name = __instance.gameObject.name;
                    if (name.StartsWith("MapSchematicStaticRender", StringComparison.Ordinal))
                        RebuildStationBooklet(__instance);
                    else if (name.StartsWith("RouteMapStaticRender", StringComparison.Ordinal))
                        RebuildRouteMap(__instance);
                    else
                        return;
                    __instance.gameObject.AddComponent<Drawn>();
                }
                catch (Exception error)
                {
                    Mapify.LogException($"Switch books: rebuilding '{__instance.gameObject.name}' failed", error);
                }
            }
        }

        private static void RebuildRouteMap(StaticPagesRender render)
        {
            SwitchBookRouteMap spec = SwitchBookRegistry.Data?.RouteMap;
            StaticPageTemplatePaper paper = render.staticPages?.FirstOrDefault();
            if (spec == null || paper == null)
                return;

            Transform wrapper = paper.transform.Find(WrapperPath);
            if (wrapper == null)
            {
                Mapify.LogWarning("Switch books: route map has no OuterWrapper");
                return;
            }

            Transform tracks = wrapper.Find("Tracks");
            Transform switches = wrapper.Find("Switches");
            Transform stations = wrapper.Find("Stations");
            if (tracks == null || switches == null || stations == null)
            {
                Mapify.LogWarning("Switch books: route map is missing Tracks/Switches/Stations containers");
                return;
            }

            var prototypes = CollectPrototypes(new[] { tracks, switches, stations });
            // Pull missing track/switch prototypes (e.g. SM-TracksEnd, SM-TracksSwitchSpread) from the station booklet render.
            GameObject schematicPrefab = LevelInfo.GetWorldSpecificPrefab(LevelInfo.WorldSpecificPrefabs.SchematicMapRender);
            StaticPagesRender schematicRender = schematicPrefab != null ? schematicPrefab.GetComponent<StaticPagesRender>() : null;
            if (schematicRender?.staticPages != null)
            {
                var smaps = schematicRender.staticPages
                    .Select(p => p != null ? p.transform.Find(WrapperPath + "/SMap") : null)
                    .Where(m => m != null);
                foreach (var kv in CollectPrototypes(smaps))
                {
                    if (!prototypes.ContainsKey(kv.Key))
                        prototypes[kv.Key] = kv.Value;
                }
            }
            GameObject badgeProto = prototypes.TryGetValue("SM-ID", out GameObject bp) ? bp : null;

            // Keep prototype clones alive off-parent while clearing the containers.
            var holder = new GameObject("[Mapify route prototypes]");
            holder.SetActive(false);
            var safeProtos = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var kv in prototypes)
                safeProtos[kv.Key] = Object.Instantiate(kv.Value, holder.transform, false);
            GameObject safeBadge = badgeProto != null ? Object.Instantiate(badgeProto, holder.transform, false) : null;

            try
            {
                ClearChildren(tracks);
                ClearChildren(switches);
                ClearChildren(stations);

                if (!string.IsNullOrWhiteSpace(spec.Title))
                    TrySetText(wrapper, "Title", spec.Title);

                int placed = 0;
                foreach (SwitchBookTile tile in spec.Tiles)
                {
                    Transform into = tile.Sprite == "SM-ID" ? stations
                        : tile.Sprite == "SM-Switch" ? switches
                        : tracks;
                    if (PlaceTile(into, tile, safeProtos, safeBadge, Color.white))
                        placed++;
                }

                RelocateRouteOverlay(wrapper, spec.Tiles);

                Mapify.LogInfo($"Switch books: rebuilt RouteMapStaticRender ({placed} tiles, {spec.Cells.Count} switches, grid {spec.Grid}x{spec.Grid})");
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }

        private static void RebuildStationBooklet(StaticPagesRender render)
        {
            SwitchBookBooklet spec = SwitchBookRegistry.Data?.Booklet;
            List<StaticPageTemplatePaper> pages = render.staticPages;
            if (spec == null || pages == null || pages.Count < 3)
                return;

            var stockStations = pages.Select(StationOfPage).Where(s => s != null).Distinct().ToList();
            Func<int, float> arrowY = FitArrowPositions(pages, stockStations);

            // Paint the custom Navigator tab column sprite from the stock texture.
            var notes = new List<string>();
            Image stockNav = pages.Select(p => p.transform.Find(WrapperPath + "/Navigator")?.GetComponent<Image>()).FirstOrDefault(i => i != null);
            Sprite customColumn = null;
            if (stockNav != null && stockStations.Count > 0)
            {
                var tabs = spec.Stations.Select(s => (s.Code, ParseColor32(s.Color))).ToList();
                customColumn = SwitchBookTabColumn.Paint(stockNav.sprite, stockStations, tabs, notes);
                if (customColumn != null)
                {
                    var owner = render.gameObject.GetComponent<OwnedTabColumn>() ?? render.gameObject.AddComponent<OwnedTabColumn>();
                    owner.Own(customColumn, customColumn.texture);
                }
            }
            foreach (string note in notes)
                Mapify.LogDebug($"Switch books: {note}");

            // Collect prototypes from all stock station pages before destroying them.
            var smaps = pages.Select(p => p.transform.Find(WrapperPath + "/SMap")).Where(m => m != null).ToList();
            var prototypes = CollectPrototypes(smaps);
            GameObject badgeProto = prototypes.TryGetValue("SM-ID", out GameObject bp) ? bp : null;
            StaticPageTemplatePaper templatePage = pages.FirstOrDefault(p => StationOfPage(p) != null);
            if (templatePage == null)
            {
                Mapify.LogWarning("Switch books: station booklet has no stock station page to clone");
                return;
            }

            var holder = new GameObject("[Mapify booklet prototypes]");
            holder.SetActive(false);
            var safeProtos = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var kv in prototypes)
                safeProtos[kv.Key] = Object.Instantiate(kv.Value, holder.transform, false);
            GameObject safeBadge = badgeProto != null ? Object.Instantiate(badgeProto, holder.transform, false) : null;
            GameObject safePageTemplate = Object.Instantiate(templatePage.gameObject, holder.transform, false);

            try
            {
                Transform pageParent = templatePage.transform.parent;
                var kept = new List<StaticPageTemplatePaper>();
                // Keep [Cover] and [Legend] (indices 0 and 1).
                for (int i = 0; i < Math.Min(2, pages.Count); i++)
                {
                    kept.Add(pages[i]);
                    if (customColumn != null)
                    {
                        Image nav = pages[i].transform.Find(WrapperPath + "/Navigator")?.GetComponent<Image>();
                        if (nav != null) nav.sprite = customColumn;
                    }
                }

                // Destroy old stock station pages (indices >= 2).
                for (int i = 2; i < pages.Count; i++)
                {
                    if (pages[i] != null)
                        Object.DestroyImmediate(pages[i].gameObject);
                }

                int totalTiles = 0;
                int totalSwitches = 0;
                for (int sIdx = 0; sIdx < spec.Stations.Count; sIdx++)
                {
                    SwitchBookStation station = spec.Stations[sIdx];
                    Color32 stationColor32 = ParseColor32(station.Color);
                    Color stationColor = stationColor32;
                    Color headerTextColor = SwitchBookColor.UseWhiteText(stationColor32.r, stationColor32.g, stationColor32.b)
                        ? Color.white
                        : new Color(0.08f, 0.08f, 0.08f, 1f);
                    Color subtitleTextColor = new Color(0.10f, 0.10f, 0.10f, 1f);
                    foreach (SwitchBookPage page in station.Pages)
                    {
                        GameObject copy = Object.Instantiate(safePageTemplate, pageParent, false);
                        copy.name = $"[{station.Code}-{page.YardId}]";
                        copy.SetActive(false);

                        Transform wrapper = copy.transform.Find(WrapperPath);
                        if (wrapper != null)
                        {
                            TrySetText(wrapper, "Text-StationName", station.Name ?? station.Code, headerTextColor);
                            TrySetText(wrapper, "Text-StationID", station.Code, headerTextColor);
                            Image yardBg = wrapper.Find("YardIDBg")?.GetComponent<Image>();
                            Color yardTextColor = yardBg != null
                                ? (SwitchBookColor.UseWhiteText(((Color32)yardBg.color).r, ((Color32)yardBg.color).g, ((Color32)yardBg.color).b)
                                    ? Color.white
                                    : new Color(0.08f, 0.08f, 0.08f, 1f))
                                : headerTextColor;
                            TrySetText(wrapper, "Text-YardID", page.YardId, yardTextColor);
                            TrySetText(wrapper, "Text-YardType", page.YardType ?? "", subtitleTextColor);

                            Image header = wrapper.Find("StationBg")?.GetComponent<Image>();
                            if (header != null)
                                header.color = stationColor;

                            if (customColumn != null)
                            {
                                Image nav = wrapper.Find("Navigator")?.GetComponent<Image>();
                                if (nav != null)
                                    nav.sprite = customColumn;
                            }

                            if (arrowY != null && wrapper.Find("Arrow") is RectTransform pointer)
                                pointer.anchoredPosition = new Vector2(pointer.anchoredPosition.x, arrowY(sIdx));

                            Transform smap = wrapper.Find("SMap");
                            if (smap != null)
                            {
                                ClearChildren(smap);
                                foreach (SwitchBookTile tile in page.Tiles)
                                {
                                    if (PlaceTile(smap, tile, safeProtos, safeBadge, stationColor))
                                        totalTiles++;
                                }
                            }
                        }

                        totalSwitches += page.Cells?.Count ?? 0;
                        kept.Add(copy.GetComponent<StaticPageTemplatePaper>());
                    }
                }

                pages.Clear();
                pages.AddRange(kept);
                Mapify.LogInfo($"Switch books: rebuilt MapSchematicStaticRender ({spec.Stations.Count} stations, {pages.Count} total pages, {totalTiles} tiles, {totalSwitches} switch cells)");
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }

        private static string StationOfPage(StaticPageTemplatePaper page)
        {
            string n = page != null ? page.gameObject.name : "";
            int dash = n.LastIndexOf('-');
            return n.StartsWith("[", StringComparison.Ordinal) && dash > 1 ? n.Substring(1, dash - 1) : null;
        }

        private static Func<int, float> FitArrowPositions(List<StaticPageTemplatePaper> pages, List<string> stations)
        {
            var points = new List<(int Tab, float Y)>();
            for (int i = 0; i < stations.Count; i++)
            {
                StaticPageTemplatePaper first = pages.FirstOrDefault(p => StationOfPage(p) == stations[i]);
                if (first != null && first.transform.Find(WrapperPath + "/Arrow") is RectTransform rt)
                    points.Add((i, rt.anchoredPosition.y));
            }
            if (points.Count < 2)
                return null;
            double n = points.Count;
            double sx = points.Sum(p => p.Tab);
            double sy = points.Sum(p => p.Y);
            double sxx = points.Sum(p => (double)p.Tab * p.Tab);
            double sxy = points.Sum(p => p.Tab * (double)p.Y);
            double denom = n * sxx - sx * sx;
            if (Math.Abs(denom) < 1e-9)
                return null;
            float b = (float)((n * sxy - sx * sy) / denom);
            float a = (float)((sy - b * sx) / n);
            return k => a + b * k;
        }

        private static Dictionary<string, GameObject> CollectPrototypes(IEnumerable<Transform> containers)
        {
            var result = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (Transform container in containers)
            {
                if (container == null) continue;
                foreach (Transform child in container)
                {
                    string sprite = child.GetComponent<Image>()?.sprite?.name;
                    if (!string.IsNullOrEmpty(sprite) && !result.ContainsKey(sprite))
                        result[sprite] = child.gameObject;
                }
            }
            return result;
        }

        private static void ClearChildren(Transform container)
        {
            for (int i = container.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(container.GetChild(i).gameObject);
        }

        private static bool PlaceTile(
            Transform into,
            SwitchBookTile tile,
            Dictionary<string, GameObject> prototypes,
            GameObject badgeProto,
            Color defaultColor)
        {
            GameObject proto = tile.Sprite == "SM-ID" && badgeProto != null
                ? badgeProto
                : prototypes.TryGetValue(tile.Sprite, out GameObject p) ? p : null;
            if (proto == null)
            {
                Mapify.LogWarning($"Switch books: no stock prototype for sprite '{tile.Sprite}'");
                return false;
            }

            GameObject go = Object.Instantiate(proto, into, false);
            go.name = $"Mapify_{tile.Sprite}";
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = new Vector2(tile.X, tile.Y);
            rt.localRotation = Quaternion.Euler(0f, 0f, tile.Rot);
            rt.localScale = new Vector3(tile.ScaleX, tile.ScaleY, 1f);
            go.SetActive(true);

            if (tile.Sprite == "SM-ID")
            {
                Color32 fill = !string.IsNullOrEmpty(tile.Color) ? ParseColor32(tile.Color) : (Color32)defaultColor;
                ConfigureBadge(go.transform, tile.Text ?? "", tile.BadgeType, tile.BadgeTextColor, fill);
                Image image = go.GetComponent<Image>();
                if (image != null)
                    image.color = fill;
            }
            else if (!string.IsNullOrEmpty(tile.Color))
            {
                Image image = go.GetComponent<Image>();
                if (image != null)
                    image.color = ParseColor32(tile.Color);
            }

            return true;
        }

        private static void ConfigureBadge(Transform badge, string text, string badgeType, string textColor, Color32 fill)
        {
            bool useWhite = !string.IsNullOrWhiteSpace(textColor)
                ? string.Equals(textColor, "white", StringComparison.OrdinalIgnoreCase)
                : SwitchBookColor.UseWhiteText(fill.r, fill.g, fill.b);
            string idName = useWhite ? "text-ID-White" : "text-ID-Black";
            string twoDigitName = useWhite ? "text-2digit-White" : "text-2digit-Black";
            string typeName = !string.IsNullOrWhiteSpace(badgeType) ? "Type-" + badgeType.Trim().ToUpperInvariant() : null;

            bool hasTwoDigitChild = badge.Find(twoDigitName) != null;
            bool splitTwoDigits = typeName != null && hasTwoDigitChild && text.Length == 2 && char.IsDigit(text[0]) && char.IsDigit(text[1]);

            string firstDigit = splitTwoDigits ? text.Substring(0, 1) : "";
            string mainText = splitTwoDigits ? text.Substring(1) : text;

            bool matchedIdChild = false;
            foreach (Transform child in badge)
            {
                string n = child.name;
                if (n == idName)
                {
                    child.gameObject.SetActive(true);
                    SetTextOn(child, mainText);
                    matchedIdChild = true;
                }
                else if (splitTwoDigits && n == twoDigitName)
                {
                    child.gameObject.SetActive(true);
                    SetTextOn(child, firstDigit);
                }
                else if (typeName != null && string.Equals(n, typeName, StringComparison.Ordinal))
                {
                    child.gameObject.SetActive(true);
                }
                else
                {
                    child.gameObject.SetActive(false);
                }
            }

            if (!matchedIdChild)
            {
                // Fallback if the cloned stock badge uses the opposite text color child name.
                foreach (Transform child in badge)
                {
                    if (child.name.StartsWith("text-ID", StringComparison.Ordinal))
                    {
                        child.gameObject.SetActive(true);
                        SetTextOn(child, mainText);
                        break;
                    }
                }
            }

            // Widen multi-character industry/interchange badges
            // so their text renders crisp and single-line instead of shrinking inside a 2-char pill.
            if (typeName == null && mainText.Length > 3 && badge is RectTransform badgeRt)
            {
                float factor = Mathf.Min(2.5f, 1f + (mainText.Length - 3) * 0.26f);
                badgeRt.sizeDelta = new Vector2(badgeRt.sizeDelta.x * factor, badgeRt.sizeDelta.y);
                foreach (Transform child in badge)
                {
                    if (!child.gameObject.activeSelf)
                        continue;
                    if (child is RectTransform childRt)
                        childRt.sizeDelta = new Vector2(childRt.sizeDelta.x * factor, childRt.sizeDelta.y);
                    TMP_Text tmp = child.GetComponent<TMP_Text>();
                    if (tmp != null)
                        tmp.textWrappingMode = TextWrappingModes.NoWrap;
                }
            }
        }

        private static void RelocateRouteOverlay(Transform wrapper, List<SwitchBookTile> tiles)
        {
            if (wrapper == null || tiles == null || tiles.Count == 0)
                return;

            string[] overlayNames = { "Title", "Info", "LogoDV" };
            var overlays = new List<RectTransform>();
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;

            foreach (string name in overlayNames)
            {
                if (!(wrapper.Find(name) is RectTransform rt) || !rt.gameObject.activeSelf)
                    continue;
                overlays.Add(rt);
                Rect rect = rt.rect;
                Vector3 p0 = wrapper.InverseTransformPoint(rt.TransformPoint(new Vector3(rect.xMin, rect.yMin, 0f)));
                Vector3 p1 = wrapper.InverseTransformPoint(rt.TransformPoint(new Vector3(rect.xMax, rect.yMax, 0f)));
                minX = Math.Min(minX, Math.Min(p0.x, p1.x));
                minY = Math.Min(minY, Math.Min(p0.y, p1.y));
                maxX = Math.Max(maxX, Math.Max(p0.x, p1.x));
                maxY = Math.Max(maxY, Math.Max(p0.y, p1.y));
            }

            if (overlays.Count == 0 || maxX <= minX || maxY <= minY)
                return;

            var tileCenters = new List<(float X, float Y)>(tiles.Count);
            foreach (SwitchBookTile t in tiles)
                tileCenters.Add((t.X, t.Y));

            (float dx, float dy) = SwitchBookLayout.ChooseRouteOverlayShift(minX, minY, maxX, maxY, tileCenters);
            if (Math.Abs(dx) < 1f && Math.Abs(dy) < 1f)
                return;

            var delta = new Vector3(dx, dy, 0f);
            foreach (RectTransform rt in overlays)
                rt.localPosition += delta;

            Mapify.LogInfo($"Switch books: relocated RouteMap Title/Info/LogoDV block by ({dx:F0}, {dy:F0}) into track-free area");
        }

        private static void TrySetText(Transform wrapper, string name, string text, Color? color = null)
        {
            Transform t = wrapper.Find(name);
            if (t != null)
                SetTextOn(t, text, color);
        }

        private static void SetTextOn(Transform t, string text, Color? color = null)
        {
            foreach (var l in t.GetComponents<DV.Localization.Localize>())
                Object.DestroyImmediate(l);
            foreach (var l in t.GetComponents<I2.Loc.Localize>())
                Object.DestroyImmediate(l);
            TMP_Text tmp = t.GetComponent<TMP_Text>();
            if (tmp == null)
                return;
            float size = tmp.fontSize;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMax = size;
            tmp.fontSizeMin = Mathf.Max(6f, size * 0.4f);
            tmp.text = text;
            if (color.HasValue)
                tmp.color = color.Value;
        }

        // ---- JunctionMap clickable sub-page links ----

        private static void ApplyStationValidSections(
            TouchscreenBase touchscreen,
            HashSet<Vector2Int>[] touchableSections,
            int page,
            bool requiredLicenseAcquired)
        {
            if (touchscreen == null || touchableSections == null || page < 0 || page >= touchableSections.Length)
                return;
            if (requiredLicenseAcquired)
            {
                touchscreen.validSections = touchableSections[page];
                if (!touchscreen.gameObject.activeSelf)
                    touchscreen.gameObject.SetActive(true);
                return;
            }
            var linksOnly = new HashSet<Vector2Int>(SwitchBookRegistry.GetStationLinkCoords(page));
            touchscreen.validSections = linksOnly;
            // Match vanilla JunctionMap.Start: leave the touchscreen active until TouchscreenBase.Initialize()
            // finishes (DeactivateTouchscreen runs on Initialized) so ItemBase registers it and Initialize()
            // completes without being aborted by SetActive(false) on frame 0.
            if (linksOnly.Count > 0)
            {
                if (!touchscreen.gameObject.activeSelf)
                    touchscreen.gameObject.SetActive(true);
            }
            else if (touchscreen.IsInitialized)
            {
                touchscreen.gameObject.SetActive(false);
            }
        }

        [HarmonyPatch(typeof(JunctionMap), "Start")]
        private static class JunctionMap_Start_Patch
        {
            private static void Postfix(
                JunctionMap __instance,
                HashSet<Vector2Int>[] ___touchableSections,
                TouchscreenBase ___touchscreen,
                int ___currentPage,
                bool ___requiredLicenseAcquired)
            {
                if (!Active || __instance.junctionMapType != JunctionMap.JunctionMapType.Station || !SwitchBookRegistry.HasAnyStationLinks)
                    return;
                if (___touchableSections == null || ___touchscreen == null)
                    return;

                for (int page = 0; page < ___touchableSections.Length; page++)
                {
                    if (___touchableSections[page] == null)
                        continue;
                    foreach (Vector2Int coord in SwitchBookRegistry.GetStationLinkCoords(page))
                        ___touchableSections[page].Add(coord);
                }

                ApplyStationValidSections(___touchscreen, ___touchableSections, ___currentPage, ___requiredLicenseAcquired);
            }
        }

        [HarmonyPatch(typeof(JunctionMap), "DeactivateTouchscreen")]
        private static class JunctionMap_DeactivateTouchscreen_Patch
        {
            private static bool Prefix(
                JunctionMap __instance,
                TouchscreenBase ___touchscreen,
                HashSet<Vector2Int>[] ___touchableSections,
                int ___currentPage,
                bool ___requiredLicenseAcquired)
            {
                if (!Active || __instance.junctionMapType != JunctionMap.JunctionMapType.Station || !SwitchBookRegistry.HasAnyStationLinks)
                    return true;
                if (___touchscreen == null)
                    return true;
                ApplyStationValidSections(___touchscreen, ___touchableSections, ___currentPage, ___requiredLicenseAcquired);
                return false;
            }
        }

        [HarmonyPatch(typeof(JunctionMap), "OnPageFlipped")]
        private static class JunctionMap_OnPageFlipped_Patch
        {
            private static void Postfix(
                JunctionMap __instance,
                int page,
                TouchscreenBase ___touchscreen,
                HashSet<Vector2Int>[] ___touchableSections,
                JunctionSwitcher ___junctionSwitcher,
                bool ___requiredLicenseAcquired)
            {
                if (!Active || __instance.junctionMapType != JunctionMap.JunctionMapType.Station || !SwitchBookRegistry.HasAnyStationLinks)
                    return;
                // JunctionMap.Start() invokes OnPageFlipped() before checking LicenseManager and setting
                // requiredLicenseAcquired (and before adding JunctionSwitcher). Defer to Start's Postfix
                // so we never deactivate the touchscreen on frame 0 when the player actually owns Dispatcher1.
                if (___junctionSwitcher == null)
                    return;
                ApplyStationValidSections(___touchscreen, ___touchableSections, page, ___requiredLicenseAcquired);
            }
        }

        [HarmonyPatch(typeof(JunctionMap), "OnGeneralLicenseAcquired")]
        private static class JunctionMap_OnGeneralLicenseAcquired_Patch
        {
            private static void Postfix(
                JunctionMap __instance,
                TouchscreenBase ___touchscreen,
                HashSet<Vector2Int>[] ___touchableSections,
                int ___currentPage,
                bool ___requiredLicenseAcquired)
            {
                if (!Active || __instance.junctionMapType != JunctionMap.JunctionMapType.Station || !SwitchBookRegistry.HasAnyStationLinks)
                    return;
                if (___requiredLicenseAcquired)
                    ApplyStationValidSections(___touchscreen, ___touchableSections, ___currentPage, true);
            }
        }

        [HarmonyPatch(typeof(JunctionMap), "OnTouched")]
        private static class JunctionMap_OnTouched_Patch
        {
            private static bool Prefix(JunctionMap __instance, Vector2Int coord, int ___currentPage, bool ___requiredLicenseAcquired)
            {
                if (!Active || __instance.junctionMapType != JunctionMap.JunctionMapType.Station)
                    return true;
                if (SwitchBookRegistry.TryGetStationLink(___currentPage, coord, out _))
                    return false;
                return ___requiredLicenseAcquired;
            }
        }

        [HarmonyPatch(typeof(JunctionMap), "OnUntouched")]
        private static class JunctionMap_OnUntouched_Patch
        {
            private static bool Prefix(JunctionMap __instance, Vector2Int coord, int ___currentPage, bool ___requiredLicenseAcquired)
            {
                if (!Active || __instance.junctionMapType != JunctionMap.JunctionMapType.Station)
                    return true;
                if (SwitchBookRegistry.TryGetStationLink(___currentPage, coord, out _))
                    return false;
                return ___requiredLicenseAcquired;
            }
        }

        [HarmonyPatch(typeof(JunctionMap), "OnPressed")]
        private static class JunctionMap_OnPressed_Patch
        {
            private static bool Prefix(
                JunctionMap __instance,
                Vector2Int coord,
                int ___currentPage,
                PageBook ___pageBook,
                bool ___requiredLicenseAcquired)
            {
                if (!Active || __instance.junctionMapType != JunctionMap.JunctionMapType.Station)
                    return true;
                if (SwitchBookRegistry.TryGetStationLink(___currentPage, coord, out SwitchBookPageLink link))
                {
                    if (___pageBook != null && link.TargetPage >= 0 && link.TargetPage < ___pageBook.PageNum)
                        ___pageBook.FlipTo(link.TargetPage);
                    return false;
                }
                return ___requiredLicenseAcquired;
            }
        }

        private static Color32 ParseColor32(string hex)
        {
            if (SwitchBookColor.TryParseHex(hex, out byte r, out byte g, out byte b, out byte a))
                return new Color32(r, g, b, a);
            return new Color32(255, 255, 255, 255);
        }
    }
}
