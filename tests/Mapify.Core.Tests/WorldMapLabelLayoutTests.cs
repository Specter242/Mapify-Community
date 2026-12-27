using Mapify.Core;

namespace Mapify.Core.Tests;

public class WorldMapLabelLayoutTests
{
    private const float Half = WorldMapLabelLayout.VanillaMapHalfExtent;

    // A vanilla name's box: 0.04 m square, pivot centered (Build 99 handheld and office maps).
    private const float BoxXMin = -0.02f, BoxXMax = 0.02f, BoxCenterY = 0f;

    private static MapPoint Vanilla(float x, float z) =>
        WorldMapLabelLayout.MarkerPosition(x, z, 16384, 16384, 0, 0, Half, Half);

    private static MapPoint LargeMap(float x, float z) =>
        WorldMapLabelLayout.MarkerPosition(x, z, 65536, 65536, 0, 0, Half, Half);

    [Fact]
    public void MarkersSpreadTheWorldAcrossTheMap()
    {
        MapPoint center = LargeMap(32768, 32768);
        Assert.Equal(0f, center.X, 5);
        Assert.Equal(0f, center.Z, 5);
        MapPoint origin = LargeMap(0, 0);
        Assert.Equal(-Half, origin.X, 6);
        Assert.Equal(-Half, origin.Z, 6);
        MapPoint corner = LargeMap(65536, 65536);
        Assert.Equal(Half, corner.X, 6);
        Assert.Equal(Half, corner.Z, 6);
    }

    [Fact]
    public void MarkersOutsideTheWorldStayOnItsEdge()
    {
        MapPoint p = LargeMap(-500, 70000);
        Assert.Equal(-Half, p.X, 6);
        Assert.Equal(Half, p.Z, 6);
    }

    [Fact]
    public void TheWorldOffsetIsSubtracted()
    {
        MapPoint p = WorldMapLabelLayout.MarkerPosition(1000, 2000, 16384, 16384, 1000, 2000, Half, Half);
        Assert.Equal(-Half, p.X, 6);
        Assert.Equal(-Half, p.Z, 6);
    }

    [Fact]
    public void AZeroSizedWorldPutsEverythingAtTheCorner()
    {
        MapPoint p = WorldMapLabelLayout.MarkerPosition(5, 5, 0, 0, 0, 0, Half, Half);
        Assert.Equal(-Half, p.X, 6);
        Assert.Equal(-Half, p.Z, 6);
    }

    [Theory]
    [InlineData(2048f, 4096f)]
    [InlineData(8192f, 8192f)]
    [InlineData(12288f, 10240f)]
    public void NamesAlignWithTheirMarkersAwayFromTheEastEdge(float anchorX, float anchorZ)
    {
        MapPoint marker = Vanilla(anchorX, anchorZ);
        NamePlacement placement = WorldMapLabelLayout.NameBeside(marker.X, Half, BoxXMin, BoxXMax, BoxCenterY);
        Assert.Equal(NameSide.Right, placement.Side);
        Assert.Equal(WorldMapLabelLayout.NameGap, placement.OffsetX + BoxXMin, 6);
        Assert.Equal(0f, placement.OffsetY);
    }

    [Theory]
    [InlineData(15360f, 1024f)]
    [InlineData(16384f, 8192f)]
    public void NamesAtTheEastEdgeGoWestOfTheirStationAsInVanilla(float anchorX, float anchorZ)
    {
        MapPoint marker = Vanilla(anchorX, anchorZ);
        NamePlacement placement = WorldMapLabelLayout.NameBeside(marker.X, Half, BoxXMin, BoxXMax, BoxCenterY);
        Assert.Equal(NameSide.Left, placement.Side);
        // The right-aligned text ends the gap short of the dot.
        Assert.Equal(marker.X - WorldMapLabelLayout.NameGap, marker.X + placement.OffsetX + BoxXMax, 6);
    }

    [Fact]
    public void AnInteriorStationNameStartsJustEastOfItsDot()
    {
        MapPoint marker = LargeMap(40000f, 45000f);
        NamePlacement placement = WorldMapLabelLayout.NameBeside(marker.X, Half, BoxXMin, BoxXMax, BoxCenterY);
        Assert.Equal(NameSide.Right, placement.Side);
        float textStart = marker.X + placement.OffsetX + BoxXMin;
        Assert.Equal(marker.X + WorldMapLabelLayout.NameGap, textStart, 6);
        Assert.Equal(0f, placement.OffsetY, 6);
    }

    [Fact]
    public void AnOffCenterPivotIsAllowedFor()
    {
        // Pivot at the box's bottom-left corner: the box runs from 0 to 0.04 both ways.
        NamePlacement placement = WorldMapLabelLayout.NameBeside(0f, Half, 0f, 0.04f, 0.02f);
        Assert.Equal(WorldMapLabelLayout.NameGap, placement.OffsetX, 6);
        Assert.Equal(-0.02f, placement.OffsetY, 6);
    }

    // The handheld map's Names: 0.5 mm above the paper, turned 90 degrees about x so its y runs north.
    private static readonly LocalPose Names = new LocalPose(0, 0.0005f, 0, 0.70710677f, 0, 0, 0.70710677f, 1, 1, 1);
    private static readonly LocalPose Identity = new LocalPose(0, 0, 0, 0, 0, 0, 1, 1, 1, 1);

    [Fact]
    public void TheNamesPlaneHasEastAsXAndNorthAsY()
    {
        // Through MapPaper (identity under the handheld map's root) into Names.
        var (x, y, z) = LocalPoseChain.FromAncestor(new[] { Identity, Names }, 0.03f, 0.0005f, -0.12f);
        Assert.Equal(0.03f, x, 6);
        Assert.Equal(-0.12f, y, 6);
        Assert.Equal(0f, z, 6);
    }

    [Fact]
    public void LocalPosesInvertExactly()
    {
        var pose = new LocalPose(0.883f, 3.899f, -1.784f, -0.5f, 0.5f, 0.5f, 0.5f, 3, 1, 3); // an office's MapPaperOffice
        var (lx, ly, lz) = LocalPoseChain.ParentToLocal(pose, 1.2f, 3.5f, -2.25f);
        var (px, py, pz) = LocalPoseChain.LocalToParent(pose, lx, ly, lz);
        Assert.Equal(1.2f, px, 5);
        Assert.Equal(3.5f, py, 5);
        Assert.Equal(-2.25f, pz, 5);
    }

    [Fact]
    public void AZeroScaleCannotBeInverted() =>
        Assert.Throws<ArgumentException>(() => LocalPoseChain.ParentToLocal(new LocalPose(0, 0, 0, 0, 0, 0, 1, 0, 1, 1), 1, 1, 1));

    [Fact]
    public void GoingThroughWorldSpaceFarOutLosesMillimeters()
    {
        // Why the names avoid world space: the map item 40 km out before the floating origin moves.
        var root = new LocalPose(40000f, 128f, 45000f, 0, 0.38268343f, 0, 0.9238795f, 1, 1, 1);
        float mx = 0.0281f, mz = 0.0569f;
        var viaLocal = LocalPoseChain.FromAncestor(new[] { Identity, Names }, mx, 0.0005f, mz);
        var (wx, wy, wz) = LocalPoseChain.LocalToParent(root, mx, 0.0005f, mz);
        var (rx, ry, rz) = LocalPoseChain.ParentToLocal(root, wx, wy, wz);
        var viaWorld = LocalPoseChain.FromAncestor(new[] { Identity, Names }, rx, ry, rz);
        Assert.Equal(mx, viaLocal.x, 6);
        Assert.Equal(mz, viaLocal.y, 6);
        float error = MathF.Max(MathF.Abs(viaWorld.x - mx), MathF.Abs(viaWorld.y - mz));
        Assert.True(error > 0.0005f, $"world round trip error {error} m");
    }
}
