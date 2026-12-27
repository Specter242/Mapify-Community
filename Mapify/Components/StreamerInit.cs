// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Mapify.Editor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mapify;

/// <summary>
/// Adds streaming scenes to our Streamer when they're loaded, and time-slices
/// ChunkVanillaScenery instantiation across frames to avoid chunk-load hitches.
/// </summary>
public class StreamerInit : MonoBehaviour
{
    private const double PopulateBudgetMs = 1.5;
    private const int MaxSpawnsPerFrame = 16;

    public Streamer streamer;
    private HashSet<string> sceneNames;
    private readonly Queue<ChunkVanillaScenery> populateQueue = new Queue<ChunkVanillaScenery>();
    private Coroutine populateRoutine;

    private void Awake()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        populateQueue.Clear();
        populateRoutine = null;
    }

    private void EnsureSceneNames()
    {
        if (sceneNames != null || streamer == null || streamer.sceneCollection == null || streamer.sceneCollection.names == null)
            return;
        sceneNames = new HashSet<string>(streamer.sceneCollection.names.Length);
        foreach (string n in streamer.sceneCollection.names)
        {
            sceneNames.Add(n);
            if (n != null && n.EndsWith(".unity"))
                sceneNames.Add(n.Substring(0, n.Length - 6));
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode _)
    {
        EnsureSceneNames();
        if (sceneNames == null || !sceneNames.Contains(scene.name)) return;

        if (Mapify.Settings != null && Mapify.Settings.VerboseLogging)
            Mapify.LogDebug($"{nameof(StreamerInit)}.{nameof(OnSceneLoaded)}: adding {scene.name} to streamer");
        if (scene.rootCount == 0)
        {
            var chunkRoot = new GameObject(scene.name);
            SceneManager.MoveGameObjectToScene(chunkRoot, scene);
            streamer.AddSceneGO(scene.name, chunkRoot);
            return;
        }
        var root = scene.GetRootGameObjects().First();
        var sceneries = root.GetComponentsInChildren<ChunkVanillaScenery>(true);
        if (sceneries.Length > 0)
        {
            for (int i = 0; i < sceneries.Length; i++)
                populateQueue.Enqueue(sceneries[i]);
            if (populateRoutine == null)
                populateRoutine = StartCoroutine(ProcessPopulateQueue());
        }
        streamer.AddSceneGO(scene.name, root);
    }

    private IEnumerator ProcessPopulateQueue()
    {
        var watch = new Stopwatch();
        while (populateQueue.Count > 0)
        {
            ChunkVanillaScenery scenery = populateQueue.Dequeue();
            if (scenery == null) continue;
            var placements = scenery.placements;
            if (placements == null || placements.Length == 0) continue;

            // A tile's replacement is atomic so one missing stock prefab keeps the stand-in intact.
            if (scenery.hideStandInRenderers)
            {
                bool missing = false;
                for (int i = 0; i < placements.Length; i++)
                {
                    if (!AssetCopier.HasTemplate(placements[i].asset))
                    {
                        missing = true;
                        break;
                    }
                }
                if (missing) continue;
            }

            int spawnedThisFrame = 0;
            watch.Restart();
            for (int i = 0; i < placements.Length; i++)
            {
                if (scenery == null) break;
                var placement = placements[i];
                if (!AssetCopier.HasTemplate(placement.asset)) continue;
                GameObject instance = placement.keepColliders
                    ? AssetCopier.Instantiate(placement.asset, active: false, originShift: false)
                    : AssetCopier.InstantiateWithoutColliders(placement.asset, active: false, originShift: false);
                Transform tr = instance.transform;
                tr.SetParent(scenery.transform, false);
                tr.localPosition = placement.localPosition;
                tr.localRotation = placement.localRotation;
                tr.localScale = placement.localScale;
                instance.SetActive(true);
                spawnedThisFrame++;
                if (spawnedThisFrame >= MaxSpawnsPerFrame || watch.Elapsed.TotalMilliseconds >= PopulateBudgetMs)
                {
                    yield return null;
                    spawnedThisFrame = 0;
                    watch.Restart();
                }
            }
            if (scenery != null && scenery.hideStandInRenderers)
            {
                foreach (var renderer in scenery.GetComponents<Renderer>())
                    renderer.forceRenderingOff = true;
            }
        }
        populateRoutine = null;
    }
}
