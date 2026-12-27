// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using DV.Common;
using DV.UI;
using DV.UI.PresetEditors;
using HarmonyLib;
using I2.Loc;
using Mapify.Editor;
using Mapify.Editor.Utils;
using Mapify.Map;
using Mapify.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.Patches
{
    [HarmonyPatch(typeof(ContinueLoadNewControllerSingle), nameof(ContinueLoadNewControllerSingle.RefreshData))]
    public static class ContinueLoadNewControllerSingle_RefreshInterface_Patch
    {
        public static Dictionary<ContinueLoadNewControllerSingle, GameObject> MapSelectors { get; } = new Dictionary<ContinueLoadNewControllerSingle, GameObject>(2);

        private static void Postfix(ContinueLoadNewControllerSingle __instance)
        {
            // Controllers of an unloaded main menu are destroyed with their selectors.
            foreach (ContinueLoadNewControllerSingle stale in MapSelectors.Keys.Where(controller => controller == null).ToList())
                MapSelectors.Remove(stale);

            if (!MapSelectors.TryGetValue(__instance, out GameObject mapSelector))
            {
                mapSelector = CreateSelector(__instance);
                MapSelectors[__instance] = mapSelector;
            }
            // Show the map this session loads. A new session has none until one is
            // chosen, so the selector must not keep showing another session's map.
            ShowSessionMap(mapSelector, __instance.CurrentThing);
            mapSelector.SetActive(__instance.CurrentThing?.LatestSave == null);
        }

        private static GameObject CreateSelector(ContinueLoadNewControllerSingle __instance)
        {
            Transform toClone = __instance.transform.FindChildByName("selector and button - session");
            GameObject gameObject = CloneInactive(toClone.gameObject, toClone.parent);
            gameObject.transform.SetSiblingIndex(gameObject.transform.GetSiblingIndex() - 2);
            Selector selector = gameObject.GetComponentInChildren<Selector>(true);

            Maps.OnMapsUpdated = UpdateAllMapNames;
            UpdateMapNames(selector);

            selector.SelectionChanged += (clickable, index) => { OnSelectorClicked(__instance, index); };
            // The label's own Awake applies the key when the selector is first shown.
            selector.GetComponentInChildren<DV.Localization.Localize>(true).key = Locale.SESSION__MAP_SELECTOR;
            return gameObject;
        }

        /// <summary>
        ///     Copies the session selector under an inactive holder, so no Awake or OnEnable runs on
        ///     a half-configured clone. The source label's runtime I2 components share their
        ///     localization target with the source; the copy's Localize creates its own on Awake.
        /// </summary>
        private static GameObject CloneInactive(GameObject source, Transform parent)
        {
            var holder = new GameObject("[Mapify selector holder]");
            holder.SetActive(false);
            try
            {
                GameObject copy = Object.Instantiate(source, holder.transform, false);
                foreach (I2.Loc.Localize localize in copy.GetComponentsInChildren<I2.Loc.Localize>(true))
                    Object.DestroyImmediate(localize);
                foreach (LocalizationParamsManager parameters in copy.GetComponentsInChildren<LocalizationParamsManager>(true))
                    Object.DestroyImmediate(parameters);
                GameObject icon = copy.FindChildByName("ButtonIcon - session");
                if (icon != null) Object.DestroyImmediate(icon);
                copy.SetActive(false);
                copy.transform.SetParent(parent, false);
                return copy;
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }

        private static void UpdateAllMapNames()
        {
            foreach (KeyValuePair<ContinueLoadNewControllerSingle, GameObject> entry in MapSelectors)
            {
                if (entry.Key == null || entry.Value == null) continue;
                UpdateMapNames(entry.Value.GetComponentInChildren<Selector>(true));
                ShowSessionMap(entry.Value, entry.Key.CurrentThing);
            }
        }

        private static void UpdateMapNames(Selector selector)
        {
            var mapNames = Maps.AllMapNames.ToList();
            selector.SetValues(mapNames);
            // Refreshing the list is not a choice; never write it to the session.
            selector.SetSelectedIndex(mapNames.FindIndex(name => name == Maps.DEFAULT_MAP_INFO.name), false);
        }

        private static void ShowSessionMap(GameObject mapSelector, IGameSession session)
        {
            if (session?.GameData == null) return;
            int index = Array.IndexOf(Maps.AllMapNames, session.GameData.GetBasicMapInfo().name);
            if (index >= 0)
                mapSelector.GetComponentInChildren<Selector>(true).SetSelectedIndex(index, false);
        }

        private static void OnSelectorClicked(ContinueLoadNewControllerSingle __instance, int selectedIndex)
        {
            if (__instance.CurrentThing?.GameData == null) { return; }

            BasicMapInfo basicMapInfo = Maps.FromIndex(selectedIndex);
            __instance.CurrentThing.GameData.SetBasicMapInfo(basicMapInfo);
        }
    }
}
