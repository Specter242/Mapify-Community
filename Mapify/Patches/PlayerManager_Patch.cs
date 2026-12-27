// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using HarmonyLib;
using Mapify.Map;
using Mapify.Core;
using UnityEngine;

namespace Mapify.Patches;

/// <summary>
/// IsPlayerPositionValid makes assumptions about the water level, this patch does not.
/// </summary>
[HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.IsPlayerPositionValid))]
public static class PlayerManager_IsPlayerPositionValid_Patch
{
    private static bool Prefix(Vector3 playerPosition, ref bool __result)
    {
        if (!WorldBounds.IsFinite(playerPosition.x, playerPosition.y, playerPosition.z))
        {
            __result = false;
            return false;
        }
        if (Maps.IsDefaultMap) return true;

        __result = WorldBounds.Contains(playerPosition.x, playerPosition.y, playerPosition.z,
            LevelInfo.WorldSize.x, LevelInfo.WorldSize.y, LevelInfo.WorldSize.z);
        return false;
    }
}


