using DV.Shops;
using HarmonyLib;

namespace Mapify.Patches
{
    /// <summary>
    ///     Lets the stock <c>GlobalShopController.OnDestroy</c> skip shop entries whose item is already gone.
    /// </summary>
    /// <remarks>
    ///     The stock teardown calls <c>item.TryGetComponent</c> on every entry. On a custom map,
    ///     quitting the game destroyed an item mod's runtime item prefab before the map's copied
    ///     shop controller, and that call threw a NullReferenceException. Entries whose item is
    ///     null or destroyed have nothing to uninitialize; every live entry still is. The list
    ///     belongs to the controller being destroyed, so dropping them changes nothing else.
    /// </remarks>
    [HarmonyPatch(typeof(GlobalShopController), "OnDestroy")]
    internal static class ShopControllerTeardownPatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        internal static void DropDestroyedItems(GlobalShopController __instance)
        {
            int dropped = __instance.shopItemsData?.RemoveAll(data => data == null || data.item == null) ?? 0;
            if (dropped > 0)
                Mapify.LogDebug($"Shop teardown: skipped {dropped} entries whose item was already destroyed");
        }
    }
}
