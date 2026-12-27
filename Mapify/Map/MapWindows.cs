using System.Linq;
using Mapify.Core;
using Mapify.Editor;

namespace Mapify.Map
{
    /// <summary>
    ///     The loaded map's <see cref="MapWindow"/>: the square of the world its paper maps show. Set at
    ///     map load from <c>MapInfo.mapWindowOrigin</c> and <c>mapWindowSize</c>; a map without one (size
    ///     0) or with an invalid one shows the whole world, and the
    ///     game's markers keep their own mapping.
    /// </summary>
    public static class MapWindows
    {
        private static MapWindow? current;

        /// <summary>The loaded custom map's own window, when it has a valid one.</summary>
        public static bool TryGetCustom(out MapWindow window)
        {
            if (current.HasValue && !Maps.IsDefaultMap)
            {
                window = current.Value;
                return true;
            }
            window = default;
            return false;
        }

        /// <summary>What the loaded map's paper maps show: its window, or the whole world.</summary>
        public static MapWindow Shown(float worldSize) => TryGetCustom(out MapWindow window) ? window : MapWindow.WholeWorld(worldSize);

        /// <summary>Takes the map's window, or none, and logs which.</summary>
        public static void Set(MapInfo mapInfo)
        {
            string message = Take(mapInfo.mapWindowOrigin.x, mapInfo.mapWindowOrigin.y, mapInfo.mapWindowSize, mapInfo.worldSize, out bool error);
            if (error)
                Mapify.LogError(message);
            else if (message != null)
                Mapify.LogInfo(message);
        }

        /// <summary>
        ///     Takes a window from a map's fields (origin x and z, size) on a world of
        ///     <paramref name="worldSize"/>: none for size 0 or an invalid window. Returns what to log, if
        ///     anything; <paramref name="error"/> tells an invalid window.
        /// </summary>
        public static string Take(float x, float z, float size, float worldSize, out bool error)
        {
            current = null;
            string problem = MapWindow.Problems(x, z, size, worldSize).FirstOrDefault();
            error = problem != null;
            if (error)
                return $"Map window: {problem}; the paper maps show the whole world";
            if (!MapWindow.IsSet(size))
                return null;
            current = new MapWindow(x, z, size);
            return $"Map window: the paper maps show {current.Value} of a {worldSize} m world";
        }

        public static void Clear() => current = null;
    }
}
