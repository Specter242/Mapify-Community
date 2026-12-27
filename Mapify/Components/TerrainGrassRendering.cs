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
    /// Draws terrain grass and wildflowers with <see cref="GrassRenderer"/> on tiles whose
    /// detail prototypes carry a <see cref="GrassPrototype"/>. Unity's own detail renderer
    /// is turned off on those tiles. The game's vegetation quality setting scales the
    /// draw distance and density like the game's own (Vegetation Studio) grass: OFF and
    /// MEGA_LOW hide it, HIGH draws each prototype to its own distance.
    /// </summary>
    public class TerrainGrassRendering : MonoBehaviour
    {
        private const float PreferencePollSeconds = 1f;
        private const float TerrainPollSeconds = 5f;
        private const float ReportSeconds = 30f;
        private GrassRenderer grass;
        private readonly List<Terrain> terrains = new List<Terrain>();
        private readonly Dictionary<GameObject, Terrain> terrainCache = new Dictionary<GameObject, Terrain>();
        private float nextPreferencePoll;
        private float nextTerrainPoll;
        private bool terrainsDirty = true;
        private int quality = 5;

        // Performance report, written to Player.log every ReportSeconds.
        private readonly System.Diagnostics.Stopwatch frameWatch = new System.Diagnostics.Stopwatch();
        private readonly System.Diagnostics.Stopwatch renderWatch = new System.Diagnostics.Stopwatch();
        private int renderedFrame = -1;
        private double lastRenderMs, lastSetMs, lastTotalCpuMs;
        private bool lastRendered;
        private float nextReport;
        private int reportFrames, reportBuilt;
        private double reportCpu, reportCpuMax, reportBuild, reportUnscaled;
        private long reportCellsDrawn, reportDraws, reportInstances, reportLoaded;

        private void Awake()
        {
            if (!GrassRenderer.Supported)
            {
                Mapify.LogWarning("This GPU lacks compute buffers or instancing; custom terrain grass is not drawn");
                enabled = false;
                return;
            }
            grass = new GrassRenderer
            {
                AsyncBuild = true,
                MaxBuildsPerFrame = 1,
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
            double setMs = 0;
            if (terrainsDirty || Time.unscaledTime >= nextTerrainPoll)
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
                grass.SetTerrains(terrains);
                setMs = frameWatch.Elapsed.TotalMilliseconds;
            }
            // The draws themselves are submitted in OnCameraPreCull; count the last render here.
            lastSetMs = setMs;
            lastTotalCpuMs = setMs + lastRenderMs;
            Accumulate(lastTotalCpuMs, lastRendered);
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
        /// Submit this frame's grass draws for the player camera just before it culls, so draws
        /// exist only for a camera that really renders. Draws queued with Graphics.DrawMesh* for
        /// a camera that does not render that frame (the game paused in the background, a loading
        /// screen) stay allocated until it renders again, and Unity then logs "deleting an
        /// allocation that is older than its permitted lifetime of 4 frames" for each of them.
        /// </summary>
        private void OnCameraPreCull(Camera camera)
        {
            if (Maps.IsDefaultMap) return;
            if (grass == null || camera == null || camera != PlayerManager.ActiveCamera || renderedFrame == Time.frameCount) return;
            renderedFrame = Time.frameCount;
            renderWatch.Restart();
            grass.Render(camera);
            lastRenderMs = renderWatch.Elapsed.TotalMilliseconds;
            lastRendered = true;
        }

        private void Accumulate(double cpuMs, bool rendered)
        {
            reportFrames++;
            reportUnscaled += Time.unscaledDeltaTime;
            reportCpu += cpuMs;
            reportCpuMax = Math.Max(reportCpuMax, cpuMs);
            if (rendered)
            {
                GrassRenderer.Statistics f = grass.LastFrame;
                reportBuilt += f.CellsBuilt;
                reportBuild += f.BuildMilliseconds;
                reportCellsDrawn += f.CellsDrawn;
                reportDraws += f.DrawCalls;
                reportInstances += f.InstancesDrawn;
                reportLoaded += f.InstancesLoaded;
            }
            if (Time.unscaledTime < nextReport) return;
            if (nextReport > 0 && reportFrames > 0)
            {
                double n = reportFrames;
                GrassRenderer.Statistics last = grass.LastFrame;
                Debug.Log($"[Mapify grass] {reportUnscaled:F0} s, {n / Math.Max(reportUnscaled, 1e-3):F0} fps: grass CPU {reportCpu / n:F2} ms/frame " +
                          $"(max {reportCpuMax:F2}); {reportCellsDrawn / n:F1} cells drawn in {reportDraws / n:F1} draws, " +
                          $"{reportInstances / n:F0} plants submitted, {reportLoaded / n:F0} loaded in {last.CellsLoaded} cells; " +
                          $"{reportBuilt} cells built ({(reportBuilt > 0 ? reportBuild / reportBuilt : 0):F2} ms each); {last.Tiles} grass tiles; " +
                          $"quality {quality}: distance scale {grass.DistanceScale:F2}, density {grass.Density:F2}");
            }
            nextReport = Time.unscaledTime + ReportSeconds;
            reportFrames = reportBuilt = 0;
            reportCpu = reportCpuMax = reportBuild = reportUnscaled = 0;
            reportCellsDrawn = reportDraws = reportInstances = reportLoaded = 0;
        }

        /// <summary>Map Derail Valley's vegetation quality (OFF ... ULTRA_HIGH) to distance and density.</summary>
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
            quality = level;
            grass.ApplyQuality(level);
        }

        private void OnDestroy()
        {
            grass?.Dispose();
            grass = null;
        }

        /// <summary>Diagnostics for the console.</summary>
        public string Status() => grass == null
            ? "custom terrain grass disabled"
            : $"custom terrain grass: quality {quality}, distance scale {grass.DistanceScale:F2}, density {grass.Density:F2}; " +
              $"{grass.LastFrame.Tiles} tiles, {grass.LastFrame.CellsLoaded} cells ({grass.LastFrame.InstancesLoaded:N0} plants) loaded, " +
              $"{grass.LastFrame.CellsDrawn} drawn in {grass.LastFrame.DrawCalls} calls ({grass.LastFrame.InstancesDrawn:N0} plants), " +
              $"{grass.LastFrame.CpuMilliseconds:F2} ms";
    }
}
