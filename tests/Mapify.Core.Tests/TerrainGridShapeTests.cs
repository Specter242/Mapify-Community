using Mapify.Core;

namespace Mapify.Core.Tests;

public class TerrainGridShapeTests
{
    // How HazmatTileManager lays out its per-terrain records (described, not copied): an array of
    // terrainSpan x terrainSpan, filled for i < splatsCount at (i % terrainSpan, i / terrainSpan).
    // Returns null where the fill itself would run past the array.
    private static bool[,] HazmatRecords(int terrainSpan, int splatsCount)
    {
        var records = new bool[terrainSpan, terrainSpan];
        for (int i = 0; i < splatsCount; i++)
        {
            int x = i % terrainSpan, y = i / terrainSpan;
            if (y >= terrainSpan) return null;
            records[x, y] = true;
        }
        return records;
    }

    private static bool HasRecord(bool[,] records, int x, int y) =>
        TerrainGridShape.Contains(records.GetLength(0), records.GetLength(1), x, y) && records[x, y];

    [Theory]
    [InlineData(4096, 64)]
    [InlineData(144, 12)]
    [InlineData(1024, 32)] // vanilla
    [InlineData(900, 30)]
    [InlineData(1, 1)]
    [InlineData(6, 2)]     // not a square: the game streams 2 x 2
    [InlineData(4095, 63)]
    [InlineData(0, 0)]
    [InlineData(-4, 0)]
    public void TerrainsPerAxisTruncatesTheSquareRootLikeTheGame(int count, int expected) =>
        Assert.Equal(expected, TerrainGridShape.TerrainsPerAxis(count));

    [Theory]
    [InlineData(4096)]
    [InlineData(144)]
    [InlineData(1024)]
    [InlineData(6)]
    [InlineData(1)]
    public void HazmatHasARecordForEveryTerrainTheGridCanStream(int count)
    {
        int perAxis = TerrainGridShape.TerrainsPerAxis(count);
        bool[,] records = HazmatRecords(TerrainGridShape.HazmatTerrainSpan(count), TerrainGridShape.HazmatSplatsCount(count));
        Assert.NotNull(records);
        for (int x = 0; x < perAxis; x++)
            for (int y = 0; y < perAxis; y++)
                Assert.True(HasRecord(records, x, y), $"no hazmat record for terrain ({x}, {y}) of {perAxis} x {perAxis}");
    }

    [Fact]
    public void StockRecordsStopAtTheStockGridEdge()
    {
        bool[,] vanilla = HazmatRecords(32, 1024);
        Assert.NotNull(vanilla);
        Assert.False(HasRecord(vanilla, 32, 31));
        Assert.False(HasRecord(vanilla, 31, 32));
        Assert.True(HasRecord(vanilla, 31, 31));
    }

    [Fact]
    public void MoreRecordsThanTheSquareWouldOverrunTheArray()
    {
        // Why splatsCount is the square of the span and not the raw terrain count.
        Assert.Null(HazmatRecords(TerrainGridShape.HazmatTerrainSpan(6), 6));
        Assert.Equal(4, TerrainGridShape.HazmatSplatsCount(6));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(63, 63, true)]
    [InlineData(64, 0, false)]
    [InlineData(0, 64, false)]
    [InlineData(-1, 0, false)]
    [InlineData(0, -1, false)]
    public void ContainsChecksBothAxes(int x, int y, bool expected) =>
        Assert.Equal(expected, TerrainGridShape.Contains(64, 64, x, y));
}
