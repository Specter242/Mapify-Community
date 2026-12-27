using System.Reflection;
using HarmonyLib;
using Mapify.Utils;

namespace Mapify.Patches
{
    /// <summary>Inert copied templates have not initialized their event list.</summary>
    [HarmonyPatch(typeof(WorldTimeBasedEvents), "OnDestroy")]
    internal static class WorldTimeBasedEventsPatch
    {
        private static readonly FieldInfo eventsField = AccessTools.Field(typeof(WorldTimeBasedEvents), "events");

        private static bool Prefix(WorldTimeBasedEvents __instance)
        {
            if (eventsField.GetValue(__instance) != null) return true;
            SingletonRegistration.Release(__instance);
            return false;
        }
    }
}
