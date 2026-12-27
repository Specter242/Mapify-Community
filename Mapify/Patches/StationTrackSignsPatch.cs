using HarmonyLib;
using Mapify.Map;

namespace Mapify.Patches
{
    /// <summary>Hide yard ID boards without changing station tracks or job initialization.</summary>
    [HarmonyPatch(typeof(StationController), "GenerateTrackIdObject")]
    public static class StationTrackSignsPatch
    {
        private static bool Prefix()
        {
            return Maps.IsDefaultMap || Maps.LoadedMap.generateYardTrackSigns;
        }
    }
}
