// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using DV.Shops;
using DV.VFX;
using System.Linq;
using DV.WeatherSystem;
using Mapify.Editor;
using Mapify.Map;
using Mapify.SceneInitializers.Vanilla.GameContent;
using UnityEngine;

namespace Mapify.SceneInitializers.GameContent
{
    [SceneSetupPriority(int.MinValue)]
    public class GameSceneSetup : SceneSetup
    {
        public override void Run()
        {
            // Weather must be awake before the shadow provider reads its manager.
            var clones = AssetCopier.InstantiatableAssets.Where(asset => (int)asset >= GameContentCopier.START_IDX)
                .Select(asset => AssetCopier.Instantiate(asset, false, false))
                .OrderBy(clone => clone.GetComponentInChildren<WeatherDriver>(true) != null ? -1 :
                    clone.GetComponentInChildren<NGSS_ProviderDV>(true) != null ? 1 : 0).ToArray();

            // [WeatherDV] holds both CeilingDetection and the rain particles that clamp to it, and
            // activating the copy wakes the particles first: each found no instance, logged
            // "Missing CeilingDetection!" and removed itself, so rain fell through roofs. The stock
            // scene load wakes the detector first; register it before anything wakes.
            foreach (CeilingDetection ceiling in clones.SelectMany(clone => clone.GetComponentsInChildren<CeilingDetection>(true)))
                ceiling.CheckInstance();

            foreach (GameObject gameObject in clones)
            {
                Mapify.LogDebug($"Activating copied service ({gameObject.name})");

                foreach (var events in gameObject.GetComponentsInChildren<WorldTimeBasedEvents>(true))
                {
                    if (events.provider == null || !events.provider.transform.IsChildOf(gameObject.transform))
                        events.provider = events.gameObject.GetComponent<WorldTimeBasedEventProviderDV>() ??
                            events.gameObject.AddComponent<WorldTimeBasedEventProviderDV>();
                }

                WeatherEditorGUI weatherEditorGui = gameObject.GetComponentInChildren<WeatherEditorGUI>();
                if (weatherEditorGui != null)
                {
                    weatherEditorGui.enabled = false;
                    DebugCommands.SetWeatherEditorGUI(weatherEditorGui);
                }

                if (!ShouldEnable(gameObject))
                    continue;

                gameObject.SetActive(true);
            }

            // The session scene's calendar provider was stopped while the stock scenes were harvested.
            SessionCalendars.Resume();

            // I'm not sure where vanilla creates this because it doesn't have auto create enabled, nor is it in any of the four main scenes, or created in code.
            new GameObject("[YardTracksOrganizer]").AddComponent<YardTracksOrganizer>();
        }

        private bool ShouldEnable(GameObject gameObject)
        {
            // The GlobalShopController must be enabled after shops are added. It gets enabled in StoreSetup.
            GlobalShopController gsc = gameObject.GetComponentInChildren<GlobalShopController>();
            if (gsc != null)
            {
                gsc.CheckInstance();
                return false;
            }

            // The LogicController must be enabled after stations are setup. It gets enabled in StationSetup.
            LogicController lc = gameObject.GetComponentInChildren<LogicController>();
            if (lc != null)
            {
                lc.CheckInstance();
                return false;
            }

            return true;
        }
    }
}
