using System.Linq;
using Mapify.Core;

namespace Mapify.Core.Tests;

public class MapWindowTests
{
    private const float Half = WorldMapLabelLayout.VanillaMapHalfExtent;

    private const float WorldSize = 65536f;
    private const float West = 8192f, South = 12288f, Size = 16384f;
    private const float East = West + Size, North = South + Size;
    private const float CenterX = West + Size / 2, CenterZ = South + Size / 2;
    private static readonly MapWindow Window = new MapWindow(West, South, Size);

    // Unity's Mathf.InverseLerp(0, size, value), as MapMarkersController.GetNormalizedPosition calls it.
    private static float GameInverseLerp(float size, float value)
    {
        float t = (value - 0f) / (size - 0f);
        return t < 0f ? 0f : t > 1f ? 1f : t;
    }

    [Theory]
    [InlineData(15123.5f, 27654.25f)]
    [InlineData(42000.1f, 47999.9f)]
    [InlineData(60000f, 31000.375f)]
    [InlineData(0f, 0f)]
    [InlineData(WorldSize, WorldSize)]
    [InlineData(-500f, 70000f)]
    [InlineData(12345.678f, 0.001f)]
    public void TheWholeWorldIsTheGamesOwnMappingBitForBit(float x, float z)
    {
        (float u, float v) = MapWindow.WholeWorld(WorldSize).Normalized(x, z);
        Assert.Equal(GameInverseLerp(WorldSize, x), u);
        Assert.Equal(GameInverseLerp(WorldSize, z), v);
        MapPoint windowed = WorldMapLabelLayout.MarkerPosition(MapWindow.WholeWorld(WorldSize), x, z, 0, 0, Half, Half);
        MapPoint world = WorldMapLabelLayout.MarkerPosition(x, z, WorldSize, WorldSize, 0, 0, Half, Half);
        Assert.Equal(world.X, windowed.X);
        Assert.Equal(world.Z, windowed.Z);
    }

    [Fact]
    public void AWindowSpreadsItselfAcrossTheMap()
    {
        Assert.Equal((0f, 0f), Window.Normalized(West, South));
        Assert.Equal((1f, 1f), Window.Normalized(East, North));
        (float u, float v) = Window.Normalized(CenterX, CenterZ);
        Assert.Equal(0.5f, u, 6);
        Assert.Equal(0.5f, v, 6);
        MapPoint center = WorldMapLabelLayout.MarkerPosition(Window, CenterX, CenterZ, 0, 0, Half, Half);
        Assert.Equal(0f, center.X, 6);
        Assert.Equal(0f, center.Z, 6);
    }

    [Fact]
    public void StationsLandWhereTheWindowPutsThem()
    {
        MapPoint station = WorldMapLabelLayout.MarkerPosition(Window, West + Size / 4, South + 3 * Size / 4, 0, 0, Half, Half);
        Assert.Equal(-Half / 2, station.X, 5);
        Assert.Equal(Half / 2, station.Z, 5);
    }

    [Fact]
    public void PositionsOutsideTheWindowStayOnItsEdge()
    {
        Assert.Equal((0f, 1f), Window.Normalized(1000f, 60000f));
        Assert.Equal((1f, 0f), Window.Normalized(60000f, 1000f));
        MapPoint p = WorldMapLabelLayout.MarkerPosition(Window, 1000f, 60000f, 0, 0, Half, Half);
        Assert.Equal(-Half, p.X, 6);
        Assert.Equal(Half, p.Z, 6);
    }

    [Fact]
    public void TheWorldOffsetIsSubtractedBeforeTheWindow()
    {
        MapPoint p = WorldMapLabelLayout.MarkerPosition(Window, West + 500f, South + 700f, 500f, 700f, Half, Half);
        Assert.Equal(-Half, p.X, 6);
        Assert.Equal(-Half, p.Z, 6);
    }

    [Fact]
    public void TexturePixelsSpanTheWindowWithNorthUp()
    {
        Assert.Equal((0f, 0f), Window.ToTexture(West, South, 2048, 2048));
        Assert.Equal((2048f, 2048f), Window.ToTexture(East, North, 2048, 2048));
        (float x, float y) = Window.ToTexture(CenterX, North, 2048, 1024);
        Assert.Equal(1024f, x, 3);
        Assert.Equal(1024f, y, 3);
        // Outside the window: off the texture, not clamped (the drawer skips those pixels).
        (float wx, float sy) = Window.ToTexture(West - 1600f, South - 800f, 2048, 2048);
        Assert.Equal(-200f, wx, 3);
        Assert.Equal(-100f, sy, 3);
    }

    [Theory]
    [InlineData(15123.5f, 27654.25f)]
    [InlineData(0f, WorldSize)]
    [InlineData(51234.5f, 777.25f)]
    public void TheWholeWorldDrawsTracksAsMapifyAlwaysHas(float x, float z)
    {
        // WorldMapSetup scaled [0, worldSize] to [0, texture] with (value - 0) / (size - 0) * (texture - 0) + 0.
        (float tx, float ty) = MapWindow.WholeWorld(WorldSize).ToTexture(x, z, 2048, 2048);
        Assert.Equal((2048f - 0f) * ((x - 0f) / (WorldSize - 0f)) + 0f, tx);
        Assert.Equal((2048f - 0f) * ((z - 0f) / (WorldSize - 0f)) + 0f, ty);
    }

    [Fact]
    public void AValidWindowHasNoProblems()
    {
        Assert.Empty(MapWindow.Problems(West, South, Size, WorldSize));
        Assert.Empty(MapWindow.Problems(0f, 0f, WorldSize, WorldSize));
        Assert.Empty(MapWindow.Problems(WorldSize - 1024f, WorldSize - 1024f, 1024f, WorldSize));
    }

    [Fact]
    public void NoWindowHasNoProblems()
    {
        Assert.Empty(MapWindow.Problems(0f, 0f, 0f, WorldSize));
        Assert.Empty(MapWindow.Problems(123f, 456f, 0f, 0f));
        Assert.False(MapWindow.IsSet(0f));
        Assert.False(MapWindow.IsSet(float.NaN));
        Assert.True(MapWindow.IsSet(1024f));
    }

    [Theory]
    [InlineData(-1024f, 0f, 1024f)]              // west of the world
    [InlineData(0f, -0.5f, 1024f)]               // south
    [InlineData(WorldSize - 1000f, 0f, 1024f)]      // past the east edge
    [InlineData(0f, WorldSize - 1000f, 1024f)]      // past the north edge
    [InlineData(0f, 0f, 70000f)]                 // larger than the world
    [InlineData(0f, 0f, -1024f)]                 // negative size
    [InlineData(float.NaN, 0f, 1024f)]
    [InlineData(0f, float.PositiveInfinity, 1024f)]
    [InlineData(0f, 0f, float.NaN)]
    public void ABadWindowIsReportedAndShowsTheWholeWorld(float x, float z, float size)
    {
        Assert.Single(MapWindow.Problems(x, z, size, WorldSize));
        MapWindow shown = MapWindow.For(x, z, size, WorldSize);
        Assert.Equal(0f, shown.MinX);
        Assert.Equal(0f, shown.MinZ);
        Assert.Equal(WorldSize, shown.Size);
    }

    [Fact]
    public void AWindowNeedsAWorld()
    {
        Assert.Single(MapWindow.Problems(0f, 0f, 1024f, 0f));
        Assert.Single(MapWindow.Problems(0f, 0f, 1024f, float.NaN));
    }

    [Fact]
    public void AWindowWithinTheEdgeToleranceIsInside()
    {
        Assert.Empty(MapWindow.Problems(-0.005f, 0f, 1024f, 1024f));
        Assert.Empty(MapWindow.Problems(0f, 0.005f, 1024f, 1024f));
        Assert.Single(MapWindow.Problems(0f, 0.05f, 1024f, 1024f));
    }

    [Fact]
    public void ForGivesTheWindowOrTheWholeWorld()
    {
        MapWindow set = MapWindow.For(West, South, Size, WorldSize);
        Assert.Equal((West, South, Size), (set.MinX, set.MinZ, set.Size));
        Assert.Equal((East, North), (set.MaxX, set.MaxZ));
        MapWindow none = MapWindow.For(West, South, 0f, WorldSize);
        Assert.Equal((0f, 0f, WorldSize), (none.MinX, none.MinZ, none.Size));
    }

    [Fact]
    public void ProblemsNameTheWindowAndTheWorld()
    {
        string problem = MapWindow.Problems(60000f, 0f, Size, WorldSize).Single();
        Assert.Contains("60000", problem);
        Assert.Contains("65536", problem);
    }
}
