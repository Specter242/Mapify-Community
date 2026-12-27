using System;
using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>
    ///     The streaming chunks of a map's square chunk grid that have a scene. Sparse exports
    ///     contain no scene for a chunk without content; such a chunk can never be loaded, so
    ///     the runtime counts it as loaded. Older exports have a scene for every chunk of the grid, so
    ///     for them no chunk is ever <see cref="IsEmpty"/>.
    /// </summary>
    public sealed class StreamingChunkSet
    {
        private readonly HashSet<Chunk> withScene = new HashSet<Chunk>();

        public StreamingChunkSet(float worldSize, int chunkSize)
        {
            if (chunkSize <= 0)
                throw new ArgumentOutOfRangeException(nameof(chunkSize), chunkSize, "chunk size must be positive");
            if (float.IsNaN(worldSize) || float.IsInfinity(worldSize) || worldSize < 0)
                throw new ArgumentOutOfRangeException(nameof(worldSize), worldSize, "world size must be finite and not negative");
            ChunkSize = chunkSize;
            // The editor's SceneSplitter: Mathf.CeilToInt(mapInfo.worldSize / chunkSize).
            ChunksPerAxis = (int)Math.Ceiling(worldSize / chunkSize);
        }

        public int ChunkSize { get; }

        public int ChunksPerAxis { get; }

        public int Count => withScene.Count;

        public void AddScene(int x, int y, int z) => withScene.Add(new Chunk(x, y, z));

        public bool HasScene(int x, int y, int z) => withScene.Contains(new Chunk(x, y, z));

        /// <summary>
        ///     A chunk of the grid (y = 0: there are no vertical chunks) that has no scene. Chunks outside
        ///     the grid are never empty in this sense: the streamer keeps reporting them unloaded, as it
        ///     always has.
        /// </summary>
        public bool IsEmpty(int x, int y, int z) =>
            y == 0 && x >= 0 && x < ChunksPerAxis && z >= 0 && z < ChunksPerAxis && !HasScene(x, y, z);

        /// <summary>
        ///     The chunk index of a streamer-frame coordinate, as WorldStreamer's
        ///     <c>Streamer.IsSceneLoaded</c> computes it: <c>Mathf.FloorToInt(position / (float)size)</c>,
        ///     or 0 when the collection does not split along that axis (size 0).
        /// </summary>
        public static int ChunkIndex(float position, int size) =>
            size != 0 ? (int)Math.Floor(position / (float)size) : 0;

        private readonly struct Chunk : IEquatable<Chunk>
        {
            private readonly int x, y, z;

            public Chunk(int x, int y, int z)
            {
                this.x = x;
                this.y = y;
                this.z = z;
            }

            public bool Equals(Chunk other) => x == other.x && y == other.y && z == other.z;

            public override bool Equals(object obj) => obj is Chunk other && Equals(other);

            public override int GetHashCode() => unchecked((x * 397) ^ (y * 7919) ^ (z * 104729));
        }
    }
}
