// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using DV.CashRegister;
using DV.Optimizers;
using DV.Printers;
using DV.Shops;
using DV.Utils;
using Mapify.Editor;
using Mapify.Editor.Utils;
using Mapify.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.SceneInitializers.GameContent
{
    public class StoreSetup : SceneSetup
    {
        private const float STORE_Y_ROT_OFFSET = 90;

        public override void Run()
        {
            GlobalShopController gsc = SingletonBehaviour<GlobalShopController>.Instance;
            gsc.globalShopList = new List<Shop>();

            var stockShops = new List<(Shop shop, ShopShelves shelves)>();
            var allItemTypes = Enum.GetValues(typeof(Editor.ItemType)).Cast<Editor.ItemType>().ToArray();

            foreach (Store store in Object.FindObjectsOfType<Store>())
            {
                Transform shopTransform = AssetCopier.Instantiate(VanillaAsset.StoreObject, active:false).transform;

                var optimizer = shopTransform.GetComponent<PlayerDistanceMultipleGameObjectsOptimizer>();
                optimizer.gameObjectsToDisable = new List<GameObject>();

                foreach (Transform child in store.cashRegister.GetChildren())
                {
                    Renderer r = child.GetComponent<Renderer>();
                    if (r != null) Object.Destroy(r);
                    child.SetParent(shopTransform, false);
                }

                store.itemSpawnReference.localPosition = store.itemSpawnReference.localPosition.SwapAndInvertXZ();

                Transform meshTransform = AssetCopier.Instantiate(VanillaAsset.StoreMesh, false).transform;
                shopTransform.SetParent(meshTransform, false);
                shopTransform.localPosition += store.cashRegister.localPosition;
                shopTransform.eulerAngles = shopTransform.eulerAngles.AddY(STORE_Y_ROT_OFFSET);

                Shop shop = shopTransform.GetComponent<Shop>();
                shop.name = $"[ItemShop] {store.gameObject.name}";
                shop.itemSpawnTransform = store.itemSpawnReference;
                gsc.globalShopList.Add(shop);

                var shelves = store.isCustom ? null : meshTransform.GetComponentInChildren<ShopShelves>(true);
                if (shelves != null && !StoreShelves.HasStockRacks(shelves))
                {
                    Mapify.LogWarning($"Unrecognized rack layout in {shop.name}. Keeping DV shelf placement.");
                    shelves = null;
                }
                if (shelves != null)
                {
                    // Bind this building to its own register. DV's deferred nearest-shop
                    // search and randomized placement must not overwrite the fitted layout.
                    shelves.enabled = false;
                    stockShops.Add((shop, shelves));

                    // ShopDesk top is at 3.12672 m. The Harbor register's feet
                    // are 0.8412 m above its root. Keep scanner and pickup with it.
                    Vector3 position = shopTransform.localPosition;
                    position.y = 3.12672f - 0.8412f;
                    shopTransform.localPosition = position;
                }

                var itemTypes = store.SpecifyItems ? store.itemTypes : allItemTypes;

                var initialModules = new ScanItemCashRegisterModule[itemTypes.Length];
                shop.scanItemResourceModules = initialModules;
                for (int i = 0; i < itemTypes.Length; i++)
                {
                    Transform t = AssetCopier.Instantiate((VanillaAsset)itemTypes[i]).transform;
                    if (shelves == null)
                    {
                        t.SetParent(store.moduleReference, false);
                        store.PositionThing(store.moduleReference, t, i);
                    }
                    else t.SetParent(shopTransform, false);
                    initialModules[i] = t.GetComponent<ScanItemCashRegisterModule>();
                    initialModules[i].shop = shop;
                    optimizer.gameObjectsToDisable.Add(t.gameObject);
                }

                CashRegisterWithModules cashRegister = shopTransform.GetComponentInChildren<CashRegisterWithModules>();
                cashRegister.registerModules = initialModules.Cast<CashRegisterModule>().ToArray();
                optimizer.gameObjectsToDisable.Add(cashRegister.gameObject);
                cashRegister.GetComponent<PrinterController>().spawnAnchor = store.itemSpawnReference;

                optimizer.gameObjectsToDisable.Add(shopTransform.FindChildByName("ScannerAnchor").gameObject);

                store.gameObject.Replace(meshTransform.gameObject).SetActive(true);

                shopTransform.gameObject.SetActive(true);

                // Third-party Shop.Awake hooks (e.g. SkinManagerMod's ShopPaintCanStocker) can
                // throw on stores that do not stock PaintCan; Unity then disables the failed
                // component and invokes OnDisable before OnEnable ran, overwriting
                // scanItemResourceModules and registerModules with null. Restore them before
                // GlobalShopController.Awake and StoreShelves.Place run.
                if (shop.scanItemResourceModules == null)
                {
                    Mapify.LogWarning($"{shop.name}: scanItemResourceModules was cleared during shop activation; restoring {initialModules.Length} modules.");
                    shop.scanItemResourceModules = initialModules;
                }
                if (cashRegister.registerModules == null)
                {
                    cashRegister.registerModules = shop.scanItemResourceModules.Cast<CashRegisterModule>().ToArray();
                    if (cashRegister.gameObject.activeSelf)
                    {
                        cashRegister.gameObject.SetActive(false);
                        cashRegister.gameObject.SetActive(true);
                    }
                }
            }

            gsc.gameObject.SetActive(true);

            // Awake postfixes (e.g. Realistic Firing) append modules to the shop.
            // Only now do we know the complete set of scanner targets.
            foreach (var (shop, shelves) in stockShops)
                StoreShelves.Place(shop, shelves);
        }
    }
}
