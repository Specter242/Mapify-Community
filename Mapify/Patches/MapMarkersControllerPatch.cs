// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using HarmonyLib;
using Mapify.Editor.Utils;
using Mapify.Map;
using Mapify.SceneInitializers.GameContent;

namespace Mapify.Patches
{
    [HarmonyPatch(typeof(MapMarkersController), nameof(MapMarkersController.Awake))]
    public static class MapMarkersController_Awake_Patch
    {
        // After Awake, which sets the controller's map bounds; the station names join its dots.
        private static void Postfix(MapMarkersController __instance)
        {
            if (!Maps.IsDefaultMap) {
                WorldMapSetup.UpdateMap(__instance.transform.FindChildByName("MapPaper"), __instance);
            }
        }
    }
}
