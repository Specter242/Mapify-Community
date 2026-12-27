// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mapify.Editor.Utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mapify.Editor
{
    public static class SceneSplitter
    {
        private static bool isWaitingForCleanup;
        private static List<Scene> openedChunkScenes = new List<Scene>();

        private struct SplittedSceneInfo
        {
            public string name;
            public string path;
        }

        private struct StreamingObject
        {
            public GameObject baseGameObject;
            public int xChunk;
            public int zChunk;
        }

        public static SceneSplitData SplitScene(Scene editorScene, MapInfo mapInfo)
        {
            if (isWaitingForCleanup) throw new InvalidOperationException($"{nameof(SceneSplitter)}#{nameof(Cleanup)} must be called before {nameof(SceneSplitter)}#{nameof(SplitScene)} can be called again!");
            isWaitingForCleanup = true;

            EditorUtility.DisplayProgressBar("Mapify", "Splitting streaming scenes", 0.0f);

            int chunkSize = mapInfo.chunkSize;

            var streamingObjects = editorScene.GetRootGameObjects()
                .SelectMany(obj =>
                    obj.GetFirstComponentInChildren<LODGroup>()
                        .Cast<Component>()
                        .Concat(obj.GetFirstComponentInChildren<Renderer>())
                        // A scenery owner carries its subtree into the chunk with it.
                        .Where(component => component.GetComponentInParent<ChunkVanillaScenery>() == null)
                        .Concat(obj.GetComponentsInChildren<ChunkVanillaScenery>(true))
                        .Select(component => component.gameObject)
                        .Distinct()
                )
                .Select(obj => new StreamingObject
                {
                    baseGameObject = obj,
                    xChunk = Mathf.FloorToInt(obj.transform.position.x / chunkSize),
                    zChunk = Mathf.FloorToInt(obj.transform.position.z / chunkSize)
                })
                .ToArray();

            if (streamingObjects.Length == 0)
            {
                EditorUtility.ClearProgressBar();
                return new SceneSplitData();
            }

            int numChunksX = Mathf.CeilToInt(mapInfo.worldSize / chunkSize);
            int numChunksZ = Mathf.CeilToInt(mapInfo.worldSize / chunkSize);

            // Only chunks that hold something get a scene. An empty chunk scene costs an
            // asset import and a scene build at export (about 0.1 s each: 7 minutes for a
            // 66 x 66 grid) and loads nothing in game; the runtime counts a chunk without a
            // scene as loaded (StreamerSceneLoadedPatch). Objects outside the grid are
            // dropped, as before.
            foreach (var obj in streamingObjects)
            {
                var scenery = obj.baseGameObject.GetComponent<ChunkVanillaScenery>();
                if (scenery == null) continue;
                string error = SceneryError(scenery, numChunksX, chunkSize);
                if (error != null) throw new InvalidOperationException(error);
            }

            var occupied = streamingObjects
                .Where(obj => obj.xChunk >= 0 && obj.xChunk < numChunksX && obj.zChunk >= 0 && obj.zChunk < numChunksZ)
                .GroupBy(obj => new Vector2Int(obj.xChunk, obj.zChunk))
                .OrderBy(group => group.Key.x).ThenBy(group => group.Key.y)
                .ToArray();

            var splittedScenes = CreateSplitScenes(occupied.Select(group => group.Key).ToArray(), editorScene.name);
            openedChunkScenes = new List<Scene>();

            for (int i = 0; i < occupied.Length; i++)
            {
                int chunkX = occupied[i].Key.x, chunkZ = occupied[i].Key.y;
                Debug.Log($"Splitting scene ({chunkX}, {chunkZ})");
                EditorUtility.DisplayProgressBar("Mapify", $"Splitting streaming scene ({chunkX}, {chunkZ})", i / (float)occupied.Length);

                var splitted = splittedScenes[i];
                Scene chunkScene = EditorSceneManager.OpenScene(splitted.path, OpenSceneMode.Additive);
                openedChunkScenes.Add(chunkScene);

                GameObject chunkRoot = new GameObject(splitted.name);
                SceneManager.MoveGameObjectToScene(chunkRoot, chunkScene);

                foreach (var streamObj in occupied[i])
                {
                    var copy = Object.Instantiate(streamObj.baseGameObject, chunkRoot.transform, true);
                    if (copy.GetComponent<ChunkVanillaScenery>() != null)
                    {
                        copy.name = streamObj.baseGameObject.name;
                        copy.SetActive(streamObj.baseGameObject.activeInHierarchy);
                    }
                    else
                    {
                        // An otherwise streamable ancestor may also contain a scenery owner.
                        // The owner is exported separately to its own chunk.
                        foreach (var scenery in copy.GetComponentsInChildren<ChunkVanillaScenery>(true))
                            if (scenery != null)
                                Object.DestroyImmediate(scenery.gameObject);
                    }
                }

                // Objects cloned into an additive scene do not mark it dirty in batch mode.
                EditorSceneManager.MarkSceneDirty(chunkScene);
            }

            if (!EditorSceneManager.SaveScenes(openedChunkScenes.ToArray()))
                throw new IOException("Could not save the split streaming scenes.");
            EditorUtility.ClearProgressBar();

            return new SceneSplitData {
                names = splittedScenes.Select(x => x.name).ToArray(),
                xSize = chunkSize,
                ySize = 0, // We don't support vertical chunks
                zSize = chunkSize
            };
        }

        internal static string SceneryError(ChunkVanillaScenery scenery, int chunksPerAxis, int size)
        {
            if (size <= 0 || chunksPerAxis <= 0)
                return "Streaming scenery requires a positive map and chunk size.";
            if (scenery.transform.parent != null
                && scenery.transform.parent.GetComponentsInParent<ChunkVanillaScenery>(true).Length != 0)
                return $"Streaming scenery {scenery.name} is nested under another scenery batch.";

            var origin = scenery.transform.position;
            int x = Mathf.FloorToInt(origin.x / size), z = Mathf.FloorToInt(origin.z / size);
            if (x < 0 || x >= chunksPerAxis || z < 0 || z >= chunksPerAxis)
                return $"Streaming scenery {scenery.name} is outside the map's chunk grid.";
            foreach (var placement in scenery.placements ?? Array.Empty<ChunkVanillaScenery.Placement>())
            {
                var pos = scenery.transform.TransformPoint(placement.localPosition);
                if (!Finite(pos.x) || !Finite(pos.y) || !Finite(pos.z)
                    || Mathf.FloorToInt(pos.x / size) != x || Mathf.FloorToInt(pos.z / size) != z)
                    return $"Streaming scenery {scenery.name} has a placement outside its own chunk.";
                if (!ChunkVanillaScenery.IsNativeScenery(placement.asset))
                    return $"Streaming scenery {scenery.name} uses unsupported asset {placement.asset}.";
                Vector3 scale = placement.localScale;
                if (!Finite(scale.x) || !Finite(scale.y) || !Finite(scale.z) || scale.x == 0 || scale.y == 0 || scale.z == 0
                    || !(Mathf.Abs(Quaternion.Dot(placement.localRotation, placement.localRotation) - 1f) < .001f))
                    return $"Streaming scenery {scenery.name} has an invalid placement scale or rotation.";
            }
            return null;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static SplittedSceneInfo[] CreateSplitScenes(Vector2Int[] chunks, string editorSceneName)
        {
            EditorUtility.DisplayProgressBar("Mapify", "Creating split streaming scene", 0.0f);

            const string saveDir = Scenes.STREAMING_DIR;
            if (Directory.Exists(saveDir))
            {
                Directory.Delete(saveDir, true);
            }
            Directory.CreateDirectory(saveDir);

            var splittedScenes = new SplittedSceneInfo[chunks.Length];
            string firstScenePath = "";

            for (int i = 0; i < chunks.Length; i++)
            {
                int chunkX = chunks[i].x, chunkZ = chunks[i].y;
                EditorUtility.DisplayProgressBar("Mapify", $"Creating split streaming scene ({chunkX}, {chunkZ})", i / (float)chunks.Length);

                string sceneName = $"{editorSceneName}__x{chunkX}_z{chunkZ}";
                string scenePath = $"{saveDir}/{sceneName}.unity";

                if (i == 0)
                {
                    CreateEmptyScene(scenePath);
                    firstScenePath = scenePath;
                }
                else
                {
                    File.Copy(firstScenePath, scenePath);
                }

                splittedScenes[i] = new SplittedSceneInfo
                {
                    path = scenePath,
                    name = sceneName
                };
            }

            AssetDatabase.Refresh();
            return splittedScenes;
        }

        private static void CreateEmptyScene(string scenePath)
        {
            // This is *super* sketchy, but Unity won't let me create a new scene in additive mode so this is what we gotta do ¯\_(ツ)_/¯
            using StreamWriter writer = File.CreateText(scenePath);
            writer.WriteLine("%YAML 1.1");
            writer.WriteLine("%TAG !u! tag:unity3d.com,2011:");
        }

        public static void Cleanup(bool deleteScenes = true)
        {
            foreach (Scene scene in openedChunkScenes)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
            openedChunkScenes.Clear();

            const string saveDir = Scenes.STREAMING_DIR;
            if (deleteScenes && Directory.Exists(saveDir))
            {
                Directory.Delete(saveDir, true);
                File.Delete($"{saveDir}.meta");
            }

            isWaitingForCleanup = false;
        }

        [MenuItem("Mapify/Debug/Split Scene", priority = int.MaxValue)]
        private static void DebugSplitScenes()
        {
            SplitScene(SceneManager.GetSceneByPath(Scenes.STREAMING), EditorAssets.FindAsset<MapInfo>());
            Cleanup(false);
        }
    }
}
#endif
