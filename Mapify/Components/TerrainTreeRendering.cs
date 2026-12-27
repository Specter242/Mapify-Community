using System;
using System.Collections.Generic;
using DV.TerrainSystem;
using DV.Utils;
using Mapify.Editor;
using Mapify.Map;
using UnityEngine;

namespace Mapify.Components
{
    /// <summary>
    /// Draws terrain trees with <see cref="TreeRenderer"/> on tiles whose tree
    /// prototypes carry a <see cref="TreeImpostor"/>. Unity's terrain trees keep the
    /// position they were built at, so after a floating-origin shift they would
    /// stand 100 m away from their terrain; the renderer draws relative to each
    /// terrain's current position instead. The game's vegetation quality setting
    /// scales the LOD distances, and OFF hides the trees.
    /// </summary>
    public class TerrainTreeRendering : MonoBehaviour
    {
        private const float PreferencePollSeconds = 1f;
        private const float TerrainPollSeconds = 1f;
        private const float ReportSeconds = 30f;
        private static readonly float[] QualityScales = { 0f, 0.4f, 0.55f, 0.7f, 0.85f, 1f, 1.15f, 1.3f };
        private TreeRenderer trees;
        private readonly List<Terrain> terrains = new List<Terrain>();
        private readonly Dictionary<GameObject, Terrain> terrainCache = new Dictionary<GameObject, Terrain>();
        private float nextPreferencePoll;
        private float nextTerrainPoll;
        private bool terrainsDirty = true;
        private bool hidden;

        // Performance report, written to Player.log every ReportSeconds.
        private readonly System.Diagnostics.Stopwatch frameWatch = new System.Diagnostics.Stopwatch();
        private readonly System.Diagnostics.Stopwatch renderWatch = new System.Diagnostics.Stopwatch();
        private int renderedFrame = -1;
        private double lastRenderMs;
        private bool lastRendered;
        private float nextReport;
        private int reportFrames, reportBuilds, reportCacheHits;
        private double reportCpu, reportCpuMax, reportBuildMax, reportUnscaled;
        private long reportNear, reportLod0, reportLod1, reportShadows, reportShadowLod1, reportFading, reportNearCalls, reportImpostorCalls, reportCandidates, reportTracked;

        private void Awake()
        {
            if (!TreeRenderer.Supported)
            {
                Mapify.LogWarning("This GPU lacks compute buffers or instancing; custom terrain trees are not drawn");
                enabled = false;
                return;
            }
            trees = new TreeRenderer
            {
                MaxBuildsPerFrame = 1,
                AsyncBuild = true,
                CompressLodBias = true,
                ShadowLod1Distance = 60f,
                MaxLod0Distance = 180f,
                MaxLod1Distance = 340f,
                MaxCachedTiles = 64,
                ClearTerrainTreeInstancesAfterBuild = true,
            };
        }

        private void LateUpdate()
        {
            if (Maps.IsDefaultMap) return;
            TerrainGrid grid = SingletonBehaviour<TerrainGrid>.Instance;
            if (grid == null || grid.generatedTerrains == null) return;
            if (Time.unscaledTime >= nextPreferencePoll)
            {
                nextPreferencePoll = Time.unscaledTime + PreferencePollSeconds;
                ApplyQuality();
            }
            int built = 0;
            double buildMs = 0;
            if (terrainsDirty || trees.HasUnbuiltTerrains || Time.unscaledTime >= nextTerrainPoll)
            {
                terrainsDirty = false;
                nextTerrainPoll = Time.unscaledTime + TerrainPollSeconds;
                frameWatch.Restart();
                terrains.Clear();
                for (int i = 0; i < grid.generatedTerrains.Count; i++)
                {
                    GameObject go = grid.generatedTerrains[i];
                    if (go == null || !go.activeInHierarchy) continue;
                    if (!terrainCache.TryGetValue(go, out Terrain terrain))
                    {
                        terrain = go.GetComponent<Terrain>();
                        terrainCache[go] = terrain;
                    }
                    if (terrain != null && terrain.terrainData != null) terrains.Add(terrain);
                }
                built = trees.SetTerrains(terrains);
                buildMs = frameWatch.Elapsed.TotalMilliseconds;
            }
            else if (trees.HasPendingBuilds)
            {
                frameWatch.Restart();
                built = trees.PollPendingBuilds();
                buildMs = frameWatch.Elapsed.TotalMilliseconds;
            }
            // The draws themselves are submitted in OnCameraPreCull; count the last render here.
            Accumulate(built, buildMs, buildMs + lastRenderMs, lastRendered);
            lastRenderMs = 0;
            lastRendered = false;
        }

        private void OnTerrainDataChanged(TerrainData _, Vector2Int __) => terrainsDirty = true;

        private void OnEnable()
        {
            terrainsDirty = true;
            Camera.onPreCull += OnCameraPreCull;
            TerrainGrid.TerrainDataLoaded += OnTerrainDataChanged;
            TerrainGrid.TerrainDataAboutToBeUnloaded += OnTerrainDataChanged;
        }

        private void OnDisable()
        {
            Camera.onPreCull -= OnCameraPreCull;
            TerrainGrid.TerrainDataLoaded -= OnTerrainDataChanged;
            TerrainGrid.TerrainDataAboutToBeUnloaded -= OnTerrainDataChanged;
        }

        /// <summary>
        /// Submit this frame's tree draws for the player camera just before it culls, so draws
        /// exist only for a camera that really renders. Draws queued with Graphics.DrawMesh* for
        /// a camera that does not render that frame (the game paused in the background, a loading
        /// screen) stay allocated until it renders again, and Unity then logs "deleting an
        /// allocation that is older than its permitted lifetime of 4 frames" for each of them.
        /// </summary>
        private void OnCameraPreCull(Camera camera)
        {
            if (Maps.IsDefaultMap) return;
            if (trees == null || hidden || camera == null || camera != PlayerManager.ActiveCamera || renderedFrame == Time.frameCount) return;
            renderedFrame = Time.frameCount;
            renderWatch.Restart();
            trees.Render(camera);
            lastRenderMs = renderWatch.Elapsed.TotalMilliseconds;
            lastRendered = true;
        }

        private void Accumulate(int built, double buildMs, double cpuMs, bool rendered)
        {
            reportFrames++;
            reportUnscaled += Time.unscaledDeltaTime;
            reportCpu += cpuMs;
            reportCpuMax = Math.Max(reportCpuMax, cpuMs);
            reportBuilds += built;
            if (built > 0) reportBuildMax = Math.Max(reportBuildMax, buildMs);
            if (rendered)
            {
                TreeRenderer.Statistics f = trees.LastFrame;
                reportNear += f.NearInstances;
                reportLod0 += f.Lod0Instances;
                reportLod1 += f.Lod1Instances;
                reportShadows += f.ShadowCasters;
                reportShadowLod1 += f.ShadowLod1Casters;
                reportFading += f.FadingInstances;
                reportNearCalls += f.NearDrawCalls;
                reportImpostorCalls += f.ImpostorDrawCalls;
                reportCandidates += f.ImpostorCandidates;
                reportTracked += f.TrackedImpostors;
                reportCacheHits += f.CacheHits;
            }
            if (Time.unscaledTime < nextReport) return;
            if (nextReport > 0 && reportFrames > 0)
            {
                double n = reportFrames;
                TreeRenderer.Statistics last = trees.LastFrame;
                Debug.Log($"[Mapify trees] {reportUnscaled:F0} s, {n / Math.Max(reportUnscaled, 1e-3):F0} fps: tree CPU {reportCpu / n:F2} ms/frame " +
                          $"(max {reportCpuMax:F2}); near meshes {reportNear / n:F0} (LOD0 {reportLod0 / n:F0}, LOD1 {reportLod1 / n:F0}, " +
                          $"fading {reportFading / n:F0}, shadow casters {reportShadows / n:F0} [{reportShadowLod1 / n:F0} LOD1]) in {reportNearCalls / n:F1} draws; " +
                          $"impostors {reportImpostorCalls / n:F1} draws over {reportCandidates / n:F0} candidates ({reportTracked / n:F0} tracked); " +
                          $"{last.Tiles} tiles, {last.LoadedInstances:N0} trees loaded; {reportBuilds} tiles built (max {reportBuildMax:F1} ms, {reportCacheHits} cached); " +
                          $"distance scale {trees.DistanceScale:F2}, LOD bias {QualitySettings.lodBias:F1} (eff {last.EffectiveBias:F2}), shadow distance " +
                          $"{Mathf.Min(trees.ShadowDistance, QualitySettings.shadowDistance):F0} m{(hidden ? ", hidden" : "")}");
            }
            nextReport = Time.unscaledTime + ReportSeconds;
            reportFrames = reportBuilds = reportCacheHits = 0;
            reportCpu = reportCpuMax = reportBuildMax = reportUnscaled = 0;
            reportNear = reportLod0 = reportLod1 = reportShadows = reportShadowLod1 = reportFading = reportNearCalls = reportImpostorCalls = reportCandidates = reportTracked = 0;
        }

        /// <summary>Map Derail Valley's vegetation quality (OFF ... ULTRA_HIGH) to a distance scale.</summary>
        private void ApplyQuality()
        {
            int level = 5; // HIGH, the game's default
            try
            {
                level = GamePreferences.Get<int>(Preferences.VegetationQualityIndex);
            }
            catch (Exception e)
            {
                Mapify.LogDebug($"Vegetation quality preference unavailable: {e.Message}");
            }
            hidden = level <= 0;
            trees.DistanceScale = QualityScales[Mathf.Clamp(level, 0, QualityScales.Length - 1)];
        }

        private void OnDestroy()
        {
            trees?.Dispose();
            trees = null;
        }

        /// <summary>Diagnostics for the console.</summary>
        public string Status() => trees == null
            ? "custom terrain trees disabled"
            : $"custom terrain trees: scale {trees.DistanceScale:F2}{(hidden ? " (hidden)" : "")}; {trees.LastFrame.TilesDrawn}/{trees.LastFrame.Tiles} tiles drawn, " +
              $"{trees.LastFrame.LoadedInstances:N0} loaded, {trees.LastFrame.NearInstances:N0} near meshes ({trees.LastFrame.ShadowCasters:N0} casting shadows) " +
              $"in {trees.LastFrame.NearDrawCalls} calls, {trees.LastFrame.ImpostorDrawCalls} impostor calls, {trees.LastFrame.CpuMilliseconds:F2} ms";
    }
}
