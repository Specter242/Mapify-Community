using System;
using System.Collections.Generic;
using System.Linq;
using DV.ThingTypes;
using DV.Utils;
using HarmonyLib;
using Mapify.Core;
using Mapify.Map;

namespace Mapify.Patches
{
    /// <summary>
    /// Prevents locomotive spawners tagged <c>[Once]</c> from spawning a duplicate
    /// when the player leaves and re-enters the spawn radius.
    /// </summary>
    [HarmonyPatch(typeof(StationLocoSpawner), "Update")]
    internal static class StationLocoSpawner_Update_Patch
    {
        private static bool baselineCaptured;
        private static int loadedLocoCountAtStart;
        private static readonly HashSet<string> spawnedKeys = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<int, bool> oneShotCache = new Dictionary<int, bool>();

        internal static void Reset()
        {
            baselineCaptured = false;
            loadedLocoCountAtStart = 0;
            spawnedKeys.Clear();
            oneShotCache.Clear();
        }

        private static bool Prefix(StationLocoSpawner __instance, bool ___playerEnteredLocoSpawnRange, out (bool Tracked, string Key, bool WasInRange) __state)
        {
            __state = (false, null, false);
            if (Maps.IsDefaultMap || __instance == null)
                return true;

            if (!AStartGameData.carsAndJobsLoadingFinished || SingletonBehaviour<CarSpawner>.Instance == null || SingletonBehaviour<CarSpawner>.Instance.PoolSetupInProgress)
                return true;

            if (!baselineCaptured)
            {
                baselineCaptured = true;
                var allCars = SingletonBehaviour<CarSpawner>.Instance.AllCars;
                loadedLocoCountAtStart = allCars == null ? 0 : allCars.Count(c => c != null && CarTypes.IsLocomotive(c.carLivery));
            }

            int spawnerId = __instance.GetInstanceID();
            if (!oneShotCache.TryGetValue(spawnerId, out bool isOneShot))
            {
                isOneShot = OneShotSpawnerPolicy.IsOneShotSpawner(__instance.gameObject.name);
                oneShotCache[spawnerId] = isOneShot;
            }
            if (!isOneShot)
                return true;

            string trackName = __instance.locoSpawnTrackName;

            string key = OneShotSpawnerPolicy.SaveKey(trackName);
            SaveGameData saveData = SaveGameManager.Instance != null ? SaveGameManager.Instance.data : null;
            bool markedInSave = saveData != null && saveData.GetBool(key) == true;
            bool spawnedHere = spawnedKeys.Contains(key);

            if (OneShotSpawnerPolicy.ShouldSuppress(markedInSave, spawnedHere, loadedLocoCountAtStart))
            {
                if (saveData != null && !markedInSave)
                    saveData.SetBool(key, true);
                spawnedKeys.Add(key);
                __instance.enabled = false;
                Mapify.LogInfo($"One-shot loco spawner on '{trackName}' suppressed (markedInSave={markedInSave}, spawnedHere={spawnedHere}, loadedLocos={loadedLocoCountAtStart}).");
                return false;
            }

            __state = (true, key, ___playerEnteredLocoSpawnRange);
            return true;
        }

        private static void Postfix(StationLocoSpawner __instance, bool ___playerEnteredLocoSpawnRange, (bool Tracked, string Key, bool WasInRange) __state)
        {
            if (!__state.Tracked || __instance == null)
                return;

            // The vanilla Update() just entered range and spawned the starter locomotive on this track.
            if (!__state.WasInRange && ___playerEnteredLocoSpawnRange)
            {
                SaveGameData saveData = SaveGameManager.Instance != null ? SaveGameManager.Instance.data : null;
                if (saveData != null)
                    saveData.SetBool(__state.Key, true);
                spawnedKeys.Add(__state.Key);
                __instance.enabled = false;
                Mapify.LogInfo($"One-shot loco spawner on '{__instance.locoSpawnTrackName}' completed its single spawn and is now disabled.");
            }
        }
    }
}
