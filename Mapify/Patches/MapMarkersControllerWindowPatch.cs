using HarmonyLib;
using Mapify.Core;
using Mapify.Map;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    ///     The game spreads the whole world, [0, LevelInfo.WorldSize] less LevelInfo.WorldOffset, across the
    ///     handheld map: every marker (stations, the player, locomotives, cabooses) goes through this
    ///     method. On a custom map with a map window (MapInfo.mapWindowSize above zero) the image shows
    ///     only that square, so the markers are mapped over the window instead, with the same clamped
    ///     arithmetic; positions outside it stay on its edge, as positions outside the world always did.
    ///     LevelInfo.WorldSize itself stays the whole world, for the boundary, player checks and terrain
    ///     systems that read it.
    /// </summary>
    [HarmonyPatch(typeof(MapMarkersController), nameof(MapMarkersController.GetNormalizedPosition))]
    public static class MapMarkersController_GetNormalizedPosition_Patch
    {
        private static bool Prefix(Vector3 absPosition, ref Vector2 __result)
        {
            if (!MapWindows.TryGetCustom(out MapWindow window))
                return true;
            Vector3 worldOffset = LevelInfo.WorldOffset;
            (float u, float v) = window.Normalized(absPosition.x - worldOffset.x, absPosition.z - worldOffset.z);
            __result = new Vector2(u, v);
            return false;
        }
    }
}
