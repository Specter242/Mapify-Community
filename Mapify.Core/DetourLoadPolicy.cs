using System;
using System.Collections.Generic;
using System.Linq;

namespace Mapify.Core
{
    /// <summary>
    ///     Whether a map may load while some Harmony detours are broken. A broken detour faults on
    ///     the first instruction of every call to its method, for the rest of the session. With
    ///     <c>TrainCar.Awake</c> broken (2026-10-15) no car could be built: the car pool, the
    ///     locomotive spawners and job generation failed, and the load waited forever at 93 %.
    ///     What a broken method breaks cannot be known in general, and restarting the game gives
    ///     fresh detours, so any broken detour blocks the load with that advice.
    /// </summary>
    public static class DetourLoadPolicy
    {
        /// <param name="brokenMethods">Methods whose detour stayed broken after a rebuild, as "Type.Method".</param>
        /// <returns>Why the map must not load, for the log and the player, or null.</returns>
        public static string Blocker(IEnumerable<string> brokenMethods)
        {
            if (brokenMethods == null) throw new ArgumentNullException(nameof(brokenMethods));
            List<string> methods = brokenMethods.Where(m => !string.IsNullOrEmpty(m)).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
            if (methods.Count == 0) return null;
            return $"Harmony patches broke this session on {string.Join(", ", methods)}, and rebuilding them did not help. " +
                   "Every call to these methods fails, so the map cannot load safely" +
                   (methods.Contains("TrainCar.Awake") ? " (no car can be built, and the load would stop at 93 %)" : "") +
                   ". Restart Derail Valley, then load the save again.";
        }
    }
}
