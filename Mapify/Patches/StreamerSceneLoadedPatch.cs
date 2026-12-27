using HarmonyLib;
using Mapify.Core;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    ///     The custom map's streamer and the chunks it has a scene for. The exporter
    ///     writes no scene for an empty streaming chunk (most of a large grid), so the set is sparse.
    /// </summary>
    public static class MapStreamerChunks
    {
        private static Streamer streamer;
        private static StreamingChunkSet chunks;

        /// <summary>
        ///     Registers the map's streamer. Returns null, leaving the streamer's own behavior alone, for a
        ///     collection Mapify's exporter could not have written (no square split).
        /// </summary>
        public static StreamingChunkSet Register(Streamer mapStreamer, SceneCollection collection, float worldSize)
        {
            Clear();
            if (collection.xSize <= 0 || collection.zSize != collection.xSize || collection.ySize != 0 ||
                float.IsNaN(worldSize) || float.IsInfinity(worldSize) || worldSize <= 0)
                return null;
            var set = new StreamingChunkSet(worldSize, collection.xSize);
            foreach (string name in collection.names)
            {
                // The streamer's own parser, so the coordinates match its scene array exactly.
                Streamer.SceneNameToPos(collection, name, out int x, out int y, out int z);
                set.AddScene(x, y, z);
            }
            streamer = mapStreamer;
            chunks = set;
            return set;
        }

        public static void Clear()
        {
            streamer = null;
            chunks = null;
        }

        // Reference identity only: Unity's overloaded null check would ask the engine.
        public static StreamingChunkSet For(Streamer candidate) =>
            streamer is object && ReferenceEquals(candidate, streamer) ? chunks : null;
    }

    /// <summary>
    ///     WorldStreamer reports a position loaded only once the chunk scene there has loaded. A chunk
    ///     of the map's grid with no scene never loads, so without this the game would wait on it
    ///     forever: the loading screen, teleports and fast travel (WorldStreamingInit, patched to ask
    ///     this streamer), and the camera switcher and save-game start, which ask the streamer directly.
    ///     Such a chunk has nothing to load, so it counts as loaded. Only the custom map's streamer is
    ///     affected, and only chunks inside its grid without a scene: maps that ship a scene for every
    ///     chunk behave exactly as before.
    /// </summary>
    [HarmonyPatch(typeof(Streamer), nameof(Streamer.IsSceneLoaded))]
    public static class Streamer_IsSceneLoaded_Patch
    {
        private static bool Prefix(Streamer __instance, Vector3 worldPosition, ref bool __result)
        {
            StreamingChunkSet chunks = MapStreamerChunks.For(__instance);
            if (chunks == null) return true;

            // Streamer.IsSceneLoaded's own arithmetic: the streamer frame, then floor per axis.
            SceneCollection collection = __instance.sceneCollection;
            Vector3 position = worldPosition - __instance.currentMove;
            int x = StreamingChunkSet.ChunkIndex(position.x, collection.xSize);
            int y = StreamingChunkSet.ChunkIndex(position.y, collection.ySize);
            int z = StreamingChunkSet.ChunkIndex(position.z, collection.zSize);
            if (!chunks.IsEmpty(x, y, z)) return true;

            __result = true;
            return false;
        }
    }
}
