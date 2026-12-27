using System;
using Mapify.Core;
using Xunit;

namespace Mapify.Core.Tests;

public class SwitchStandHoverTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(1, 1, false)]
    [InlineData(0, 1, true)]
    [InlineData(2, 0, true)]
    public void IsReversedMatchesNormalBranch(int selected, int normal, bool expected)
    {
        Assert.Equal(expected, SwitchStandHoverArt.IsReversed(selected, normal));
    }

    [Fact]
    public void NormalTargetIsGreenAndReversedTargetIsRed()
    {
        const int size = 128;
        byte[] green = SwitchStandHoverArt.RenderTargetRgba32(reversed: false, size);
        byte[] red = SwitchStandHoverArt.RenderTargetRgba32(reversed: true, size);

        Assert.Equal(size * size * 4, green.Length);
        Assert.Equal(size * size * 4, red.Length);

        // Corners are fully transparent
        Assert.Equal(0, green[3]);
        Assert.Equal(0, red[3]);

        // Sample the left/right face of the target disc (y = disc center ~56% height, x = 35% width)
        int faceY = (int)Math.Round(size * 0.56);
        int faceX = (int)Math.Round(size * 0.35);
        int idx = (faceY * size + faceX) * 4;

        // Normal target face: opaque, strongly green
        Assert.Equal(255, green[idx + 3]);
        Assert.True(green[idx + 1] > green[idx + 0] * 2, $"Expected green dominant on normal face, got ({green[idx]}, {green[idx + 1]}, {green[idx + 2]})");
        Assert.True(green[idx + 1] > green[idx + 2] * 1.5);

        // Reversed target face: opaque, strongly red
        Assert.Equal(255, red[idx + 3]);
        Assert.True(red[idx + 0] > red[idx + 1] * 3, $"Expected red dominant on reversed face, got ({red[idx]}, {red[idx + 1]}, {red[idx + 2]})");
        Assert.True(red[idx + 0] > red[idx + 2] * 3);

        // Spindle post stub below the disc is opaque dark iron
        int postY = (int)Math.Round(size * 0.14);
        int postX = size / 2;
        int postIdx = (postY * size + postX) * 4;
        Assert.Equal(255, green[postIdx + 3]);
        Assert.InRange(green[postIdx], 15, 70);
        Assert.Equal(255, red[postIdx + 3]);
    }

    [Fact]
    public void RejectsTinySizes()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SwitchStandHoverArt.RenderTargetRgba32(false, 8));
    }
}
