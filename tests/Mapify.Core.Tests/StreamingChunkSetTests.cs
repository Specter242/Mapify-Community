using Mapify.Core;

namespace Mapify.Core.Tests;

public class StreamingChunkSetTests
{
    private static StreamingChunkSet Grid()
    {
        var set = new StreamingChunkSet(65536, 1024);
        set.AddScene(5, 0, 10);
        set.AddScene(53, 0, 12);
        return set;
    }

    [Fact]
    public void TheGridSizeRoundsUpLikeTheSceneSplitter()
    {
        Assert.Equal(64, new StreamingChunkSet(65536, 1024).ChunksPerAxis);
        Assert.Equal(13, new StreamingChunkSet(12288.5f, 1024).ChunksPerAxis);
        Assert.Equal(0, new StreamingChunkSet(0, 1024).ChunksPerAxis);
    }

    [Fact]
    public void AChunkWithASceneIsNotEmpty()
    {
        var set = Grid();
        Assert.True(set.HasScene(5, 0, 10));
        Assert.False(set.IsEmpty(5, 0, 10));
        Assert.False(set.IsEmpty(53, 0, 12));
        Assert.Equal(2, set.Count);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(63, 63)]
    [InlineData(6, 10)]
    [InlineData(5, 11)]
    public void AChunkOfTheGridWithoutASceneIsEmpty(int x, int z) => Assert.True(Grid().IsEmpty(x, 0, z));

    [Theory]
    [InlineData(-1, 0, 0)]
    [InlineData(0, 0, -1)]
    [InlineData(64, 0, 0)]
    [InlineData(0, 0, 64)]
    [InlineData(40, 1, 40)]
    [InlineData(40, -1, 40)]
    public void ChunksOutsideTheGridAreNeverEmpty(int x, int y, int z) => Assert.False(Grid().IsEmpty(x, y, z));

    [Fact]
    public void AFullGridHasNoEmptyChunk()
    {
        var set = new StreamingChunkSet(4096, 1024);
        for (int x = 0; x < 4; x++)
            for (int z = 0; z < 4; z++)
                set.AddScene(x, 0, z);
        for (int x = -2; x < 6; x++)
            for (int z = -2; z < 6; z++)
                Assert.False(set.IsEmpty(x, 0, z));
    }

    [Theory]
    [InlineData(0f, 1024, 0)]
    [InlineData(1023.99f, 1024, 0)]
    [InlineData(1024f, 1024, 1)]
    [InlineData(-0.01f, 1024, -1)]
    [InlineData(-1024f, 1024, -1)]
    [InlineData(-1024.01f, 1024, -2)]
    [InlineData(40000f, 1024, 39)]
    [InlineData(123.4f, 0, 0)]
    public void ChunkIndexFloorsLikeTheStreamer(float position, int size, int expected) =>
        Assert.Equal(expected, StreamingChunkSet.ChunkIndex(position, size));

    [Theory]
    [InlineData(0)]
    [InlineData(-512)]
    public void ANonPositiveChunkSizeIsRejected(int size) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new StreamingChunkSet(1024, size));

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-1f)]
    public void AnInvalidWorldSizeIsRejected(float worldSize) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new StreamingChunkSet(worldSize, 1024));
}
