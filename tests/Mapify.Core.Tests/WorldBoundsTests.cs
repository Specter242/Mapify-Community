namespace Mapify.Core.Tests;

public class WorldBoundsTests
{
    [Theory]
    [InlineData(float.NaN, 0, 0)]
    [InlineData(0, float.NaN, 0)]
    [InlineData(0, 0, float.NaN)]
    [InlineData(float.PositiveInfinity, 0, 0)]
    [InlineData(0, float.NegativeInfinity, 0)]
    [InlineData(0, 0, float.PositiveInfinity)]
    [InlineData(-1, 100, 0)]
    [InlineData(0, -51, 0)]
    [InlineData(0, 1501, 0)]
    [InlineData(8193, 100, 0)]
    public void InvalidPositionsAreRejected(float x, float y, float z) =>
        Assert.False(WorldBounds.Contains(x, y, z, 8192, 1500, 8192));

    [Theory]
    [InlineData(1024.5f, 150.25f, 3072.75f)]
    [InlineData(-0.5f, -50, 8192.5f)]
    public void InteriorPositionsAndBoundaryMarginsAreAccepted(float x, float y, float z) =>
        Assert.True(WorldBounds.Contains(x, y, z, 8192, 1500, 8192));
}
