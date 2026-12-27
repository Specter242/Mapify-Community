using System.Collections.Generic;
using System.Reflection;
using DV.Common;
using HarmonyLib;
using Mapify.Utils;

namespace Mapify.Patches
{
    /// <summary>
    ///     Copies the map chosen for a new session into that session's start data.
    /// </summary>
    /// <remarks>
    /// Read the choice from this session. Searching the scene for start data
    /// can return a stale object left over from a previous session.
    /// </remarks>
    [HarmonyPatch]
    internal static class NewSessionMapPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(StartGameData_NewCareer), nameof(StartGameData_NewCareer.GetSaveGameData));
            yield return AccessTools.DeclaredMethod(typeof(StartGameData_NewFreeRoam), nameof(StartGameData_NewFreeRoam.GetSaveGameData));
        }

        private static void Postfix(AStartGameData __instance, SaveGameData __result)
        {
            IGameSession session = __instance switch
            {
                StartGameData_NewCareer career => career.session,
                StartGameData_NewFreeRoam freeRoam => freeRoam.session,
                _ => null
            };
            if (__result == null || session?.GameData == null)
                return;
            __result.SetBasicMapInfo(session.GameData.GetBasicMapInfo());
        }
    }
}
