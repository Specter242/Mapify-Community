using Mapify.Core;

namespace Mapify.Core.Tests;

public class GrassPlacementTests
{
    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(-1f, -1f, -1f)]
    [InlineData(1f, 1f, 1f)]
    [InlineData(.24f, -.57f, .33f)]
    [InlineData(-.86f, 2f, -1.6f)]
    public void SlopePackingMatchesVertexShader(float variation, float dx, float dz)
    {
        float packed = GrassPlacement.PackSlope(variation, dx, dz);
        Assert.InRange(packed, 2f, 16777215f);
        float Decode(int shift) => ((((int)packed >> shift) & 255) - 128) / 127f;
        Assert.Equal(variation, Decode(0), .004f);
        Assert.Equal(Math.Clamp(dx, -1f, 1f), Decode(8), .004f);
        Assert.Equal(Math.Clamp(dz, -1f, 1f), Decode(16), .004f);
    }

    [Fact]
    public void DenseCellSpreadReducesOverlapWithoutLeavingTheCell()
    {
        int CountClosePairs(bool spread)
        {
            int pairs = 0;
            var points = new (float x, float z)[16];
            for (int cell = 0; cell < 256; cell++)
            {
                uint seed = GrassPlacement.Hash(cell, 0, 0, 0, 17);
                for (int i = 0; i < points.Length; i++)
                {
                    uint r = GrassPlacement.Hash(cell, 0, 0, i + 1, 17);
                    float x = GrassPlacement.Unit(r), z = GrassPlacement.Unit(GrassPlacement.Next(r));
                    if (spread) GrassPlacement.Spread(seed, i, ref x, ref z);
                    Assert.True(x >= 0 && x < 1 && z >= 0 && z < 1);
                    points[i] = (x, z);
                    for (int j = 0; j < i; j++)
                    {
                        float dx = x - points[j].x, dz = z - points[j].z;
                        if (dx * dx + dz * dz < .01f) pairs++;
                    }
                }
            }
            return pairs;
        }

        Assert.True(CountClosePairs(true) < CountClosePairs(false) / 2);
    }

    [Fact]
    public void ExpectedFollowsTheSquaredLevel()
    {
        // Full value: the prototype's maximum density over the cell.
        Assert.Equal(16f, GrassPlacement.Expected(15, 4f, 4f), 4);
        // A third of the levels is a ninth of the density.
        Assert.Equal(16f / 9f, GrassPlacement.Expected(5, 4f, 4f), 4);
        Assert.Equal(0f, GrassPlacement.Expected(0, 4f, 4f));
        Assert.Equal(0f, GrassPlacement.Expected(7, 0f, 4f));
        // Values above 15 clamp.
        Assert.Equal(16f, GrassPlacement.Expected(40, 4f, 4f), 4);
    }

    [Fact]
    public void EncodeRoundTripsDensities()
    {
        Assert.Equal(0, GrassPlacement.Encode(0f, 2f));
        Assert.Equal(15, GrassPlacement.Encode(2f, 2f));
        Assert.Equal(15, GrassPlacement.Encode(9f, 2f));
        for (int v = 1; v <= 15; v++)
        {
            float density = GrassPlacement.Expected(v, 0.5f, 1f);
            Assert.Equal(v, GrassPlacement.Encode(density, 0.5f));
        }
        // The lowest step of a sparse wildflower layer is fine: 0.5 / 225 per m².
        Assert.Equal(1, GrassPlacement.Encode(0.0025f, 0.5f));
    }

    [Fact]
    public void CountIsUnbiasedOverManyCells()
    {
        // 2.2 expected per cell: 2 or 3, three in five cells on average.
        double sum = 0;
        const int cells = 20000;
        for (int i = 0; i < cells; i++)
        {
            float u = GrassPlacement.Unit(GrassPlacement.Hash(i, 7, 1, 0, 99));
            int n = GrassPlacement.Count(15, 0.55f, 4f, 1f, u);
            Assert.InRange(n, 2, 3);
            sum += n;
        }
        Assert.InRange(sum / cells, 2.17, 2.23);
        // Quality density scales the expectation; zero draws nothing.
        Assert.Equal(0, GrassPlacement.Count(15, 4f, 4f, 0f, 0.99f));
        Assert.Equal(GrassPlacement.MaxPerCell, GrassPlacement.Count(15, 100f, 4f, 1f, 0f));
    }

    [Fact]
    public void HashIsDeterministicAndSpreads()
    {
        Assert.Equal(GrassPlacement.Hash(3, 4, 5, 6, 7), GrassPlacement.Hash(3, 4, 5, 6, 7));
        Assert.NotEqual(GrassPlacement.Hash(3, 4, 5, 6, 7), GrassPlacement.Hash(4, 3, 5, 6, 7));
        Assert.NotEqual(GrassPlacement.Hash(3, 4, 5, 6, 7), GrassPlacement.Hash(3, 4, 5, 6, 8));
        uint h = GrassPlacement.Hash(1, 2, 3, 4, 5);
        Assert.NotEqual(h, GrassPlacement.Next(h));
        // Uniforms cover [0, 1) evenly.
        var bins = new int[10];
        for (int i = 0; i < 50000; i++)
        {
            float u = GrassPlacement.Unit(GrassPlacement.Hash(i % 211, i / 211, 2, i, 3));
            Assert.InRange(u, 0f, 0.99999994f);
            bins[(int)(u * 10)]++;
        }
        foreach (int b in bins) Assert.InRange(b, 4700, 5300);
    }

    [Fact]
    public void QualityFollowsTheGamesVegetationSettings()
    {
        Assert.Equal(0f, GrassPlacement.DistanceScale(0));          // OFF
        Assert.Equal(0f, GrassPlacement.DistanceScale(1));          // MEGA_LOW: plant distance 0
        Assert.Equal(0.4f, GrassPlacement.DistanceScale(2), 4);     // VERY_LOW: 60 m
        Assert.Equal(1f, GrassPlacement.DistanceScale(5), 4);       // HIGH: 150 m
        Assert.Equal(250f / 150f, GrassPlacement.DistanceScale(7), 4);
        Assert.Equal(250f / 150f, GrassPlacement.DistanceScale(99), 4);
        Assert.Equal(0f, GrassPlacement.DensityScale(1));
        Assert.Equal(0.7f, GrassPlacement.DensityScale(2), 4);
        Assert.Equal(0.9f, GrassPlacement.DensityScale(4), 4);
        Assert.Equal(1f, GrassPlacement.DensityScale(6), 4);
    }

    [Fact]
    public void FalloffThinsAndFadesTowardTheRange()
    {
        // Before the earliest fade every instance has full coverage.
        Assert.Equal(1f, GrassPlacement.Visible(10f, 80f, 0.75f, 0.99f, 4f));
        Assert.Equal(1f, GrassPlacement.Visible(55f, 80f, 0.75f, 0.0f, 4f));
        // Key 0 leaves at the range, key 1 at the falloff start (60 m).
        Assert.Equal(0f, GrassPlacement.Visible(80f, 80f, 0.75f, 0f, 4f));
        Assert.Equal(0.5f, GrassPlacement.Visible(78f, 80f, 0.75f, 0f, 4f), 4);
        Assert.Equal(0f, GrassPlacement.Visible(60.5f, 80f, 0.75f, 0.999f, 4f));
        // Beyond the range nothing is drawn.
        Assert.Equal(0f, GrassPlacement.Visible(81f, 80f, 0.75f, 0.3f, 4f));
        // The share still visible falls steadily through the band.
        float Share(float d)
        {
            int kept = 0;
            for (int i = 0; i < 1000; i++) if (GrassPlacement.Visible(d, 80f, 0.75f, i / 1000f, 0f) > 0) kept++;
            return kept / 1000f;
        }
        Assert.True(Share(62f) > Share(70f) && Share(70f) > Share(78f));
        Assert.Equal(0.5f, Share(70f), 1);
        Assert.Equal(0f, GrassPlacement.Visible(1f, 0f, 0.75f, 0.5f, 4f));
    }

    [Fact]
    public void MaxKeyBucketNeverCullsAVisibleInstance()
    {
        const int buckets = 16;
        var rng = new Random(42);
        for (int i = 0; i < 10000; i++)
        {
            float range = 10f + (float)rng.NextDouble() * 120f;
            float start = (float)rng.NextDouble();
            float dMin = (float)rng.NextDouble() * range * 1.1f;
            float d = dMin + (float)rng.NextDouble() * 20f;
            float key = (float)rng.NextDouble();
            float shrink = (float)rng.NextDouble() * 10f;
            int keyBucket = Math.Min(buckets - 1, Math.Max(0, (int)(key * buckets)));
            int maxBucket = GrassPlacement.MaxKeyBucket(dMin, range, start, buckets);
            if (GrassPlacement.Visible(d, range, start, key, shrink) > 0f)
                Assert.True(keyBucket <= maxBucket, $"dMin={dMin} d={d} range={range} start={start} key={key} kb={keyBucket} maxB={maxBucket}");
        }
        Assert.Equal(-1, GrassPlacement.MaxKeyBucket(60f, 55f, 0.5f, buckets));
        Assert.Equal(buckets - 1, GrassPlacement.MaxKeyBucket(20f, 55f, 0.5f, buckets));
        // Midway through the falloff band (41.25 m of 27.5..55 m), half the buckets are culled.
        Assert.Equal(7, GrassPlacement.MaxKeyBucket(41.25f, 55f, 0.5f, buckets));
    }

    [Fact]
    public void HorizontalOctantAlignsWithForwardAcrossFullCircle()
    {
        for (int o = 0; o < GrassPlacement.SortOctants; o++)
        {
            GrassPlacement.OctantDirection(o, out float dx, out float dz);
            Assert.Equal(1f, dx * dx + dz * dz, 4);
            Assert.Equal(o, GrassPlacement.HorizontalOctant(dx, dz));
            Assert.Equal((o + 4) % 8, GrassPlacement.HorizontalOctant(-dx, -dz));
        }
        float minCos = (float)Math.Cos(Math.PI / 8.0) - 1e-4f;
        for (int deg = 0; deg < 360; deg++)
        {
            double rad = deg * Math.PI / 180.0;
            float fx = (float)Math.Cos(rad), fz = (float)Math.Sin(rad);
            int oct = GrassPlacement.HorizontalOctant(fx, fz);
            Assert.InRange(oct, 0, GrassPlacement.SortOctants - 1);
            GrassPlacement.OctantDirection(oct, out float dx, out float dz);
            Assert.True(fx * dx + fz * dz >= minCos, $"deg={deg} oct={oct} dot={fx * dx + fz * dz}");
        }
        Assert.Equal(0, GrassPlacement.HorizontalOctant(0f, 0f));
    }

    [Fact]
    public void SinkFollowsTheSlope()
    {
        Assert.Equal(0.05f, GrassPlacement.Sink(0f, 0.5f, 0.05f, 0.4f), 4);
        Assert.Equal(0.30f, GrassPlacement.Sink(0.5f, 0.5f, 0.05f, 0.4f), 4);
        Assert.Equal(0.30f, GrassPlacement.Sink(-0.5f, 0.5f, 0.05f, 0.4f), 4);
        Assert.Equal(0.4f, GrassPlacement.Sink(2f, 0.5f, 0.05f, 0.4f), 4);
    }

    [Fact]
    public void BoundsPaddingCoversWideCardsSlopesWindAndSeasonScale()
    {
        // Wide short card (2 m wide -> radius 1.0 m, height 0.2 m) on a steep conforming slope:
        // must expand past the 1.0 m card radius horizontally and past slope shear vertically.
        GrassPlacement.BoundsPadding(
            meshRadiusXZ: 1.0f, meshMinY: 0f, meshMaxY: 0.2f,
            maxHeight: 1f, maxWidthRatio: 1f,
            maxSeasonHeight: 1f, maxSeasonWidth: 1f,
            hasCardAtlas: true, conform: true,
            windBend: 0f, windFlutter: 0f, maxWindStrength: 0f,
            out float horiz, out float vMin, out float vMax);
        Assert.True(horiz > 1.08f, $"horiz={horiz}");
        Assert.True(vMin > 1.50f, $"vMin={vMin}");
        Assert.True(vMax > 1.50f, $"vMax={vMax}");

        // Seasonal height > 1, wind and negative meshMinY all expand the box monotonically.
        GrassPlacement.BoundsPadding(
            meshRadiusXZ: 0.5f, meshMinY: -0.1f, meshMaxY: 1.0f,
            maxHeight: 1.2f, maxWidthRatio: 1.1f,
            maxSeasonHeight: 1.3f, maxSeasonWidth: 1.3f,
            hasCardAtlas: true, conform: false,
            windBend: 1.5f, windFlutter: 1.0f, maxWindStrength: 1.0f,
            out float horizWind, out float vMinWind, out float vMaxWind);
        Assert.True(horizWind > 0.5f * 1.2f * 1.1f * 1.3f + 0.42f * 1.2f * 1.3f);
        Assert.True(vMinWind > 0.1f * 1.2f * 1.3f);
        Assert.True(vMaxWind >= 0.05f);
    }
}
