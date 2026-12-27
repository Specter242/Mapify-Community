using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>
    ///     The square of the world that a map's paper maps show (the handheld map and the station
    ///     offices' wall maps), in the map's world frame (<c>LevelInfo.WorldOffset</c> already taken
    ///     off; Mapify sets it to zero): x east, z north, in meters.
    ///     <para>
    ///         Derail Valley spreads the whole world, [0, <c>LevelInfo.WorldSize</c>], across its paper
    ///         maps. A large map can instead show a window around the part that is built: its map image
    ///         covers the window, and the game's markers, Mapify's track lines and its station names are
    ///         all mapped over the window. A window is set by a positive <c>MapInfo.mapWindowSize</c>;
    ///         zero, the default and what every older export reads as, means the whole world.
    ///     </para>
    /// </summary>
    public readonly struct MapWindow
    {
        public MapWindow(float minX, float minZ, float size)
        {
            MinX = minX;
            MinZ = minZ;
            Size = size;
        }

        /// <summary>The window's west edge.</summary>
        public float MinX { get; }

        /// <summary>The window's south edge.</summary>
        public float MinZ { get; }

        /// <summary>The window's side.</summary>
        public float Size { get; }

        public float MaxX => MinX + Size;

        public float MaxZ => MinZ + Size;

        /// <summary>The whole world, [0, <paramref name="worldSize"/>] on both axes: what a map without a window shows.</summary>
        public static MapWindow WholeWorld(float worldSize) => new MapWindow(0f, 0f, worldSize);

        /// <summary>Whether a map's window fields ask for a window (<see cref="MapWindowRules.IsSet"/>).</summary>
        public static bool IsSet(float size) => MapWindowRules.IsSet(size);

        /// <summary>What is wrong with a window on a world of that size (<see cref="MapWindowRules.Problems"/>).</summary>
        public static IEnumerable<string> Problems(float originX, float originZ, float size, float worldSize) =>
            MapWindowRules.Problems(originX, originZ, size, worldSize);

        /// <summary>
        ///     The window a map's paper maps show: its own when set and valid, otherwise the whole world.
        /// </summary>
        public static MapWindow For(float originX, float originZ, float size, float worldSize)
        {
            using (IEnumerator<string> problems = Problems(originX, originZ, size, worldSize).GetEnumerator())
            {
                if (IsSet(size) && !problems.MoveNext())
                    return new MapWindow(originX, originZ, size);
            }
            return WholeWorld(worldSize);
        }

        /// <summary>
        ///     Where a world position falls in the window as fractions east and north, clamped to [0, 1]:
        ///     <c>MapMarkersController.GetNormalizedPosition</c>'s arithmetic (Unity's clamped
        ///     <c>Mathf.InverseLerp</c> from zero) over the window. For the whole world it is the game's
        ///     own result, bit for bit.
        /// </summary>
        /// <param name="x">East, less <c>LevelInfo.WorldOffset</c>.</param>
        /// <param name="z">North, less <c>LevelInfo.WorldOffset</c>.</param>
        public (float u, float v) Normalized(float x, float z) =>
            (InverseLerp(0f, Size, x - MinX), InverseLerp(0f, Size, z - MinZ));

        /// <summary>
        ///     A world position on a map texture of <paramref name="width"/> by <paramref name="height"/>
        ///     pixels covering the window, not clamped: x east from the texture's west edge, y north from
        ///     its south edge (Unity's texture rows run upward).
        /// </summary>
        public (float x, float y) ToTexture(float x, float z, int width, int height) =>
            ((x - MinX) / Size * width, (z - MinZ) / Size * height);

        public override string ToString() => $"x {MinX} to {MaxX}, z {MinZ} to {MaxZ} ({Size} m)";

        // Unity's Mathf.InverseLerp, clamped.
        private static float InverseLerp(float a, float b, float value)
        {
            if (a == b)
                return 0f;
            float t = (value - a) / (b - a);
            return t < 0f ? 0f : t > 1f ? 1f : t;
        }

    }
}
