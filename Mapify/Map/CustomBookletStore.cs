using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mapify.Core;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.Map
{
    /// <summary>
    /// Loads and caches optional custom Route Map and Station/Industry Schematic Booklet textures
    /// from <c>&lt;mapDir&gt;/booklets/</c> for the currently loaded custom map, freeing all GPU
    /// textures cleanly on map unload.
    /// </summary>
    public static class CustomBookletStore
    {
        private sealed class RawManifest
        {
            [JsonProperty("routeMap")]
            public string RouteMap { get; set; }

            [JsonProperty("schematicPages")]
            public List<string> SchematicPages { get; set; }

            [JsonProperty("chapters")]
            public List<RawChapter> Chapters { get; set; }
        }

        private sealed class RawChapter
        {
            [JsonProperty("startingPage")]
            public int StartingPage { get; set; }

            [JsonProperty("endingPage")]
            public int EndingPage { get; set; }

            [JsonProperty("allowChapterSelector")]
            public bool AllowChapterSelector { get; set; }
        }

        private static string loadedMapName;
        private static CustomBookletManifest manifest;
        private static Texture2D routeMapTexture;
        private static Texture[] schematicTextures;
        private static Texture2D coverIconTexture;
        private static Sprite routeMapIconSprite;
        private static Sprite schematicCoverIconSprite;
        private static bool routeMapAttempted;
        private static bool schematicAttempted;
        private static bool coverIconAttempted;

        public static bool HasRouteMap
        {
            get
            {
                if (Maps.IsDefaultMap)
                    return false;
                EnsureManifest();
                return manifest != null && manifest.HasRouteMap;
            }
        }

        public static bool HasSchematicBooklet
        {
            get
            {
                if (Maps.IsDefaultMap)
                    return false;
                EnsureManifest();
                return manifest != null && manifest.HasSchematicBooklet;
            }
        }

        public static Texture2D GetRouteMapTexture()
        {
            if (Maps.IsDefaultMap)
                return null;

            EnsureManifest();
            if (manifest == null || !manifest.HasRouteMap)
                return null;

            if (!routeMapAttempted)
            {
                routeMapAttempted = true;
                routeMapTexture = LoadTexture(manifest.RouteMapPath, "route map");
                if (routeMapTexture != null)
                    Mapify.LogInfo($"Loaded custom route map ({routeMapTexture.width}x{routeMapTexture.height}) from '{manifest.RouteMapPath}'");
            }
            return routeMapTexture;
        }

        public static bool TryGetSchematicBooklet(out Texture[] pages, out IReadOnlyList<BookletChapterSpec> chapters)
        {
            pages = null;
            chapters = null;
            if (Maps.IsDefaultMap)
                return false;

            EnsureManifest();
            if (manifest == null || !manifest.HasSchematicBooklet)
                return false;

            if (!schematicAttempted)
            {
                schematicAttempted = true;
                var loaded = new Texture[manifest.SchematicPagePaths.Count];
                bool ok = true;
                for (int i = 0; i < manifest.SchematicPagePaths.Count; i++)
                {
                    Texture2D tex = LoadTexture(manifest.SchematicPagePaths[i], $"schematic page {i}");
                    if (tex == null)
                    {
                        ok = false;
                        break;
                    }
                    loaded[i] = tex;
                }

                if (ok)
                {
                    schematicTextures = loaded;
                    Mapify.LogInfo($"Loaded custom station/industry schematic booklet ({loaded.Length} pages, {manifest.SelectableChapterCount} selectable tabs)");
                }
                else
                {
                    foreach (Texture t in loaded)
                    {
                        if (t != null)
                            Object.Destroy(t);
                    }
                }
            }

            if (schematicTextures == null)
                return false;

            pages = schematicTextures;
            chapters = manifest.Chapters;
            return true;
        }

        public static Sprite GetRouteMapIconSprite()
        {
            if (routeMapIconSprite != null)
                return routeMapIconSprite;
            Texture2D tex = GetRouteMapTexture();
            if (tex == null)
                return null;
            routeMapIconSprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            routeMapIconSprite.name = "Mapify_RouteMapIcon";
            return routeMapIconSprite;
        }

        /// <summary>
        /// Upright 128×128 inventory icon rotated 90° CW from the landscape cover page
        /// (stored rotated 90° CCW for <c>PageBook</c>).
        /// </summary>
        public static Sprite GetSchematicCoverIconSprite()
        {
            if (schematicCoverIconSprite != null)
                return schematicCoverIconSprite;
            if (Maps.IsDefaultMap || coverIconAttempted)
                return null;
            EnsureManifest();
            if (manifest == null || !manifest.HasSchematicBooklet || manifest.SchematicPagePaths.Count == 0)
                return null;

            coverIconAttempted = true;
            string coverPath = manifest.SchematicPagePaths[0];
            try
            {
                byte[] bytes = File.ReadAllBytes(coverPath);
                var src = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                try
                {
                    if (!ImageConversion.LoadImage(src, bytes, markNonReadable: false))
                        return null;
                    const int iconSize = 128;
                    int sw = src.width;
                    int sh = src.height;
                    // Source page_00.png is rotated 90° CCW (portrait sw x sh); rotating 90° CW yields upright (sh x sw).
                    int uw = sh;
                    int uh = sw;
                    float scale = Math.Min((float)iconSize / uw, (float)iconSize / uh);
                    int drawW = Math.Max(1, Mathf.RoundToInt(uw * scale));
                    int drawH = Math.Max(1, Mathf.RoundToInt(uh * scale));
                    int ox = (iconSize - drawW) / 2;
                    int oy = (iconSize - drawH) / 2;

                    Color32[] srcPixels = src.GetPixels32();
                    var dstPixels = new Color32[iconSize * iconSize];
                    for (int dy = 0; dy < drawH; dy++)
                    {
                        float v = (dy + 0.5f) / drawH; // 0 = bottom, 1 = top in upright space
                        for (int dx = 0; dx < drawW; dx++)
                        {
                            float u = (dx + 0.5f) / drawW; // 0 = left, 1 = right in upright space
                            // 90° CW from CCW-rotated texture: upright (u, v) -> src (1 - v, u)
                            int sx = Mathf.Clamp((int)((1f - v) * sw), 0, sw - 1);
                            int sy = Mathf.Clamp((int)(u * sh), 0, sh - 1);
                            dstPixels[(oy + dy) * iconSize + (ox + dx)] = srcPixels[sy * sw + sx];
                        }
                    }

                    coverIconTexture = new Texture2D(iconSize, iconSize, TextureFormat.RGBA32, mipChain: false)
                    {
                        name = "Mapify_FreightGuideIconTex",
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear,
                    };
                    coverIconTexture.SetPixels32(dstPixels);
                    coverIconTexture.Apply(false, true);
                    schematicCoverIconSprite = Sprite.Create(coverIconTexture, new Rect(0f, 0f, iconSize, iconSize), new Vector2(0.5f, 0.5f), 100f);
                    schematicCoverIconSprite.name = "Mapify_FreightGuideIcon";
                    return schematicCoverIconSprite;
                }
                finally
                {
                    Object.Destroy(src);
                }
            }
            catch (Exception e)
            {
                Mapify.LogWarning($"Failed to build Freight Guide inventory icon from '{coverPath}': {e.Message}");
                return null;
            }
        }

        public static void Clear()
        {
            if (routeMapIconSprite != null)
                Object.Destroy(routeMapIconSprite);
            routeMapIconSprite = null;

            if (schematicCoverIconSprite != null)
                Object.Destroy(schematicCoverIconSprite);
            schematicCoverIconSprite = null;

            if (coverIconTexture != null)
                Object.Destroy(coverIconTexture);
            coverIconTexture = null;

            if (routeMapTexture != null)
                Object.Destroy(routeMapTexture);
            routeMapTexture = null;

            if (schematicTextures != null)
            {
                foreach (Texture t in schematicTextures)
                {
                    if (t != null)
                        Object.Destroy(t);
                }
                schematicTextures = null;
            }

            manifest = null;
            loadedMapName = null;
            routeMapAttempted = false;
            schematicAttempted = false;
            coverIconAttempted = false;
        }

        private static void EnsureManifest()
        {
            string currentName;
            try
            {
                currentName = Maps.LoadedMap.name;
            }
            catch (InvalidOperationException)
            {
                return;
            }

            if (manifest != null && string.Equals(loadedMapName, currentName, StringComparison.Ordinal))
                return;

            Clear();
            loadedMapName = currentName;

            string bookletsDir;
            try
            {
                bookletsDir = Maps.GetMapAsset(CustomBooklets.BookletsSubdir);
            }
            catch (Exception e)
            {
                Mapify.LogWarning($"Unable to locate booklets folder for map '{currentName}': {e.Message}");
                manifest = CustomBookletManifest.Empty;
                return;
            }

            string mapDir = Path.GetDirectoryName(bookletsDir);
            if (!Directory.Exists(bookletsDir))
            {
                manifest = CustomBookletManifest.Empty;
                return;
            }

            RawManifest raw = null;
            string manifestPath = Path.Combine(bookletsDir, CustomBooklets.ManifestFile);
            if (File.Exists(manifestPath))
            {
                try
                {
                    raw = JsonConvert.DeserializeObject<RawManifest>(File.ReadAllText(manifestPath));
                }
                catch (Exception e)
                {
                    Mapify.LogError($"Failed to parse custom booklet manifest '{manifestPath}': {e.Message}");
                }
            }

            List<BookletChapterSpec> chapters = raw?.Chapters?
                .Select(c => new BookletChapterSpec(c.StartingPage, c.EndingPage, c.AllowChapterSelector))
                .ToList();

            manifest = CustomBooklets.Resolve(
                mapDir,
                raw?.RouteMap,
                raw?.SchematicPages,
                chapters,
                Mapify.LogWarning);
        }

        private static Texture2D LoadTexture(string path, string label)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true);
                if (!ImageConversion.LoadImage(tex, bytes, markNonReadable: true))
                {
                    Object.Destroy(tex);
                    Mapify.LogError($"Failed to decode custom {label} image '{path}'");
                    return null;
                }
                tex.name = $"Mapify_{Path.GetFileNameWithoutExtension(path)}";
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.anisoLevel = 4;
                tex.mipMapBias = -0.7f;
                return tex;
            }
            catch (Exception e)
            {
                Mapify.LogException($"Failed to load custom {label} image '{path}'", e);
                return null;
            }
        }
    }
}
