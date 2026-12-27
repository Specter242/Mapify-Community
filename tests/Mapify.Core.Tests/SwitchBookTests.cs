using System.Collections.Generic;
using System.Linq;
using Mapify.Core;

namespace Mapify.Core.Tests;

public class SwitchBookTests
{
    private static SwitchBookData ValidSample() => new()
    {
        Version = 1,
        Switches = new List<SwitchBookSwitch>
        {
            new() { Id = "NP-01", X = 100.0, Y = 50.0, Z = 200.0 },
            new() { Id = "NP-02", X = 150.0, Y = 50.0, Z = 200.0 },
            new() { Id = "WM-01", X = 500.0, Y = 60.0, Z = 220.0 },
        },
        RouteMap = new SwitchBookRouteMap
        {
            Grid = 32,
            Title = "EXAMPLE LINE",
            Tiles = new List<SwitchBookTile>
            {
                new() { Sprite = "SM-TracksStraight", X = 0f, Y = 0f, Rot = 90f },
                new() { Sprite = "SM-Switch", X = 0f, Y = 0f, Rot = 0f },
            },
            Cells = new List<SwitchBookCell>
            {
                new() { SwitchId = "NP-01", X = 16, Y = 16 },
                new() { SwitchId = "WM-01", X = 20, Y = 16 },
            },
        },
        Booklet = new SwitchBookBooklet
        {
            CoverTitle = "EXAMPLE LINE",
            Stations = new List<SwitchBookStation>
            {
                new()
                {
                    Code = "NP",
                    Name = "NORTH PORT",
                    Color = "#B5462E",
                    Pages = new List<SwitchBookPage>
                    {
                        new()
                        {
                            YardId = "A",
                            YardType = "OVERVIEW",
                            Tiles = new List<SwitchBookTile> { new() { Sprite = "SM-TracksStraight", X = 0f, Y = 0f, Rot = 90f } },
                            Cells = new List<SwitchBookCell> { new() { SwitchId = "NP-01", X = 11, Y = 15 } },
                        },
                        new()
                        {
                            YardId = "B",
                            YardType = "FREIGHT YARD",
                            Tiles = new List<SwitchBookTile> { new() { Sprite = "SM-TracksStraight", X = 0f, Y = 0f, Rot = 90f } },
                            Cells = new List<SwitchBookCell> { new() { SwitchId = "NP-02", X = 11, Y = 15 } },
                        },
                    },
                },
                new()
                {
                    Code = "WM",
                    Name = "WEST MILL",
                    Color = "#7A8B3C",
                    Pages = new List<SwitchBookPage>
                    {
                        new()
                        {
                            YardId = "A",
                            YardType = "YARD",
                            Tiles = new List<SwitchBookTile> { new() { Sprite = "SM-TracksStraight", X = 0f, Y = 0f, Rot = 90f } },
                            Cells = new List<SwitchBookCell> { new() { SwitchId = "WM-01", X = 11, Y = 15 } },
                        },
                    },
                },
            },
        },
    };

    [Fact]
    public void ValidBookPassesValidation()
    {
        var errors = SwitchBookValidation.Validate(ValidSample());
        Assert.Empty(errors);
    }

    [Fact]
    public void ValidationRejectsUnknownSwitchesOutOfBoundsAndDuplicates()
    {
        var book = ValidSample();
        book.RouteMap.Cells.Add(new SwitchBookCell { SwitchId = "MISSING", X = 16, Y = 16 });
        book.Booklet.Stations[0].Pages[0].Cells.Add(new SwitchBookCell { SwitchId = "NP-02", X = 23, Y = 0 });
        book.Booklet.Stations[0].Color = "not-a-color";

        var errors = SwitchBookValidation.Validate(book);
        Assert.Contains(errors, e => e.Contains("unknown switch 'MISSING'"));
        Assert.Contains(errors, e => e.Contains("duplicate touch cell (16, 16)"));
        Assert.Contains(errors, e => e.Contains("outside 23x31"));
        Assert.Contains(errors, e => e.Contains("invalid hex color"));
    }

    [Fact]
    public void ChaptersAreContiguousAndMatchStationPageCounts()
    {
        var chapters = SwitchBookValidation.BuildChapters(ValidSample().Booklet, leadingPages: 2);
        Assert.Equal(4, chapters.Count);
        Assert.Equal(new SwitchBookChapterRange(0, 0, false), chapters[0]);
        Assert.Equal(new SwitchBookChapterRange(1, 1, false), chapters[1]);
        Assert.Equal(new SwitchBookChapterRange(2, 3, true), chapters[2]);
        Assert.Equal(new SwitchBookChapterRange(4, 4, true), chapters[3]);
        for (int i = 0; i < chapters.Count - 1; i++)
            Assert.Equal(1, chapters[i + 1].StartPage - chapters[i].EndPage);
    }

    [Fact]
    public void MatcherBindsOneToOneByNearestAndAssignsFallbackIds()
    {
        var authored = new List<SwitchBookSwitch>
        {
            new() { Id = "NP-01", X = 100.0, Y = 10.0, Z = 200.0 },
            new() { Id = "NP-02", X = 102.0, Y = 10.0, Z = 200.0 },
            new() { Id = "FAR-01", X = 999.0, Y = 10.0, Z = 999.0 },
        };
        var runtime = new List<(double, double, double)>
        {
            (102.1, 10.0, 200.0), // closest to NP-02
            (100.2, 10.0, 200.0), // closest to NP-01
            (500.0, 10.0, 500.0), // unmatched -> SW-001
        };

        var result = SwitchBookMatcher.Match(authored, runtime, maxDistanceMeters: 3.0);
        Assert.Equal(1, result.IndexById["NP-01"]);
        Assert.Equal(0, result.IndexById["NP-02"]);
        Assert.False(result.IndexById.ContainsKey("FAR-01"));
        Assert.Equal(new[] { "NP-02", "NP-01", "SW-001" }, result.IdByIndex);
        Assert.Equal(new[] { "FAR-01" }, result.UnmatchedAuthoredIds);
        Assert.Equal(1, result.UnmatchedRuntimeCount);
        Assert.InRange(result.MaxMatchedDistance, 0.19, 0.21);
    }

    [Fact]
    public void TabStripResizeKeepsSlotZeroAnchoredWhenShrinkingAndGrowing()
    {
        // Stock 20 tabs of 10 mm each -> width 200 mm, centered at x=0 -> slot 0 center at -95 mm.
        var shrink = SwitchBookTabStrip.Resize(0.01f, oldCount: 20, newCount: 8, flipHorizontal: false, oldColliderSizeX: 0.20f, oldColliderSizeZ: 0.04f);
        Assert.Equal(0.08f, shrink.NewColliderSizeX, 5);
        // New slot 0 center = shift - newWidth/2 + cell/2 = -0.06 - 0.04 + 0.005 = -0.095.
        float slot0AfterShrink = shrink.ShiftLocalX - shrink.NewColliderSizeX * 0.5f + 0.005f;
        Assert.Equal(-0.095f, slot0AfterShrink, 5);

        // Flipped strip: slot 0 center at +95 mm.
        var flippedShrink = SwitchBookTabStrip.Resize(0.01f, oldCount: 20, newCount: 8, flipHorizontal: true, oldColliderSizeX: 0.20f, oldColliderSizeZ: 0.04f);
        float flippedSlot0 = flippedShrink.ShiftLocalX + flippedShrink.NewColliderSizeX * 0.5f - 0.005f;
        Assert.Equal(0.095f, flippedSlot0, 5);
    }

    [Fact]
    public void TabPixelsClearsStockTabsAndPaintsMissingLettersLikeDKLY()
    {
        // Build a synthetic 240x40 RGBA tab column with 4 stock tabs (CP, FF, SM, SW) starting at x=10, tabWidth=40.
        int w = 240, h = 40;
        var rgba = new byte[w * h * 4];
        byte[] ground = { 120, 120, 120, 255 };
        for (int i = 0; i < w * h; i++)
        {
            rgba[4 * i] = ground[0];
            rgba[4 * i + 1] = ground[1];
            rgba[4 * i + 2] = ground[2];
            rgba[4 * i + 3] = ground[3];
        }

        // Paint 4 stock colored tabs at x=10..169 with a simple ink block for their letters.
        byte[][] tabColors = { new byte[] { 180, 50, 40 }, new byte[] { 40, 120, 180 }, new byte[] { 50, 150, 70 }, new byte[] { 150, 100, 40 } };
        for (int t = 0; t < 4; t++)
        {
            int x0 = 10 + t * 40;
            for (int y = 0; y < h; y++)
                for (int x = x0; x < x0 + 40; x++)
                {
                    int i = 4 * (y * w + x);
                    rgba[i] = tabColors[t][0];
                    rgba[i + 1] = tabColors[t][1];
                    rgba[i + 2] = tabColors[t][2];
                    rgba[i + 3] = 255;
                }
            // Two separate letter strokes in rows y=12..25 (2-letter 1-row code).
            for (int y = 12; y <= 25; y++)
            {
                for (int x = x0 + 8; x <= x0 + 14; x++)
                {
                    int i = 4 * (y * w + x);
                    rgba[i] = 222; rgba[i + 1] = 219; rgba[i + 2] = 222;
                }
                for (int x = x0 + 22; x <= x0 + 28; x++)
                {
                    int i = 4 * (y * w + x);
                    rgba[i] = 222; rgba[i + 1] = 219; rgba[i + 2] = 222;
                }
            }
        }

        var notes = new List<string>();
        var painter = new SwitchBookTabPixels(rgba, w, h);
        Assert.True(painter.Measure(new[] { "CP", "FF", "SM", "SW" }, notes));
        Assert.Equal(10, painter.Left);
        Assert.Equal(40, painter.TabWidth);

        painter.ClearStockTabs();
        // Stock slot 3 (x=130..169) should now be grey ground.
        int slot3Sample = 4 * (4 * w + 150);
        Assert.Equal(120, rgba[slot3Sample]);
        Assert.Equal(120, rgba[slot3Sample + 1]);

        // Paint custom tabs containing missing letters D, K, L, Y.
        Assert.True(painter.PaintCustomTab(0, "DC", 60, 120, 110, notes));
        Assert.True(painter.PaintCustomTab(1, "FK", 160, 115, 40, notes));
        Assert.True(painter.PaintCustomTab(2, "PL", 100, 130, 55, notes));
        Assert.True(painter.PaintCustomTab(3, "MY", 145, 55, 80, notes));

        // Verify each custom tab has both its background color and bright ink pixels from rendered letters!
        for (int t = 0; t < 4; t++)
        {
            int x0 = 10 + t * 40;
            int inkCount = 0;
            for (int y = 0; y < h; y++)
                for (int x = x0; x < x0 + 40; x++)
                {
                    int i = 4 * (y * w + x);
                    if (rgba[i] > 200 && rgba[i + 1] > 200 && rgba[i + 2] > 200)
                        inkCount++;
                }
            Assert.True(inkCount >= 20, $"tab {t} should have crisp rendered letter pixels (got {inkCount})");
        }
    }

    [Fact]
    public void HexColorParserSupportsSixAndEightDigits()
    {
        Assert.True(SwitchBookColor.TryParseHex("#B5462E", out byte r, out byte g, out byte b, out byte a));
        Assert.Equal((0xB5, 0x46, 0x2E, 0xFF), (r, g, b, a));

        Assert.True(SwitchBookColor.TryParseHex("3E8E7E80", out r, out g, out b, out a));
        Assert.Equal((0x3E, 0x8E, 0x7E, 0x80), (r, g, b, a));

        Assert.False(SwitchBookColor.TryParseHex("#123", out _, out _, out _, out _));
    }

    [Fact]
    public void TextContrastPicksWhiteOnDarkBannersAndBlackOnLightBanners()
    {
        // Dark maroon, navy and brown backgrounds use white text.
        Assert.True(SwitchBookColor.UseWhiteText(0xA2, 0x3B, 0x5C));
        Assert.True(SwitchBookColor.UseWhiteText(0x2B, 0x5B, 0x84));
        Assert.True(SwitchBookColor.UseWhiteText(0x6B, 0x4E, 0x2E));
        Assert.True(SwitchBookColor.UseWhiteText(0x00, 0x00, 0x00));

        // Bright goldenrod (#C98A2B), yellow (#F0D040), white -> dark text
        Assert.False(SwitchBookColor.UseWhiteText(0xC9, 0x8A, 0x2B));
        Assert.False(SwitchBookColor.UseWhiteText(0xF0, 0xD0, 0x40));
        Assert.False(SwitchBookColor.UseWhiteText(0xFF, 0xFF, 0xFF));
    }

    [Fact]
    public void RouteOverlayShiftMovesTopLeftTitleBlockIntoEmptyBottomCenterBay()
    {
        // A synthetic grid with a clear region below the crossbar.
        var tiles = new List<(float X, float Y)>();
        for (float y = -760f; y <= 700f; y += 40f)
        {
            tiles.Add((-560f, y));
            tiles.Add((560f, y));
        }
        for (float x = -560f; x <= 560f; x += 40f)
            tiles.Add((x, 480f));
        for (float y = 0f; y <= 480f; y += 40f)
        {
            tiles.Add((0f, y));
            tiles.Add((200f, y));
        }

        // Stock Title/Info/LogoDV block in top-left overlapping the tracks
        float minX = -720f, maxX = -60f, minY = 260f, maxY = 680f;
        (float dx, float dy) = SwitchBookLayout.ChooseRouteOverlayShift(minX, minY, maxX, maxY, tiles);

        float newMinX = minX + dx, newMaxX = maxX + dx;
        float newMinY = minY + dy, newMaxY = maxY + dy;
        Assert.True(newMinX >= -760f && newMaxX <= 760f);
        Assert.True(newMinY >= -760f && newMaxY <= 760f);

        // Zero tiles inside or within 40 px of the relocated overlay block
        foreach ((float tx, float ty) in tiles)
        {
            bool overlaps = tx >= newMinX - 40f && tx <= newMaxX + 40f && ty >= newMinY - 40f && ty <= newMaxY + 40f;
            Assert.False(overlaps, $"Relocated overlay [{newMinX},{newMaxX}]x[{newMinY},{newMaxY}] overlaps tile ({tx},{ty})");
        }
    }

    [Fact]
    public void RouteOverlayShiftLeavesAlreadyClearOverlayInPlace()
    {
        var tiles = new List<(float X, float Y)> { (400f, -400f), (500f, -500f) };
        (float dx, float dy) = SwitchBookLayout.ChooseRouteOverlayShift(-700f, 300f, -200f, 650f, tiles);
        Assert.Equal((0f, 0f), (dx, dy));
    }
}
