// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using HarmonyLib;
using I2.Loc;

namespace Mapify.Patches
{
    /// <summary>
    /// Mapify translations
    /// </summary>
    [HarmonyPatch(typeof(LocalizationManager), nameof(LocalizationManager.GetTranslation))]
    public static class LocalizationManager_GetTranslation_Patch
    {
        private static bool Prefix(ref string __result, string Term)
        {
            // Every UI label passes through here; an unset term must not throw, and
            // a key prefix needs no culture-sensitive comparison.
            if (Term == null || !Term.StartsWith(Locale.PREFIX, StringComparison.Ordinal))
                return true;

            __result = Locale.Get(Term);
            return false;
        }
    }
}
