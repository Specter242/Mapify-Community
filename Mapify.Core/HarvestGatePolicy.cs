using System;
using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>
    ///     Lifecycle methods that the harvest gate leaves unpatched. Every gate is a Harmony
    ///     detour, and a method that another mod also patches gets its detour re-created when
    ///     the later patch arrives. On the Build 99/Proton installation such re-created
    ///     detours intermittently fault on their first instruction, so the gate must not claim
    ///     methods it does not need. An exemption is valid only while running the stock body on
    ///     a harvested object cannot change anything outside that object.
    /// </summary>
    public static class HarvestGatePolicy
    {
        private static readonly Dictionary<string, string> exemptions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // The stock body is Object.Destroy(this). Sign.Make has already built the sign through
            // GenerateSign, so Start only removes the finished generator component.
            // RailwaySafetyGadgets prefixes it to read the speed limits of every sign.
            ["DV.Signs.SignGenerator.Start"] =
                "only destroys its own component after the sign was generated; RailwaySafetyGadgets patches it",
        };

        /// <summary>Types none of whose lifecycle methods are gated.</summary>
        private static readonly Dictionary<string, string> exemptTypes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Every harvested stock scene was read on 2026-10-15 (the railway and game content
            // scenes and all 256 far scenes): none holds a TrainCar, so its gates never had work.
            // Other mods patch TrainCar.Awake and Start (RealisticFiring, ZCouplers); their detours,
            // rebuilt after the gate's, broke that day and no car could be built.
            ["TrainCar"] =
                "no harvested stock scene holds a TrainCar; RealisticFiring and ZCouplers patch its Awake and Start",
        };

        public static IEnumerable<string> ExemptMethods => exemptions.Keys;

        public static IEnumerable<string> ExemptTypes => exemptTypes.Keys;

        public static bool IsExempt(string typeFullName, string methodName) =>
            ExemptionReason(typeFullName, methodName) != null;

        /// <returns>Why the method is not gated, or null when it is gated normally.</returns>
        public static string ExemptionReason(string typeFullName, string methodName)
        {
            if (typeFullName == null || methodName == null) return null;
            if (exemptTypes.TryGetValue(typeFullName, out string typeReason)) return typeReason;
            return exemptions.TryGetValue(typeFullName + "." + methodName, out string reason) ? reason : null;
        }
    }
}
