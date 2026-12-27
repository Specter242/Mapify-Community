using System;
using HarmonyLib;
using Mapify.Core;
using Mapify.Map;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    ///     Hazmat spills paint the terrain by writing the vanilla MicroSplat material's liquid and
    ///     wasteland layers (14 and 15 of 16) into an alphamap window of terrainSize / 8 pixels, one per
    ///     8 m hazmat tile. A custom map's terrain has its own layers and
    ///     alphamap resolution (512, 256 or 16): indexing layer 14 throws, a 16-pixel filler throws in
    ///     GetAlphamaps, and with 16 layers or more the paint would land on the map's own textures at a
    ///     quarter of the distance. A throw there also stalls the spill simulation in that state, every
    ///     frame. On custom maps the paint step is skipped; flow, fire, corrosion, biohazard and
    ///     radiation still run, but the ground keeps its own texture under a spill or a burn.
    /// </summary>
    [HarmonyPatch(typeof(HazmatTileManager), nameof(HazmatTileManager.PrepareTerrainPaintData))]
    public static class HazmatTileManager_PrepareTerrainPaintData_Patch
    {
        // Both callers (the simulation's paint step and save loading) go through this method, and only
        // it marks a terrain for painting, so nothing ever reaches GetAlphamaps or SetAlphamaps.
        private static bool Prefix() => Maps.IsDefaultMap;
    }

    /// <summary>
    ///     TerrainGrid raises its load and unload events inside the pass that moves the terrain ring; a
    ///     throw in a handler ends the pass before the cell is unloaded, so every later pass throws at
    ///     the same cell and the terrain stops following the player. MapLifeCycle.SetLevelInfo sizes
    ///     hazmat's records to the grid, so every coordinate has one; on custom maps a coordinate that
    ///     still has none is skipped, with one warning, rather than freezing the terrain.
    /// </summary>
    [HarmonyPatch(typeof(HazmatTileManager), nameof(HazmatTileManager.OnTerrainDataLoaded))]
    public static class HazmatTileManager_OnTerrainDataLoaded_Patch
    {
        private static bool Prefix(HazmatTileManager __instance, Vector2Int terrainGridCoords) =>
            HazmatTerrainChunks.Tracks(__instance, terrainGridCoords);
    }

    [HarmonyPatch(typeof(HazmatTileManager), nameof(HazmatTileManager.OnTerrainDataAboutToBeUnloaded))]
    public static class HazmatTileManager_OnTerrainDataAboutToBeUnloaded_Patch
    {
        private static bool Prefix(HazmatTileManager __instance, Vector2Int terrainGridCoords) =>
            HazmatTerrainChunks.Tracks(__instance, terrainGridCoords);
    }

    public static class HazmatTerrainChunks
    {
        private static bool warned;

        /// <summary>Whether hazmat has a record for this terrain, so its handler can run. True on the vanilla map.</summary>
        public static bool Tracks(HazmatTileManager manager, Vector2Int coords)
        {
            if (Maps.IsDefaultMap) return true;
            Array chunks = manager.terrainChunkDataCollection;
            if (chunks != null && chunks.Rank == 2
                && TerrainGridShape.Contains(chunks.GetLength(0), chunks.GetLength(1), coords.x, coords.y)
                && chunks.GetValue(coords.x, coords.y) != null)
                return true;
            if (!warned)
            {
                warned = true;
                string size = chunks == null ? "none" : chunks.Rank == 2 ? $"{chunks.GetLength(0)} x {chunks.GetLength(1)}" : $"rank {chunks.Rank}";
                Mapify.LogWarning($"Hazmat has no record for terrain {coords} (records: {size}); its terrain events are skipped " +
                                  $"(LevelInfo.terrainSpan {SafeLevelInfo(l => l.terrainSpan)}, splatsCount {SafeLevelInfo(l => l.splatsCount)})");
            }
            return false;
        }

        public static void Reset() => warned = false;

        private static string SafeLevelInfo(Func<LevelInfo, int> read)
        {
            LevelInfo levelInfo = DV.Utils.SingletonBehaviour<LevelInfo>.Instance;
            return levelInfo != null ? read(levelInfo).ToString() : "unset";
        }
    }
}
