using System;

namespace Mapify.Core
{
    /// <summary>
    /// Policy for one-shot locomotive spawners (e.g. a map's starter engine track):
    /// spawns once on a fresh career save, never respawns a duplicate once moved or
    /// on an existing career save that already has locomotives.
    /// </summary>
    public static class OneShotSpawnerPolicy
    {
        public const string OnceTag = "[Once]";
        private const string SaveKeyPrefix = "Mapify_OneShotSpawner_";

        public static bool IsOneShotSpawner(string spawnerObjectName) =>
            !string.IsNullOrEmpty(spawnerObjectName)
            && spawnerObjectName.IndexOf(OnceTag, StringComparison.OrdinalIgnoreCase) >= 0;

        public static string SaveKey(string trackName)
        {
            string clean = string.IsNullOrWhiteSpace(trackName) ? "unknown" : trackName.Trim();
            return SaveKeyPrefix + clean;
        }

        /// <summary>
        /// True when a one-shot spawner must NOT spawn a locomotive:
        /// either the save already recorded that it spawned, it already spawned in this session,
        /// or the resumed save already loaded one or more locomotives (so moving the starter
        /// engine away in an older save never spawns a duplicate).
        /// </summary>
        public static bool ShouldSuppress(bool alreadyMarkedInSave, bool spawnedThisSession, int loadedLocoCountAtStart)
        {
            return alreadyMarkedInSave || spawnedThisSession || loadedLocoCountAtStart > 0;
        }
    }
}
