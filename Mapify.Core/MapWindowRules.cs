using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>
    ///     What makes a map window valid (<see cref="MapWindow"/>). The editor compiles this file in, for
    ///     the MapInfo validator, and the runtime reaches it through <see cref="MapWindow"/> only, so the
    ///     two copies never meet in one compilation.
    /// </summary>
    public static class MapWindowRules
    {
        /// <summary>
        ///     How far a window may reach past the world's edge and still count as inside it, in meters:
        ///     the float32 rounding of a window edge written in whole meters at 70 km is under 4 mm.
        /// </summary>
        public const float EdgeTolerance = 0.01f;

        /// <summary>Whether a map's window fields ask for a window: a size above zero.</summary>
        public static bool IsSet(float size) => size > 0f;

        /// <summary>
        ///     What is wrong with a window on a world of <paramref name="worldSize"/>: nothing for a valid
        ///     window or for none (size zero). A window must be finite and lie inside the world.
        /// </summary>
        public static IEnumerable<string> Problems(float originX, float originZ, float size, float worldSize)
        {
            if (!IsFinite(originX) || !IsFinite(originZ) || !IsFinite(size))
            {
                yield return $"the map window ({originX}, {originZ}, size {size}) is not finite";
                yield break;
            }
            if (size < 0f)
            {
                yield return $"the map window's size {size} is negative (0 shows the whole world)";
                yield break;
            }
            if (size == 0f)
                yield break;
            if (!IsFinite(worldSize) || worldSize <= 0f)
            {
                yield return $"a map window needs a world size, got {worldSize}";
                yield break;
            }
            if (originX < -EdgeTolerance || originZ < -EdgeTolerance
                || originX + size > worldSize + EdgeTolerance || originZ + size > worldSize + EdgeTolerance)
                yield return $"the map window x {originX} to {originX + size}, z {originZ} to {originZ + size} " +
                             $"does not lie inside the world, 0 to {worldSize}";
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
