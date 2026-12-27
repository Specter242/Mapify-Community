using Mapify.Core;

namespace Mapify.Core.Tests;

public class TurnoutClipRangeTests
{
    // TurnoutTrackClips' bounds: an unclipped track, and one a turnout draws whole.
    private const int Unclipped = int.MaxValue;
    private const int AllFrom = int.MaxValue, AllTo = int.MinValue;

    /// <summary>The number of points MeshSweeperJob's constructor allocates for fromIndex..toIndex.</summary>
    private static int SweptPoints(int fromIndex, int toIndex, int pointCount)
    {
        int clamped = Math.Clamp(toIndex + 1, 0, pointCount - 1);
        return clamped - fromIndex + 1;
    }

    [Fact]
    public void WholeTrackClipLeavesNoRails()
    {
        // Build 99.7 crashed in MeshSweeperJob: int.MinValue - int.MaxValue wraps to 1.
        Assert.False(TurnoutClipRange.Rails(AllFrom, AllTo, 0, 9, 10, out _, out _));
        Assert.False(TurnoutClipRange.Rails(AllFrom, AllTo, 10, 19, 40, out _, out _));
    }

    [Fact]
    public void UnclippedTrackSweepsLikeTheGame()
    {
        // The game sweeps minIndex..maxIndex + 1, clamped to the last point.
        Assert.True(TurnoutClipRange.Rails(0, Unclipped, 0, 9, 50, out int from, out int to));
        Assert.Equal((0, 9), (from, to));
        Assert.True(TurnoutClipRange.Rails(0, Unclipped, 40, 49, 50, out from, out to));
        Assert.Equal((40, 48), (from, to));
        Assert.Equal(10, SweptPoints(from, to, 50));
    }

    [Fact]
    public void StartClipKeepsRailsFromTheTurnoutEnd()
    {
        Assert.False(TurnoutClipRange.Rails(12, Unclipped, 0, 9, 50, out _, out _));
        Assert.True(TurnoutClipRange.Rails(12, Unclipped, 10, 19, 50, out int from, out int to));
        Assert.Equal((12, 19), (from, to));
    }

    [Fact]
    public void EndClipKeepsRailsUpToTheTurnoutEnd()
    {
        Assert.True(TurnoutClipRange.Rails(0, 30, 25, 34, 50, out int from, out int to));
        Assert.Equal((25, 29), (from, to));
        Assert.Equal(6, SweptPoints(from, to, 50));
        Assert.False(TurnoutClipRange.Rails(0, 30, 30, 39, 50, out _, out _));
    }

    [Fact]
    public void ASinglePointIsNoRange()
    {
        Assert.False(TurnoutClipRange.Rails(10, Unclipped, 0, 9, 50, out _, out _));
        Assert.False(TurnoutClipRange.Rails(20, 20, 15, 25, 50, out _, out _));
    }

    [Fact]
    public void EveryRangeGivesTheSweepAtLeastTwoPointsOnTheTrack()
    {
        int[] bounds = { int.MinValue, -1, 0, 1, 5, 9, 10, 11, 19, 20, 21, int.MaxValue };
        for (int pointCount = 2; pointCount <= 22; pointCount += 5)
        for (int minIndex = 0; minIndex < pointCount - 1; minIndex += 3)
        for (int maxIndex = minIndex; maxIndex < pointCount; maxIndex += 4)
        foreach (int railFrom in bounds)
        foreach (int railTo in bounds)
        {
            if (!TurnoutClipRange.Rails(railFrom, railTo, minIndex, maxIndex, pointCount, out int from, out int to))
                continue;
            Assert.InRange(from, minIndex, pointCount - 2);
            Assert.InRange(to + 1, from + 1, pointCount - 1);
            Assert.True(SweptPoints(from, to, pointCount) >= 2,
                $"rails {railFrom}..{railTo}, chunk {minIndex}..{maxIndex} of {pointCount}: sweep {from}..{to}");
        }
    }
}
