using Mapify.Core;

namespace Mapify.Core.Tests;

public class TreeLodTests
{
    [Fact]
    public void DistanceInvertsUnitysRelativeHeight()
    {
        // A 25 m tree at 60 degrees vertical FOV covers 30 % of the screen at about 72 m.
        float d = TreeLod.Distance(25f, 0.30f, 60f, 1f);
        Assert.InRange(d, 72.0f, 72.3f);
        double relative = 25.0 / (d * 2 * Math.Tan(Math.PI / 6));
        Assert.Equal(0.30, relative, 4);
        // LOD bias scales distances linearly, as in Unity.
        Assert.Equal(2 * d, TreeLod.Distance(25f, 0.30f, 60f, 2f), 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => TreeLod.Distance(0f, 0.3f, 60f, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => TreeLod.Distance(25f, 0.3f, 180f, 1f));
    }

    [Fact]
    public void LevelUsesScaledTransitions()
    {
        float[] transitions = { 70f, 240f, 2000f };
        Assert.Equal(0, TreeLod.Level(10f, transitions, 1f));
        Assert.Equal(1, TreeLod.Level(100f, transitions, 1f));
        Assert.Equal(0, TreeLod.Level(100f, transitions, 1.5f));
        Assert.Equal(2, TreeLod.Level(500f, transitions, 1f));
        Assert.Equal(3, TreeLod.Level(2500f, transitions, 1f));
    }

    [Fact]
    public void CellsClampToTheGrid()
    {
        Assert.Equal(0, TreeLod.Cell(-5f, 1024f, 16));
        Assert.Equal(0, TreeLod.Cell(63.9f, 1024f, 16));
        Assert.Equal(1, TreeLod.Cell(64f, 1024f, 16));
        Assert.Equal(15, TreeLod.Cell(1024f, 1024f, 16));
    }

    [Fact]
    public void DistanceToBoxIsZeroInside()
    {
        Assert.Equal(0f, TreeLod.DistanceToBox(1, 1, 1, 0, 0, 0, 2, 2, 2));
        Assert.Equal(Math.Sqrt(13), TreeLod.DistanceToBox(5, 4, 1, 0, 0, 0, 2, 2, 2), 4);
        Assert.Equal(0f, TreeLod.DistanceToBoxSq(1, 1, 1, 0, 0, 0, 2, 2, 2));
        Assert.Equal(13f, TreeLod.DistanceToBoxSq(5, 4, 1, 0, 0, 0, 2, 2, 2), 4);
        Assert.Equal(0f, TreeLod.DistanceToBoxXZSq(1, 1, 0, 0, 2, 2));
        Assert.Equal(9f, TreeLod.DistanceToBoxXZSq(5, 1, 0, 0, 2, 2), 4);
        Assert.Equal(25f, TreeLod.DistanceToBoxXZSq(5, 6, 0, 0, 2, 2), 4);
    }

    [Fact]
    public void EffectiveBiasCompressesOnlyAboveDefaultLodBias()
    {
        Assert.Equal(1.0f, TreeLod.EffectiveBias(1.0f, 1.0f), 4);
        Assert.Equal(1.5f, TreeLod.EffectiveBias(1.5f, 1.0f), 4);
        Assert.Equal(0.85f, TreeLod.EffectiveBias(1.0f, 0.85f), 4);
        Assert.Equal(1.625f, TreeLod.EffectiveBias(2.0f, 1.0f), 4);
        Assert.Equal(1.875f * 1.3f, TreeLod.EffectiveBias(3.0f, 1.3f), 4);
        Assert.True(TreeLod.EffectiveBias(3.0f, 1.3f) > TreeLod.EffectiveBias(2.0f, 1.0f));
        Assert.Equal(0.01f, TreeLod.EffectiveBias(0f, 0f), 4);
    }
}

public class TreeLodFadeTests
{
    [Fact]
    public void FadeRunsOverTheBandBeforeTheTransition()
    {
        Assert.Equal(0f, TreeLod.Fade(80f, 100f, 0.12f));
        Assert.Equal(0f, TreeLod.Fade(88f, 100f, 0.12f), 4);
        Assert.Equal(0.5f, TreeLod.Fade(94f, 100f, 0.12f), 4);
        Assert.Equal(1f, TreeLod.Fade(100f, 100f, 0.12f));
        Assert.Equal(1f, TreeLod.Fade(150f, 100f, 0.12f));
        Assert.Equal(1f, TreeLod.Fade(100f, 100f, 0f));
    }

    [Fact]
    public void NearAndFarDitherCoverEveryPixelOnce()
    {
        foreach (float t in new[] { 0f, 0.1f, 0.5f, 0.9f, 1f })
            for (float noise = 0f; noise < 1f; noise += 0.01f)
            {
                bool near = t < 1f && TreeLod.Keeps(TreeLod.NearDither(t), noise);
                bool far = t > 0f && TreeLod.Keeps(TreeLod.FarDither(t), noise);
                Assert.True(near ^ far, $"t {t} noise {noise}: near {near} far {far}");
            }
        Assert.True(TreeLod.Keeps(0f, 0.999f)); // 0 draws everything
    }

    [Fact]
    public void HysteresisKeepsTheLevelInsideTheDeadZone()
    {
        Assert.Equal(0, TreeLod.Hysteresis(0, 102f, 100f, 0.03f));   // not past 103 m yet
        Assert.Equal(1, TreeLod.Hysteresis(0, 104f, 100f, 0.03f));
        Assert.Equal(1, TreeLod.Hysteresis(1, 98f, 100f, 0.03f));    // not below 97 m yet
        Assert.Equal(0, TreeLod.Hysteresis(1, 96f, 100f, 0.03f));
        Assert.Equal(1, TreeLod.Hysteresis(0, 101f, 100f, 0f));
    }

    [Fact]
    public void LevelsStepWithHysteresisAtBothTransitions()
    {
        Assert.Equal(0, TreeLod.SettledLevel(50f, 100f, 400f));
        Assert.Equal(1, TreeLod.SettledLevel(100f, 100f, 400f));
        Assert.Equal(2, TreeLod.SettledLevel(400f, 100f, 400f));
        // Inside the dead zones nothing changes.
        Assert.Equal(1, TreeLod.NextLevel(1, 405f, 100f, 400f, 0.03f));
        Assert.Equal(2, TreeLod.NextLevel(2, 395f, 100f, 400f, 0.03f));
        Assert.Equal(0, TreeLod.NextLevel(0, 102f, 100f, 400f, 0.03f));
        // Past them the level steps, two at once for a jump.
        Assert.Equal(2, TreeLod.NextLevel(1, 413f, 100f, 400f, 0.03f));
        Assert.Equal(1, TreeLod.NextLevel(2, 387f, 100f, 400f, 0.03f));
        Assert.Equal(2, TreeLod.NextLevel(0, 500f, 100f, 400f, 0.03f));
        Assert.Equal(0, TreeLod.NextLevel(2, 50f, 100f, 400f, 0.03f));
        // A stationary instance settles: repeated calls are stable.
        foreach (float d in new[] { 97.5f, 103.5f, 388.5f, 411.5f })
            foreach (int start in new[] { 0, 1, 2 })
            {
                int once = TreeLod.NextLevel(start, d, 100f, 400f, 0.03f);
                Assert.Equal(once, TreeLod.NextLevel(once, d, 100f, 400f, 0.03f));
            }
    }

    [Fact]
    public void TimeFadeRunsOnceAndStays()
    {
        Assert.Equal(0f, TreeLod.TimeFade(10f, 10f, 0.5f));
        Assert.Equal(0.5f, TreeLod.TimeFade(10.25f, 10f, 0.5f), 4);
        Assert.Equal(1f, TreeLod.TimeFade(11f, 10f, 0.5f));
        Assert.Equal(1f, TreeLod.TimeFade(10f, -1e6f, 0.5f));      // no fade pending
        Assert.Equal(1f, TreeLod.TimeFade(10f, 10f, 0f));
    }

    [Fact]
    public void VariationIsDeterministicAndSpread()
    {
        Assert.Equal(TreeLod.Variation(12345, 7), TreeLod.Variation(12345, 7));
        var values = Enumerable.Range(0, 20000).Select(i => TreeLod.Variation(i, 3)).ToArray();
        Assert.All(values, v => Assert.InRange(v, -1f, 1f));
        Assert.InRange(values.Average(), -0.02, 0.02);
        Assert.True(values.Count(v => v > 0.5f) > 4000);
    }

    [Fact]
    public void FrameFollowsCameraAzimuthAndTreeRotation()
    {
        Assert.Equal(0, TreeLod.Frame(0f, 1f, 0f, 8));      // camera on +Z
        Assert.Equal(2, TreeLod.Frame(1f, 0f, 0f, 8));      // camera on +X: 90 degrees
        Assert.Equal(4, TreeLod.Frame(0f, -1f, 0f, 8));
        Assert.Equal(6, TreeLod.Frame(-1f, 0f, 0f, 8));
        Assert.Equal(0, TreeLod.Frame(1f, 0f, (float)(Math.PI / 2), 8)); // tree turned to face the camera
        Assert.Equal(0, TreeLod.Frame(1f, 0f, 0f, 1));
    }
}
