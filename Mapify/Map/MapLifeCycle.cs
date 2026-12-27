// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DV.CashRegister;
using DV.StreamerExtensions;
using DV.Utils;
using Mapify.Editor;
using Mapify.Core;
using Mapify.Editor.Utils;
using Mapify.Patches;
using Mapify.SceneInitializers.GameContent;
using Mapify.SceneInitializers.Railway;
using Mapify.SceneInitializers.Terrain;
using Mapify.SceneInitializers.Vanilla.GameContent;
using Mapify.SceneInitializers.Vanilla.Railway;
using Mapify.SceneInitializers.Vanilla.Streaming;
using Mapify.Utils;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Mapify.Map
{
    public static class MapLifeCycle
    {
        private static readonly Regex VANILLA_STREAMER_SCENE_PATTERN = new Regex("Far__x[0-9]+_z[0-9]+");

        private static bool isMapLoaded;
        private static List<AssetBundle> loadedAssetBundles;
        private static string originalRailwayScenePath;
        private static string originalGameContentScenePath;
        private static int scenesToLoad;
        private static Exception loadFailure;
        private static AsyncOperation vanillaSceneUnload;

        public static IEnumerator GuardWorldLoading(IEnumerator original)
        {
            return new GuardedCoroutine(original, completed =>
            {
                if (!completed) Cleanup();
            }, error =>
            {
                Mapify.LogException("Custom world initialization failed", error);
                Cleanup();
                SceneSwitcher.SwitchToScene(DVScenes.MainMenu);
            }, () => isMapLoaded);
        }

        public static IEnumerator LoadMap(BasicMapInfo basicMapInfo)
        {
            if (isMapLoaded)
                throw new InvalidOperationException("Map is already loaded");
            isMapLoaded = true;
            loadedAssetBundles = new List<AssetBundle>();
            loadFailure = null;
            return new GuardedCoroutine(LoadMapCore(basicMapInfo), completed =>
            {
                try { MonoBehaviourDisablerPatch.EnableAll(); }
                finally { if (!completed) Cleanup(); }
            }, error =>
            {
                Mapify.LogException($"Failed to load map '{basicMapInfo.name}'", error);
                Cleanup();
                SceneSwitcher.SwitchToScene(DVScenes.MainMenu);
            }, () => isMapLoaded);
        }

        private static IEnumerator LoadMapCore(BasicMapInfo basicMapInfo)
        {
            Mapify.LogInfo($"Loading map {basicMapInfo.name}");

            WorldStreamingInit wsi = SingletonBehaviour<WorldStreamingInit>.Instance;
            DisplayLoadingInfo loadingInfo = Object.FindObjectOfType<DisplayLoadingInfo>();

            string loadingMapLogMsg = Locale.Get(Locale.LOADING__LOADING_MAP, basicMapInfo.name);
            loadingInfo.UpdateLoadingStatus(loadingMapLogMsg, 0);
            yield return null;

            string mapDir = Maps.GetDirectory(basicMapInfo);

            // Register translations
            Locale.LoadMapCSV(mapDir+"/../");
            SwitchBookRegistry.LoadForMap(mapDir);
            StationLocoSpawner_Update_Patch.Reset();

            // Load asset bundles

            // Register mapinfo
            Mapify.LogDebug($"Loading AssetBundle '{Names.MAP_INFO_ASSET_BUNDLE}'");
            AssetBundleCreateRequest mapInfoRequest = AssetBundle.LoadFromFileAsync(Maps.GetMapAsset(Names.MAP_INFO_ASSET_BUNDLE, mapDir));
            do
            {
                loadingInfo.UpdateLoadingStatus(loadingMapLogMsg, Mathf.RoundToInt(mapInfoRequest.progress * 100));
                yield return null;
            } while (!mapInfoRequest.isDone);

            MapInfo mapInfo = null;
            if (mapInfoRequest.assetBundle is null)
            {
                // Warning and not Error because this occurs if the map is built with an older version of Mapify, and then it's not a problem
                Debug.LogWarning("Failed to load the mapinfo bundle");
            }
            else
            {
                loadedAssetBundles.Add(mapInfoRequest.assetBundle);
                var idk = mapInfoRequest.assetBundle.LoadAllAssets();
                foreach (var aaa in idk)
                {
                    if (aaa is MapInfo info)
                    {
                        mapInfo = info;
                        break;
                    }
                }

                if (mapInfo is null)
                {
                    throw new InvalidDataException($"The mapinfo bundle has no {nameof(MapInfo)} asset");
                }

                // LoadingScreenImages will be null if the map was built with an older version of Mapify
                if (mapInfo.LoadingScreenImages != null && mapInfo.LoadingScreenImages.Length > 0)
                {
                    ShowLoadingScreenImage(mapInfo);
                }

                PlayLoadingScreenMusic(mapInfo.LoadingScreenMusic);
                ShowLoadingScreenLogo(mapInfo.LoadingScreenLogo);
            }

            string[] miscAssets_bundlePaths = Maps.GetMapAssets(Names.MISC_ASSETS_ASSET_BUNDLES_PREFIX+"*", mapDir);
            Application.backgroundLoadingPriority = ThreadPriority.High;
            var loadTimer = System.Diagnostics.Stopwatch.StartNew();
            var pendingBundles = new List<(string Name, AssetBundleCreateRequest Request)>();
            foreach (var bundlePath in miscAssets_bundlePaths)
            {
                var assetFileName = Path.GetFileName(bundlePath);
                if (assetFileName.EndsWith(".manifest")) { continue; }
                Mapify.LogDebug($"Loading AssetBundle '{assetFileName}'");
                pendingBundles.Add((assetFileName, AssetBundle.LoadFromFileAsync(Maps.GetMapAsset(assetFileName, mapDir))));
            }
            Mapify.LogDebug($"Loading AssetBundle '{Names.SCENES_ASSET_BUNDLE}'");
            pendingBundles.Add((Names.SCENES_ASSET_BUNDLE, AssetBundle.LoadFromFileAsync(Maps.GetMapAsset(Names.SCENES_ASSET_BUNDLE, mapDir))));

            DisplayLoadingInfo_OnLoadingStatusChanged_Patch.what = "map assets";
            while (true)
            {
                float progressSum = 0f;
                bool allDone = true;
                for (int i = 0; i < pendingBundles.Count; i++)
                {
                    AssetBundleCreateRequest req = pendingBundles[i].Request;
                    progressSum += req.progress;
                    if (!req.isDone) allDone = false;
                }
                loadingInfo.UpdateLoadingStatus(loadingMapLogMsg, Mathf.RoundToInt(progressSum / Mathf.Max(1, pendingBundles.Count) * 100));
                if (allDone) break;
                yield return null;
            }

            for (int i = 0; i < pendingBundles.Count; i++)
            {
                (string bundleName, AssetBundleCreateRequest req) = pendingBundles[i];
                if (req.assetBundle == null)
                    throw new InvalidDataException($"Failed to load map bundle '{bundleName}'");
                loadedAssetBundles.Add(req.assetBundle);

                // in maps exported with older versions of Mapify the mapInfo is in the misc assets assetbundle
                if (mapInfo is null && bundleName != Names.SCENES_ASSET_BUNDLE)
                {
                    mapInfo = req.assetBundle.LoadAllAssets<MapInfo>()[0];
                    Maps.RegisterLoadedMap(mapInfo);
                    CustomBookletItems.EnsureRegistered();
                }
            }

            Maps.RegisterLoadedMap(mapInfo);
            CustomBookletItems.EnsureRegistered();
            double bundlesSeconds = loadTimer.Elapsed.TotalSeconds;
            Mapify.LogDebug($"Map load timing: asset bundles ready in {bundlesSeconds:F2}s");

            // Load scenes for us to steal assets from
            // A broken detour fails every call; loading on would hang (2026-10-15: TrainCar.Awake).
            string blocker = DetourIntegrity.LoadBlocker("before harvesting");
            if (blocker != null)
                throw new InvalidOperationException(blocker);
            MonoBehaviourDisablerPatch.DisableAll();
            TemplateSanitizer.BeginHarvest();
            Mapify.LogInfo("Vanilla behavior suppression ready");

            // Register scene loaded hook
            SceneManager.sceneLoaded += OnSceneLoad;

            DisplayLoadingInfo_OnLoadingStatusChanged_Patch.what = "vanilla assets";
            string[] names = wsi.transform.FindChildByName("[far]").GetComponent<Streamer>().sceneCollection.names;
            scenesToLoad = names.Length + 2; // Railway and GameContent
            int totalScenesToLoad = scenesToLoad;
            foreach (Streamer s in wsi.GetComponentsInChildren<Streamer>())
                Object.Destroy(s);

            originalRailwayScenePath = wsi.railwayScenePath;
            originalGameContentScenePath = wsi.gameContentScenePath;

            // Load our scenes, not the vanilla ones
            wsi.terrainsScenePath = Scenes.TERRAIN;
            wsi.railwayScenePath = Scenes.RAILWAY;
            wsi.gameContentScenePath = Scenes.GAME_CONTENT;

            // Harvest one source scene at a time. Probe known donor Far__* scenes first so
            // StreamerCopier collects every template in 4 loads, keeping the rest as fallback.
            var harvestList = new List<string>(names.Length + 2);
            var fallbackList = new List<string>(names.Length);
            foreach (string name in names)
            {
                string scenePath = name.Replace(".unity", "");
                int slash = scenePath.LastIndexOf('/');
                string sceneName = slash >= 0 ? scenePath.Substring(slash + 1) : scenePath;
                if (StreamerCopier.PreferredHarvestScenes.Contains(sceneName))
                    harvestList.Add(scenePath);
                else
                    fallbackList.Add(scenePath);
            }
            harvestList.AddRange(fallbackList);
            harvestList.Add(originalRailwayScenePath);
            harvestList.Add(originalGameContentScenePath);

            int skippedStreamerScenes = 0;
            for (int i = 0; i < harvestList.Count; i++)
            {
                string scenePath = harvestList[i];
                bool isVanillaStreamer = scenePath != originalRailwayScenePath && scenePath != originalGameContentScenePath;
                if (isVanillaStreamer && StreamerCopier.AllAssetsHarvested())
                {
                    scenesToLoad--;
                    skippedStreamerScenes++;
                    continue;
                }
                vanillaSceneUnload = null;
                Mapify.LogDebug($"Harvesting vanilla scene '{scenePath}'");
                AsyncOperation request = SceneManager.LoadSceneAsync(scenePath, LoadSceneMode.Additive)
                    ?? throw new InvalidOperationException($"Cannot load vanilla scene '{scenePath}'");
                while (!request.isDone || vanillaSceneUnload?.isDone == false)
                {
                    if (loadFailure != null)
                        throw new InvalidOperationException($"Vanilla asset harvesting failed: {scenePath}", loadFailure);
                    loadingInfo.UpdateLoadingStatus(loadingMapLogMsg, Mathf.RoundToInt((totalScenesToLoad - (float)scenesToLoad) / totalScenesToLoad * 100));
                    yield return null;
                }
                if (loadFailure != null)
                    throw new InvalidOperationException("Vanilla asset harvesting failed", loadFailure);
            }
            if (skippedStreamerScenes > 0)
                Mapify.LogInfo($"Vanilla harvest: stopped early after collecting all streamer templates (skipped {skippedStreamerScenes} of {names.Length} Far scenes)");
            if (scenesToLoad != 0)
                throw new InvalidOperationException($"Asset harvesting left {scenesToLoad} scenes unprocessed");

            DisplayLoadingInfo_OnLoadingStatusChanged_Patch.what = null;

            Mapify.LogInfo($"Vanilla scenes unloaded ({loadTimer.Elapsed.TotalSeconds - bundlesSeconds:F2}s harvest, {loadTimer.Elapsed.TotalSeconds:F2}s elapsed)");
            TemplateSanitizer.LogSummary();
            MonoBehaviourDisablerPatch.EnableAll();
            DetourIntegrity.CheckAll("after harvesting");

            SetLevelInfo(mapInfo);
            SetupStreamer(wsi.gameObject, mapInfo);

            InitializeLists();
            WorldStreamingInit_Awake_Patch.CanInitialize = true;

            foreach (VanillaAsset nonInstantiatableAsset in Enum.GetValues(typeof(VanillaAsset)).Cast<VanillaAsset>().Where(e => !AssetCopier.InstantiatableAssets.Contains(e)))
            {
                if (ChunkVanillaScenery.IsNativeScenery(nonInstantiatableAsset))
                    Mapify.LogWarning($"Native scenery template {nonInstantiatableAsset} was not found in stock Derail Valley.");
                else
                    Mapify.LogError($"VanillaAsset {nonInstantiatableAsset} wasn't set in the AssetCopier! You MUST fix this!");
            }

            // Auto-save won't work without this line.
            SaveGameManager.Instance.disableAutosave = false;
        }

        private static void SetLevelInfo(MapInfo mapInfo)
        {
            LevelInfo levelInfo = SingletonBehaviour<LevelInfo>.Instance;
            levelInfo.terrainSize = mapInfo.terrainSize;
            levelInfo.waterLevel = mapInfo.waterLevel;
            levelInfo.worldSize = new Vector3(mapInfo.worldSize, levelInfo.worldSize.y, mapInfo.worldSize);
            levelInfo.worldOffset = Vector3.zero;
            levelInfo.defaultSpawnPosition = mapInfo.defaultSpawnPosition;
            levelInfo.defaultSpawnRotation = mapInfo.defaultSpawnRotation;
            levelInfo.newCareerSpawnPosition = mapInfo.defaultSpawnPosition;
            levelInfo.newCareerSpawnRotation = mapInfo.defaultSpawnRotation;
            levelInfo.enforceBoundary = true;
            levelInfo.worldBoundaryMargin = mapInfo.worldBoundaryMargin;
            // HazmatTileManager keeps one record per streamed terrain, in an array sized from these when
            // the TerrainGrid initializes (always later: the map's terrain scene creates the grid). Left
            // at the vanilla 32 and 1,024, any terrain at x or y >= 32 threw in the grid's load and
            // unload events and froze terrain streaming. heightMapResolution and splatResolution stay
            // vanilla: hazmat uses them only for a tile normal it never reads and a debug button.
            levelInfo.terrainSpan = TerrainGridShape.HazmatTerrainSpan(mapInfo.terrainCount);
            levelInfo.splatsCount = TerrainGridShape.HazmatSplatsCount(mapInfo.terrainCount);
            Mapify.LogInfo($"Terrain grid: {levelInfo.terrainSpan} x {levelInfo.terrainSpan} terrains of {mapInfo.terrainSize} m; " +
                           "hazmat spills do not paint the terrain on custom maps");
            // The paper maps' window; LevelInfo.WorldSize above stays the whole world.
            MapWindows.Set(mapInfo);
            Mapify.LogInfo(MapWearScalePatches.SetForMap(mapInfo.worldSize));
        }

        private static void ShowLoadingScreenImage(MapInfo mapInfo)
        {
            Mapify.LogInfo("Showing custom loading screen image");

            var randomImageIndex = Random.Range(0, mapInfo.LoadingScreenImages.Length);
            var customImage = mapInfo.LoadingScreenImages[randomImageIndex];

            var randomScreenPicker = Object.FindObjectsOfType<RandomScreenPicker>().FirstOrDefault();
            if (randomScreenPicker is null)
            {
                Mapify.LogError($"can't find {nameof(RandomScreenPicker)}");
                return;
            }

            randomScreenPicker.displayComponent.texture = customImage;
        }

        private static void ShowLoadingScreenLogo(Texture2D loadingScreenLogo)
        {
            if (loadingScreenLogo == null)
            {
                Mapify.LogDebug("Skipping loading screen logo, it is null");
                return;
            }

            Mapify.LogInfo("Showing custom loading screen logo");

            var canvasGameObject = Object.FindObjectsOfType<GameObject>().FirstOrDefault(gameObject => gameObject.name == "LogoImage_alignedByHand");
            if (canvasGameObject is null)
            {
                Mapify.LogError("cant find canvasGameObject");
                return;
            }

            // set the image
            canvasGameObject.GetComponent<CanvasRenderer>().SetTexture(loadingScreenLogo);
        }

        private static void PlayLoadingScreenMusic(AudioClip loadingScreenMusic)
        {
            if (loadingScreenMusic == null) return;

            Mapify.LogInfo("Playing custom loading screen music");
            var mainMenuMusicSource = GameObject.Find("Audio Source - main menu music")?.GetComponent<AudioSource>();
            if (!mainMenuMusicSource)
            {
                Mapify.LogWarning(nameof(PlayLoadingScreenMusic)+": can't find audio source. This is normal if the user has muted music in DV settings");
                return;
            }

            mainMenuMusicSource.Pause();
            mainMenuMusicSource.clip = loadingScreenMusic;
            mainMenuMusicSource.Play();
        }

        /// <summary>
        ///     The map's scene streamer. Build 99 tells its two streamers apart by name and
        ///     logs an error for one whose name has neither "near" nor "far"; the map's single
        ///     streamer takes the far role. The patches on
        ///     <see cref="WorldStreamingInit.IsSceneAndTerrainRegionLoaded"/> and
        ///     <see cref="WorldStreamingInit.IsSceneAndTerrainCellLoaded"/> query it directly.
        /// </summary>
        internal const string STREAMER_NAME = "[map streamer far]";

        private static void SetupStreamer(GameObject parent, MapInfo mapInfo)
        {
            GameObject streamerObj = parent.NewChild(STREAMER_NAME);
            streamerObj.tag = Streamer.STREAMERTAG;
            streamerObj.SetActive(false);

            SceneCollection collection = streamerObj.AddComponent<SceneCollection>();
            JsonUtility.FromJsonOverwrite(mapInfo.sceneSplitData, collection);
            if (collection.names == null || collection.names.Length == 0)
            {
                // A streamer with no scenes will mark all positions as unloaded, and the game will get stuck on the loading screen.
                Mapify.LogInfo("No streamer scenes found, destroying!");
                Object.Destroy(streamerObj);
                return;
            }

            Streamer streamer = streamerObj.AddComponent<Streamer>();
            streamer.streamerActive = false;
            // Streamer.Start logs an error without a concurrency manager. One parallel load is
            // the streamer's own fallback without one, so loading is unchanged.
            var concurrency = streamerObj.AddComponent<StreamerConcurrentManager>();
            concurrency.maxParallelSceneLoading = 1;
            streamer.concurrentManager = concurrency;
            ushort size = mapInfo.worldLoadingRingSize;
            streamer.loadingRange = new Vector3(size, 0, size);
            // 1-chunk deload hysteresis prevents chunk load/unload thrashing along tile seams.
            streamer.deloadingRange = new Vector3(size + 1, 0, size + 1);
            streamer.destroyTileDelay = 1.3f;
            streamer.sceneLoadWaitFrames = 1;
            streamer.sceneCollection = collection;
            StreamingChunkSet chunks = MapStreamerChunks.Register(streamer, collection, mapInfo.worldSize);
            if (chunks == null)
                Mapify.LogWarning($"Map streamer: unexpected chunk layout ({collection.xSize} x {collection.ySize} x {collection.zSize} m); every chunk must have a scene");
            else
                Mapify.LogInfo($"Map streamer: {chunks.Count} chunk scenes on a {chunks.ChunksPerAxis} x {chunks.ChunksPerAxis} grid; " +
                               $"{Mathf.Max(0, chunks.ChunksPerAxis * chunks.ChunksPerAxis - chunks.Count)} chunks without a scene count as loaded");

            var streamerInit = streamerObj.AddComponent<StreamerInit>();
            streamerInit.streamer = streamer;

            streamerObj.SetActive(true);
        }

        private static void OnSceneLoad(Scene scene, LoadSceneMode mode)
        {
            try { HandleSceneLoad(scene); }
            catch (Exception error)
            {
                loadFailure = error;
                Mapify.LogException($"Failed to initialize scene '{scene.path}'", error);
                // Before initialization, LoadMapCore observes this fault on its
                // next step. Afterward, a scene initializer failure must abort.
                if (WorldStreamingInit_Awake_Patch.CanInitialize)
                {
                    Cleanup();
                    SceneSwitcher.SwitchToScene(DVScenes.MainMenu);
                }
            }
        }

        private static void HandleSceneLoad(Scene scene)
        {
            if (scene.buildIndex == (int)DVScenes.MainMenu)
            {
                Cleanup();
                return;
            }

            WorldStreamingInit wsi = SingletonBehaviour<WorldStreamingInit>.Instance;
            if (wsi == null) return;
            if (scene.path == wsi.terrainsScenePath)
            {
                Mapify.LogInfo($"Loaded terrain scene at {wsi.terrainsScenePath}");
                new TerrainSceneInitializer(scene).Run();
            }
            else if (scene.path == wsi.railwayScenePath)
            {
                Mapify.LogInfo($"Loaded railway scene at {wsi.railwayScenePath}");
                new RailwaySceneInitializer(scene).Run();
            }
            else if (scene.path == wsi.gameContentScenePath)
            {
                Mapify.LogInfo($"Loaded game content scene at {wsi.gameContentScenePath}");
                new GameContentSceneInitializer(scene).Run();
            }
            else if (scene.path == originalRailwayScenePath)
            {
                Mapify.LogInfo($"Loaded vanilla railway scene at {originalRailwayScenePath}");
                vanillaSceneUnload = new RailwayCopier().CopyAssets(scene);
                scenesToLoad--;
            }
            else if (scene.path == originalGameContentScenePath)
            {
                Mapify.LogInfo($"Loaded vanilla game content scene at {originalGameContentScenePath}");
                vanillaSceneUnload = new GameContentCopier().CopyAssets(scene);
                scenesToLoad--;
            }
            else if (VANILLA_STREAMER_SCENE_PATTERN.IsMatch(scene.name))
            {
                vanillaSceneUnload = new StreamerCopier().CopyAssets(scene);
                scenesToLoad--;
            }
        }

        private static void InitializeLists()
        {
            StationController.allStations = new List<StationController>();
            CashRegisterBase.allCashRegisters = new List<CashRegisterBase>();
        }

        private static void Cleanup()
        {
            // Every step runs even if an earlier one fails. A partial cleanup would
            // leave the map marked as loaded and reject every later map load.
            CleanupStep("harvest gates", MonoBehaviourDisablerPatch.EnableAll);
            CleanupStep("world map", WorldMapSetup.Cleanup);
            CleanupStep("custom booklet items", CustomBookletItems.Clear);
            CleanupStep("custom booklets", CustomBookletStore.Clear);
            CleanupStep("switch books", SwitchBookRegistry.Clear);
            CleanupStep("one-shot spawners", StationLocoSpawner_Update_Patch.Reset);
            CleanupStep("map window", MapWindows.Clear);
            CleanupStep("passive wear scale", MapWearScalePatches.Clear);
            CleanupStep("water surfaces", () => WaterSurface.UseMaterial(null, -1));
            CleanupStep("turnout track clips", TurnoutTrackClips.Clear);
            CleanupStep("track component cache", TrackComponentCache.Clear);
            CleanupStep("authored speed profiles", RsgAuthoredProfiles.Clear);
            CleanupStep("loaded map", Maps.UnregisterLoadedMap);
            SceneManager.sceneLoaded -= OnSceneLoad;
            WorldStreamingInit_Awake_Patch.CanInitialize = false;
            WorldStreamingInit_Awake_Patch.CanLoad = false;
            WorldStreamingInit_Patches_Shared.streamers = null;
            CleanupStep("map streamer chunks", MapStreamerChunks.Clear);
            CleanupStep("terrain grid setup", TerrainGridSetup.Cleanup);
            CleanupStep("terrain bundle cache", TerrainBundleCache.Clear);
            CleanupStep("hazmat terrain warning", HazmatTerrainChunks.Reset);
            CleanupStep("vanilla templates", AssetCopier.Cleanup);
            GameContentCopier.Reset();
            originalRailwayScenePath = null;
            originalGameContentScenePath = null;
            scenesToLoad = 0;
            vanillaSceneUnload = null;

            foreach (AssetBundle bundle in loadedAssetBundles ?? Enumerable.Empty<AssetBundle>())
            {
                if (bundle != null)
                    CleanupStep("map asset bundle", () => bundle.Unload(true));
            }

            loadedAssetBundles = null;
            loadFailure = null;
            CleanupStep("map translations", Locale.UnloadMapCSV);
            isMapLoaded = false;
        }

        private static void CleanupStep(string name, Action step)
        {
            try { step(); }
            catch (Exception error) { Mapify.LogException($"Map cleanup step failed: {name}", error); }
        }
    }
}
