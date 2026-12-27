using System.Reflection;
using DV.CashRegister;
using DV.Highlighting;
using HarmonyLib;

namespace Mapify.Patches
{
    // A harvested service can be destroyed before Start/Awake initialized it.
    // Preserve normal teardown for every service that actually registered.
    [HarmonyPatch(typeof(HighlightMaterialDaylightAdjuster), "OnDestroy")]
    internal static class UninitializedHighlightCleanupPatch
    {
        private static readonly FieldInfo helpersField = AccessTools.Field(typeof(HighlightMaterialDaylightAdjuster), "helpers");

        private static bool Prefix(HighlightMaterialDaylightAdjuster __instance) =>
            helpersField.GetValue(__instance) != null;
    }

    [HarmonyPatch(typeof(CashRegisterBase), "OnDestroy")]
    internal static class UnregisteredCashRegisterCleanupPatch
    {
        private static bool Prefix(CashRegisterBase __instance) =>
            CashRegisterBase.allCashRegisters?.Contains(__instance) == true;
    }
}
