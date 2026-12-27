using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DV.Shops;
using HarmonyLib;

namespace Mapify.Patches
{
    /// <summary>
    ///     Keeps the harvested stock shop controller free of other mods' item registrations.
    /// </summary>
    /// <remarks>
    ///     While a vanilla scene is harvested, the harvest gate skips the stock
    ///     <c>GlobalShopController.Awake</c> body, but other mods' Awake prefixes and postfixes
    ///     still run on that controller. Item mods add shop entries whose item prefabs they destroy
    ///     and recreate when the map's copy of the controller wakes. The copy would otherwise keep
    ///     the destroyed entries, which throw in <c>OnDestroy</c> and
    ///     <c>UpdateItemStocksOnGameLoad</c>. The copy's own Awake registers current items again.
    /// </remarks>
    [HarmonyPatch(typeof(GlobalShopController), "Awake")]
    internal static class HarvestedShopControllerPatch
    {
        private static readonly ConditionalWeakTable<GlobalShopController, ShopItemData[]> stockItems =
            new ConditionalWeakTable<GlobalShopController, ShopItemData[]>();

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void RecordStockItems(GlobalShopController __instance)
        {
            if (!MonoBehaviourDisablerPatch.IsActive || __instance.shopItemsData == null)
                return;
            stockItems.Remove(__instance);
            stockItems.Add(__instance, __instance.shopItemsData.ToArray());
        }

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void RestoreStockItems(GlobalShopController __instance)
        {
            if (!MonoBehaviourDisablerPatch.IsActive || !stockItems.TryGetValue(__instance, out ShopItemData[] stock))
                return;
            stockItems.Remove(__instance);
            List<ShopItemData> items = __instance.shopItemsData ?? new List<ShopItemData>();
            int registered = items.Count;
            items.Clear();
            items.AddRange(stock);
            __instance.shopItemsData = items;
            if (registered != stock.Length)
                Mapify.LogDebug($"Restored {stock.Length} stock shop entries on the harvested shop controller (had {registered})");
        }
    }
}
