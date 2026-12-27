// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using DV.Optimizers;
using HarmonyLib;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    ///     Fixes a NullReferenceException from trying to iterate over optimizingGameObjects when it's null while disabling.
    /// </summary>
    [HarmonyPatch(typeof(PlayerDistanceGameObjectsDisabler), nameof(PlayerDistanceGameObjectsDisabler.OnDisable))]
    public static class PlayerDistanceGameObjectsDisablerPatch
    {
        private static bool Prefix(PlayerDistanceGameObjectsDisabler __instance)
        {
            // Harmony still runs this prefix when the temporary suppression
            // prefix skips the original. Do not reactivate harvested assets.
            if (MonoBehaviourDisablerPatch.IsActive)
                return false;
            __instance.StopAllCoroutines();
            if (__instance.optimizingGameObjects == null)
                return false;
            foreach (GameObject gameObject in __instance.optimizingGameObjects)
                if (gameObject != null)
                    gameObject.SetActive(true);
            return false;
        }
    }
}
