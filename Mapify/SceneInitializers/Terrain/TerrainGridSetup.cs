// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Collections.Generic;
using DV.TerrainSystem;
using DV.Utils;
using Mapify.Components;
using Mapify.Map;
using Mapify.Utils;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mapify.SceneInitializers.Terrain
{
    [SceneSetupPriority(int.MinValue)]
    public class TerrainGridSetup : SceneSetup
    {
        public override void Run()
        {
            GameObject gridObject = WorldMover.OriginShiftParent.gameObject.NewChildWithPosition("TerrainGrid", new Vector3(0, Maps.LoadedMap.terrainHeight, 0));
            gridObject.SetActive(false);
            TerrainGrid grid = gridObject.AddComponent<TerrainGrid>();
            grid.loadingRingSize = Maps.LoadedMap.terrainLoadingRingSize;
            grid.addToVegetationStudio = false;
            grid.pixelError = Maps.LoadedMap.terrainPixelError;
            grid.drawInstanced = Maps.LoadedMap.terrainDrawInstanced;
            grid.vegetationReloadWaitFrames = 2;
            // Blast initial terrain tiles during the loading screen, then throttle to 1 concurrent
            // bundle load during live gameplay so background deserialization doesn't spike frames.
            grid.maxConcurrentLoads = LoadingScreenManager.IsLoading ? 12 : 1;
            // TerrainGrid assigns this field to every streamed collider. Setting
            // only the grid object's layer leaves the tiles on Default.
            grid.terrainLayer = LayerMask.NameToLayer("Terrain");
            if (grid.terrainLayer < 0) throw new System.InvalidOperationException("The game has no Terrain layer");
            Layer.Terrain.Apply(grid);
            // Terrain trees whose prototypes carry a TreeImpostor are drawn by Mapify,
            // which follows the floating origin (Unity's own terrain trees do not).
            gridObject.AddComponent<TerrainTreeRendering>();
            // Terrain details whose prototypes carry a GrassPrototype (grass, wildflowers) are
            // drawn by Mapify too, near the camera, following the floating origin.
            gridObject.AddComponent<TerrainGrassRendering>();
            // Per-ring terrain LOD / shadow / basemap tuning keeps inner tiles crisp while
            // trimming vertex and shadow-cascade work on distant and coarse filler tiles.
            gridObject.AddComponent<TerrainLodTuning>();
            TerrainGrid.Initialized += OnTerrainInitialized;
            WorldStreamingInit.LoadingFinished += OnWorldLoadingFinished;
            gridObject.SetActive(true);
            // TerrainGrid.Awake forces Application.backgroundLoadingPriority = Low (2 ms/frame).
            // Keep it High while the loading screen is active so initial streaming finishes fast.
            if (LoadingScreenManager.IsLoading)
                Application.backgroundLoadingPriority = ThreadPriority.High;
        }

        private static void OnWorldLoadingFinished()
        {
            WorldStreamingInit.LoadingFinished -= OnWorldLoadingFinished;
            Application.backgroundLoadingPriority = ThreadPriority.Low;
            TerrainGrid grid = SingletonBehaviour<TerrainGrid>.Instance;
            if (grid != null)
                grid.maxConcurrentLoads = 1;
        }

        internal static void Cleanup()
        {
            TerrainGrid.Initialized -= OnTerrainInitialized;
            WorldStreamingInit.LoadingFinished -= OnWorldLoadingFinished;
            Application.backgroundLoadingPriority = ThreadPriority.Low;
        }

        private static void OnTerrainInitialized()
        {
            TerrainGrid.Initialized -= OnTerrainInitialized;
            if (Maps.IsDefaultMap) return;
            foreach (GameObject obj in SingletonBehaviour<TerrainGrid>.Instance.generatedTerrains)
            {
                UnityEngine.Terrain terrain = obj.GetComponent<UnityEngine.Terrain>();
                terrain.materialTemplate = Maps.LoadedMap.terrainMaterial;
                terrain.basemapDistance = Maps.LoadedMap.terrainBasemapDistance;
                terrain.drawTreesAndFoliage = false;
            }
        }
    }

    /// <summary>
    /// Dynamically tunes per-tile heightmapPixelError, basemapDistance, and shadowCastingMode
    /// by horizontal distance from the player camera at 2 Hz (zero steady-state allocations).
    /// Inner tiles stay at full authored quality; outer-ring and coarse filler tiles drop
    /// terrain shadow casting (already beyond QualitySettings.shadowDistance) and relax
    /// distant mesh tessellation.
    /// </summary>
    internal sealed class TerrainLodTuning : MonoBehaviour
    {
        private const float PollSeconds = 0.5f;
        private readonly List<UnityEngine.Terrain> cachedTerrains = new List<UnityEngine.Terrain>();
        private float nextPoll;
        private bool cacheBuilt;

        private void LateUpdate()
        {
            // The map unregisters before Unity destroys the terrain components.
            if (Maps.IsDefaultMap || Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + PollSeconds;

            TerrainGrid grid = SingletonBehaviour<TerrainGrid>.Instance;
            if (grid == null || grid.generatedTerrains == null || grid.generatedTerrains.Count == 0) return;

            if (!cacheBuilt || cachedTerrains.Count != grid.generatedTerrains.Count)
            {
                cachedTerrains.Clear();
                for (int i = 0; i < grid.generatedTerrains.Count; i++)
                {
                    GameObject go = grid.generatedTerrains[i];
                    if (go != null)
                    {
                        var t = go.GetComponent<UnityEngine.Terrain>();
                        if (t != null) cachedTerrains.Add(t);
                    }
                }
                cacheBuilt = cachedTerrains.Count > 0;
            }

            Camera cam = PlayerManager.ActiveCamera;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;

            float basePixelError = Maps.LoadedMap.terrainPixelError;
            float baseBasemap = Maps.LoadedMap.terrainBasemapDistance;
            float shadowDist = QualitySettings.shadowDistance;

            for (int i = 0; i < cachedTerrains.Count; i++)
            {
                UnityEngine.Terrain t = cachedTerrains[i];
                if (t == null || !t.isActiveAndEnabled) continue;
                Apply(t, eye, basePixelError, baseBasemap, shadowDist);
            }
        }

        internal static void ApplyImmediate(UnityEngine.Terrain t)
        {
            if (Maps.IsDefaultMap || t == null) return;
            t.drawTreesAndFoliage = false;
            Camera cam = PlayerManager.ActiveCamera;
            if (cam == null) return;
            float basePixelError = Maps.LoadedMap.terrainPixelError;
            float baseBasemap = Maps.LoadedMap.terrainBasemapDistance;
            Apply(t, cam.transform.position, basePixelError, baseBasemap, QualitySettings.shadowDistance);
        }

        private static void Apply(UnityEngine.Terrain t, Vector3 eye, float basePixelError, float baseBasemap, float shadowDist)
        {
            TerrainData data = t.terrainData;
            if (data == null) return;

            Vector3 pos = t.GetPosition();
            Vector3 size = data.size;
            // Distance from camera to nearest point on tile's XZ footprint.
            float dx = eye.x < pos.x ? pos.x - eye.x : (eye.x > pos.x + size.x ? eye.x - (pos.x + size.x) : 0f);
            float dz = eye.z < pos.z ? pos.z - eye.z : (eye.z > pos.z + size.z ? eye.z - (pos.z + size.z) : 0f);
            float distSq = dx * dx + dz * dz;

            bool coarseFiller = data.heightmapResolution <= 65;
            float shadowMargin = shadowDist + 64f;
            ShadowCastingMode wantShadow = (!coarseFiller && distSq <= shadowMargin * shadowMargin)
                ? ShadowCastingMode.TwoSided
                : ShadowCastingMode.Off;
            if (t.shadowCastingMode != wantShadow)
                t.shadowCastingMode = wantShadow;

            float wantPixelError;
            float wantBasemap;
            if (coarseFiller)
            {
                wantPixelError = Mathf.Max(basePixelError, 20f);
                wantBasemap = Mathf.Min(baseBasemap, 350f);
            }
            else if (distSq <= 500f * 500f)
            {
                wantPixelError = basePixelError;
                wantBasemap = baseBasemap;
            }
            else if (distSq <= 1500f * 1500f)
            {
                wantPixelError = Mathf.Max(basePixelError, 9f);
                wantBasemap = Mathf.Min(baseBasemap, 650f);
            }
            else
            {
                wantPixelError = Mathf.Max(basePixelError, 16f);
                wantBasemap = Mathf.Min(baseBasemap, 350f);
            }

            if (Mathf.Abs(t.heightmapPixelError - wantPixelError) > 0.1f)
                t.heightmapPixelError = wantPixelError;
            if (Mathf.Abs(t.basemapDistance - wantBasemap) > 1f)
                t.basemapDistance = wantBasemap;
        }
    }
}
