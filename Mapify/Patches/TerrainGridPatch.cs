// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DV.TerrainSystem;
using HarmonyLib;
using Mapify.Map;
using Mapify.SceneInitializers.Terrain;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    ///     Unity can't find the "Nature/Terrain/Standard" shader when loading, so we replace it with the "Standard" shader.
    ///     This material gets replaced anyways, so this just prevents an exception.
    /// </summary>
    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.Awake))]
    public static class TerrainGrid_Awake_Patch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction code in instructions)
            {
                if (code.opcode == OpCodes.Ldstr && code.operand as string == "Nature/Terrain/Standard")
                    code.operand = "Standard";
                yield return code;
            }
        }
    }

    /// <summary>
    ///     Stock TerrainGrid.UpdateWorld unloads every outgoing tile and displays every incoming tile
    ///     (including synchronous PhysX TerrainCollider heightfield bakes and GPU heightmap/splatmap
    ///     uploads) in a single frame when Vegetation Studio is disabled, causing 90-105 ms hitches on
    ///     every ring boundary crossing. On custom maps, pace unloads and displays to 1 tile per frame
    ///     once the loading screen finishes while keeping initial world load unthrottled.
    /// </summary>
    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.UpdateWorld))]
    public static class TerrainGrid_UpdateWorld_Patch
    {
        private static readonly FieldInfo TerrainsAboutToBeMovedField = AccessTools.Field(typeof(TerrainGrid), "TerrainsAboutToBeMoved");
        private static readonly FieldInfo TerrainsMovedField = AccessTools.Field(typeof(TerrainGrid), "TerrainsMoved");
        private static readonly FieldInfo TerrainDataAboutToBeUnloadedField = AccessTools.Field(typeof(TerrainGrid), "TerrainDataAboutToBeUnloaded");
        private static readonly FieldInfo TerrainDataLoadedField = AccessTools.Field(typeof(TerrainGrid), "TerrainDataLoaded");
        private static readonly List<TerrainGrid.GridCell> UnloadScratch = new List<TerrainGrid.GridCell>(16);
        private static readonly List<TerrainGrid.GridCell> DisplayScratch = new List<TerrainGrid.GridCell>(16);

        private static bool Prefix(TerrainGrid __instance, ref IEnumerator __result)
        {
            if (Maps.IsDefaultMap || Maps.LoadedMap == null || __instance.addToVegetationStudio)
                return true;
            __result = PacedUpdateWorld(__instance);
            return false;
        }

        private static IEnumerator PacedUpdateWorld(TerrainGrid grid)
        {
            if (grid.queue.Count > 0 || grid.inProgress.Count > 0)
                throw new InvalidOperationException("Only call this when loading is not in progress");

            bool pace = !LoadingScreenManager.IsLoading;
            List<TerrainGrid.GridCell> toUnload = UnloadScratch;
            List<TerrainGrid.GridCell> toDisplay = DisplayScratch;
            toUnload.Clear();
            toDisplay.Clear();

            grid.tempCells.Clear();
            grid.GetActiveCellsOutsideRegion(grid.targetCoord.Value, grid.tempCells);
            foreach (TerrainGrid.GridCell cell in grid.tempCells)
                toUnload.Add(cell);

            ((Action)TerrainsAboutToBeMovedField?.GetValue(grid))?.Invoke();

            var unloadedEvt = (TerrainDataLoadedStateChangedDelegate)TerrainDataAboutToBeUnloadedField?.GetValue(null);
            for (int i = 0; i < toUnload.Count; i++)
            {
                TerrainGrid.GridCell cell = toUnload[i];
                TerrainGrid.LoadingStatus status = cell.GetStatus();
                bool wasDisplayed = status == TerrainGrid.LoadingStatus.Displayed;
                if (status == TerrainGrid.LoadingStatus.Loaded || wasDisplayed)
                    unloadedEvt?.Invoke(cell.terrainInfo.terrainData, cell.coord);
                cell.Unload();
                if (pace && wasDisplayed)
                    yield return null;
            }

            grid.tempCells.Clear();
            grid.GetCellsInRegion(grid.targetCoord.Value, grid.tempCells);
            foreach (TerrainGrid.GridCell cell in grid.tempCells)
            {
                if (cell.GetStatus() != TerrainGrid.LoadingStatus.Displayed)
                    toDisplay.Add(cell);
            }

            var loadedEvt = (TerrainDataLoadedStateChangedDelegate)TerrainDataLoadedField?.GetValue(null);
            for (int i = 0; i < toDisplay.Count; i++)
            {
                TerrainGrid.GridCell cell = toDisplay[i];
                if (cell.GetStatus() == TerrainGrid.LoadingStatus.Displayed)
                    continue;
                cell.DisplayTerrain(grid.ToWorldPosition(cell.coord));
                if (cell.terrain != null)
                    TerrainLodTuning.ApplyImmediate(cell.terrain);
                loadedEvt?.Invoke(cell.terrainInfo.terrainData, cell.coord);
                if (pace && i + 1 < toDisplay.Count)
                    yield return null;
            }

            grid.currentCoord = grid.targetCoord;
            ((Action)TerrainsMovedField?.GetValue(grid))?.Invoke();
            grid.worldUpdateCoro = null;
        }
    }

    /// <summary>
    ///     Adds a quarter-tile hysteresis deadband to TerrainGrid target coordinate shifts
    ///     during live gameplay so winding tracks that skim a tile boundary do not thrash
    ///     an entire row/column of terrain bundles back and forth. Teleports (&gt;1 tile jump)
    ///     and initial world loading still snap immediately.
    /// </summary>
    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.SetTargetCoord), typeof(Vector2Int))]
    public static class TerrainGrid_SetTargetCoord_Patch
    {
        private const float DeadbandFraction = 0.25f;

        private static bool Prefix(TerrainGrid __instance, ref Vector2Int gridCoord)
        {
            if (Maps.IsDefaultMap || Maps.LoadedMap == null || LoadingScreenManager.IsLoading)
                return true;
            if (__instance.loadingRingSize < 2 || !__instance.targetCoord.HasValue || __instance.trackingReference == null)
                return true;

            Vector2Int cur = __instance.targetCoord.Value;
            if (gridCoord == cur)
                return false;

            // Teleports / fast-travel jumps (>1 tile away) bypass hysteresis immediately.
            if (Math.Abs(gridCoord.x - cur.x) > 1 || Math.Abs(gridCoord.y - cur.y) > 1)
                return true;

            float tileSize = __instance.TerrainSizeInWorld;
            if (tileSize <= 0f)
                return true;

            Vector3 local = __instance.transform.InverseTransformPoint(__instance.trackingReference.position);
            float fx = local.x / tileSize;
            float fz = local.z / tileSize;

            int nx = cur.x;
            if (fx < cur.x - DeadbandFraction || fx >= cur.x + 1f + DeadbandFraction)
                nx = Mathf.FloorToInt(fx);

            int ny = cur.y;
            if (fz < cur.y - DeadbandFraction || fz >= cur.y + 1f + DeadbandFraction)
                ny = Mathf.FloorToInt(fz);

            gridCoord = new Vector2Int(nx, ny);
            return gridCoord != cur;
        }
    }
}
