using System;

namespace Mapify.Core
{
    /// <summary>
    ///     The terrain grid of a Mapify map as Derail Valley's terrain systems see it. The game's
    ///     <c>TerrainGrid</c> streams the cells (x, y) with 0 &lt;= x, y &lt; <see cref="TerrainsPerAxis"/>.
    ///     <c>HazmatTileManager</c> keeps one record per cell in an array it sizes from
    ///     <c>LevelInfo.terrainSpan</c> and fills, row by row, for the first <c>LevelInfo.splatsCount</c>
    ///     cells; the grid's load and unload events index that array with the cell's coordinates. The
    ///     vanilla scene's values (32 and 1,024) fit only grids of at most 32 x 32 terrains.
    /// </summary>
    public static class TerrainGridShape
    {
        /// <summary>
        ///     Terrains per axis as <c>DV.TerrainSystem.TerrainsInfoFromAssetBundle.TerrainsPerAxis</c>
        ///     computes it from the terrain count: the float square root, truncated. A count that is not a
        ///     square streams only the largest square that fits, as it always has.
        /// </summary>
        public static int TerrainsPerAxis(int terrainCount) =>
            terrainCount > 0 ? (int)(float)Math.Sqrt((float)terrainCount) : 0;

        /// <summary><c>LevelInfo.terrainSpan</c> for a map: the grid's own terrains per axis.</summary>
        public static int HazmatTerrainSpan(int terrainCount) => TerrainsPerAxis(terrainCount);

        /// <summary>
        ///     <c>LevelInfo.splatsCount</c> for a map: every cell of the streamed square, so each cell the
        ///     grid can load has a record. More than that would overrun the record array.
        /// </summary>
        public static int HazmatSplatsCount(int terrainCount)
        {
            int span = TerrainsPerAxis(terrainCount);
            return span * span;
        }

        /// <summary>Whether (x, y) indexes an array of <paramref name="lengthX"/> by <paramref name="lengthY"/>.</summary>
        public static bool Contains(int lengthX, int lengthY, int x, int y) =>
            x >= 0 && y >= 0 && x < lengthX && y < lengthY;
    }
}
