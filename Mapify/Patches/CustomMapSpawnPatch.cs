using System;
using System.Collections;
using HarmonyLib;
using Mapify.Core;
using Mapify.Map;
using Mapify.Utils;
using UnityEngine;

namespace Mapify.Patches
{
    [HarmonyPatch(typeof(StartGameData_NewFreeRoam), nameof(StartGameData_NewFreeRoam.DoLoad))]
    internal static class SandboxSpawnPatch
    {
        private static void Postfix(StartGameData_NewFreeRoam __instance, Transform playerContainer, ref IEnumerator __result)
        {
            if (Maps.IsDefaultMap) return;
            string track = __instance.scenario?.StartingTrackID;
            if (!string.IsNullOrWhiteSpace(track) && StationController.GetStationAndTrackByTrackID(track).track != null)
                return;
            __result = UseMapSpawn(__result, playerContainer);
        }

        private static IEnumerator UseMapSpawn(IEnumerator original, Transform playerContainer)
        {
            try { while (original.MoveNext()) yield return original.Current; }
            finally { (original as IDisposable)?.Dispose(); }
            playerContainer.SetPositionAndRotation(LevelInfo.DefaultSpawnPosition, Quaternion.Euler(LevelInfo.DefaultSpawnRotation));
            Mapify.LogInfo("Sandbox starting track is unavailable on this map; using the map's player spawn");
        }
    }

    [HarmonyPatch(typeof(FallThroughTerrainFix), "GetGoodPosition")]
    internal static class RecoverFiniteSpawnPatch
    {
        private static void Postfix(ref Vector3 __result)
        {
            if (Maps.IsDefaultMap || WorldBounds.IsFinite(__result.x, __result.y, __result.z)) return;
            __result = LevelInfo.DefaultSpawnPosition;
            AccessTools.Field(typeof(FallThroughTerrainFix), "lastGoodPosition").SetValue(null, __result);
            Mapify.LogWarning("Terrain recovery had no finite position; using the map's player spawn");
        }
    }

    [HarmonyPatch(typeof(WorldStreamingInit), "LoadingRoutine")]
    internal static class LoadedPlayerGroundPatch
    {
        private static void Postfix(ref IEnumerator __result)
        {
            if (!Maps.IsDefaultMap) __result = MapLifeCycle.GuardWorldLoading(CheckGroundAfterLoading(__result));
        }

        private static IEnumerator CheckGroundAfterLoading(IEnumerator original)
        {
            try { while (original.MoveNext()) yield return original.Current; }
            finally { (original as IDisposable)?.Dispose(); }
            if (PlayerManager.PlayerTransform == null || PlayerManager.Car != null) yield break;
            Vector3 position = PlayerManager.PlayerTransform.position;
            if (PlayerGround.TryFindTerrain(position, out Vector3 ground) && position.y < ground.y)
            {
                Mapify.LogWarning($"Player spawn is below terrain ({position.y:F2} < {ground.y:F2}); moving to the ground");
                PlayerManager.TeleportPlayer(ground + Vector3.up * 0.15f,
                    PlayerManager.PlayerTransform.rotation, null, true);
            }
        }
    }
}
