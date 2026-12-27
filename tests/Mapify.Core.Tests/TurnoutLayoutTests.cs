using Mapify.Core;

namespace Mapify.Core.Tests;

public class TurnoutLayoutTests
{
    // Stock Derail Valley left-hand junction: straight
    // through route; diverging cubic (0,0,0) (0,0,6) (-0.392546,0,13.19794)
    // (-1.830024,0,24), then straight along its end tangent.
    private static readonly Vec3[] StockDiverging =
    {
        new Vec3(0, 0, 0), new Vec3(0, 0, 6), new Vec3(-0.392546, 0, 13.19794), new Vec3(-1.830024, 0, 24),
    };

    private static TurnoutRoute Straight(double length, Vec3 direction, double grade = 0)
    {
        var pts = new List<Vec3>();
        var ups = new List<Vec3>();
        for (double s = 0; s <= length + 1e-9; s += 0.5)
        {
            pts.Add(new Vec3(direction.X * s, grade * s, direction.Z * s));
            ups.Add(Vec3.Up);
        }
        return new TurnoutRoute(pts, ups);
    }

    private static Vec3 Bezier(Vec3[] c, double t)
    {
        double u = 1 - t;
        return c[0] * (u * u * u) + c[1] * (3 * u * u * t) + c[2] * (3 * u * t * t) + c[3] * (t * t * t);
    }

    /// <summary>The stock diverging route sampled every ~0.5 m, then straight on for <paramref name="extra"/> m.</summary>
    private static TurnoutRoute StockDivergingRoute(double extra, bool mirror = false, double maxLength = double.PositiveInfinity)
    {
        var dense = new List<Vec3>();
        for (int i = 0; i <= 4000; i++) dense.Add(Bezier(StockDiverging, i / 4000.0));
        var pts = new List<Vec3> { dense[0] };
        double acc = 0;
        for (int i = 1; i < dense.Count; i++)
        {
            acc += (dense[i] - dense[i - 1]).Length;
            if (acc >= 0.5 || i == dense.Count - 1)
            {
                pts.Add(dense[i]);
                acc = 0;
            }
        }
        Vec3 end = pts[pts.Count - 1];
        Vec3 dir = new Vec3(-1.437454, 0, 10.80206).Normalized;
        for (double s = 0.5; s <= extra + 1e-9; s += 0.5) pts.Add(end + dir * s);
        if (mirror) pts = pts.Select(p => new Vec3(-p.X, p.Y, p.Z)).ToList();
        double run = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            run += (pts[i] - pts[i - 1]).Length;
            if (run > maxLength)
            {
                pts.RemoveRange(i, pts.Count - i);
                break;
            }
        }
        return new TurnoutRoute(pts, pts.Select(_ => Vec3.Up).ToList());
    }

    /// <summary>A circular arc of radius <paramref name="radius"/> (negative: to the left) from the origin heading +z.</summary>
    private static TurnoutRoute Arc(double radius, double length, double grade = 0)
    {
        var pts = new List<Vec3>();
        for (double s = 0; s <= length + 1e-9; s += 0.5)
        {
            double a = s / radius;
            pts.Add(new Vec3(radius * (1 - Math.Cos(a)), grade * s, radius * Math.Sin(a)));
        }
        return new TurnoutRoute(pts, pts.Select(_ => Vec3.Up).ToList());
    }

    [Fact]
    public void RouteFramesUseUnitysRightHandSide()
    {
        TurnoutRoute r = Straight(10, new Vec3(0, 0, 1));
        RouteFrame f = r.At(4.2);
        Assert.Equal(4.2, f.Position.Z, 6);
        Assert.Equal(1, f.Right.X, 6);   // Unity: +x is right of +z
        Assert.Equal(1, f.Up.Y, 6);
        Assert.Equal(10, r.Length, 6);
        Assert.Equal(8, r.FirstStationAtOrAfter(3.9));
        Assert.Equal(12.0, r.At(12).Position.Z, 6); // extrapolated along the end tangent
    }

    [Fact]
    public void StockGeometryPutsTheFrogWhereTheStockJunctionHasIt()
    {
        TurnoutLayout t = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(20), new TurnoutSpec());
        Assert.True(t.Valid, t.Problem);
        Assert.Equal(1, t.LeftRoute);          // the stock diverging route goes to -x
        Assert.Equal(0, t.RightRoute);
        Assert.InRange(t.FrogPoint, 20.6, 21.2);     // vanilla mesh: frog point at 20.9 m
        Assert.InRange(t.FrogAngleDegrees, 6.8, 7.2);
        Assert.InRange(t.FrogNumber, 7.9, 8.4);
        Assert.InRange(t.Throat, t.FrogPoint - 0.6, t.FrogPoint - 0.2);
        Assert.False(t.Truncated);
        // Generated rails resume on route stations a few meters past the frog.
        for (int r = 0; r < 2; r++)
        {
            Assert.InRange(t.RailEnd[r], t.FrogPoint + 1.5, t.FrogPoint + 6);
            Assert.InRange(t.TieEnd[r], t.RailEnd[r] - 1.2, t.RailEnd[r] + 0.01);
        }
        Assert.Equal(0, t.RailEnd[0] % 0.5, 6);
        Assert.Equal(new[] { "stock rail left", "stock rail right", "wing rail left", "wing rail right", "frog point left", "frog point right", "guard rail left", "guard rail right" },
            t.StaticRails.Select(p => p.Name).ToArray());
    }

    [Fact]
    public void StockRailsAndFrogFollowTheRunningEdges()
    {
        var spec = new TurnoutSpec();
        TurnoutLayout t = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(20), spec);
        RailPiece right = t.StaticRails.Single(p => p.Name == "stock rail right");
        Assert.All(right.Stations, s => Assert.Equal(spec.RailOffset, s.Position.X, 6));   // straight route's right rail
        RailPiece leg = t.StaticRails.Single(p => p.Name == "frog point right");          // the straight route's V leg
        Assert.Equal(+1, leg.GaugeSide);
        RailStation first = leg.Stations[0];
        Assert.InRange(first.Scale, 0.07, 0.10);  // half the 12 mm point width of a 70 mm head
        Assert.Equal(-spec.RailOffset, first.Position.X, 3);
        Assert.Equal(1.0, leg.Stations[leg.Stations.Count - 1].Scale, 6);
        // The straight route's wing rail runs one flangeway outside the diverging route's running edge.
        RailPiece wing = t.StaticRails.Single(p => p.Name == "wing rail right");
        Assert.Equal(-1, wing.GaugeSide);
        Assert.Equal(-spec.Gauge / 2 + spec.FrogFlangeway + spec.HeadHalfWidth, wing.Stations[1].Position.X, 6);
        // It continues the diverging route's closure rail, which ends at the throat (the pivot of its switch point).
        Assert.Equal(0, (wing.Stations[0].Position - t.MovingRails[0].Rail.Stations.Last().Position).Length, 6);
        Assert.InRange((wing.Stations[0].Position - wing.Stations[1].Position).Length, 0.2, 0.26);
        Assert.Equal(-spec.Gauge / 2 + spec.FrogFlangeway + spec.HeadHalfWidth, wing.Stations[0].Position.X, 3);
    }

    [Fact]
    public void SwitchPointsOpenTowardTheTrackCenterByTheStockThrow()
    {
        var spec = new TurnoutSpec();
        TurnoutLayout t = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(20), spec);
        foreach (MovingRail m in t.MovingRails)
        {
            Vec3 tip = m.Rail.Stations[0].Position;
            Vec3 arm = tip - m.Pivot;
            double a = m.OpenAngle * Math.PI / 180;
            // Rotate about +y (Unity: positive is clockwise seen from above).
            var open = new Vec3(arm.X * Math.Cos(a) + arm.Z * Math.Sin(a), arm.Y, -arm.X * Math.Sin(a) + arm.Z * Math.Cos(a));
            Vec3 move = open - arm;
            Assert.InRange(move.Length, spec.PointThrow * 0.99, spec.PointThrow * 1.01);
            // Points open toward their own running edge, away from the stock rail.
            Assert.Equal(m.Rail.GaugeSide, Math.Sign(move.X));
            Assert.Equal(0, m.Rail.Stations[0].Position.Z, 2);
            Assert.InRange(m.Rail.Stations[0].Scale, spec.PointMinScale, spec.PointMinScale + 1e-9);
        }
        // Selecting a route closes its point and opens the other.
        Assert.Equal(0.0, t.Openness(0, t.LeftRoute));
        Assert.Equal(1.0, t.Openness(1, t.LeftRoute));
        Assert.Equal(1.0, t.Openness(0, t.RightRoute));
        Assert.Equal(0.0, t.Openness(1, t.RightRoute));
    }

    [Fact]
    public void TiesSpanBothRoutesAndGrowWithTheSeparation()
    {
        var spec = new TurnoutSpec();
        TurnoutLayout t = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(20), spec);
        TurnoutTie first = t.Ties[0];
        Assert.Equal(spec.TieFirst, first.Center.Z, 2);
        Assert.Equal(-spec.TieTop, first.Center.Y, 6);
        Assert.InRange(first.End - first.Start, 2 * (spec.RailOffset + spec.TieOverhang) - 0.07, 2 * (spec.RailOffset + spec.TieOverhang) + 0.07);
        TurnoutTie last = t.Ties[t.Ties.Count - 1];
        Assert.True(last.End - last.Start > first.End - first.Start + 1.5);
        Assert.Equal(spec.TieSpacing, t.Ties[1].Center.Z - t.Ties[0].Center.Z, 3);
        Assert.All(t.Ties, tie => Assert.Equal(1, tie.Right.X, 6));   // square to the straight route, as on the stock junction
        Assert.NotEmpty(t.Anchors);
    }

    [Fact]
    public void AStandExtendsTheTieUnderIt()
    {
        var spec = new TurnoutSpec();
        var stand = new Vec3(2.574, 0, 1.875);
        TurnoutLayout t = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(20), spec, stand);
        TurnoutTie tie = t.Ties.Single(x => Math.Abs(x.Center.Z - 1.875) < 0.1);
        Assert.InRange(tie.End, 2.574 + spec.StandTieOverhang - 0.01, 2.574 + spec.StandTieOverhang + 0.06);
        // Derail Valley's stand stands on one tie; its neighbors keep their length.
        Assert.All(t.Ties.Where(x => x.Center.Z < 5 && Math.Abs(x.Center.Z - 1.875) > 0.1), x => Assert.True(x.End < 2.0));
    }

    [Fact]
    public void AnAmericanStandSitsOnTwoHeadBlockTies()
    {
        // A stand in the crib between the ties at 1.125 and 1.875 m (Mapify.Core.SwitchStandModel), on the left.
        var spec = new TurnoutSpec();
        var stand = new Vec3(-SwitchStandModel.Create(SwitchStandKind.HighStand).Across, 0, SwitchStandModel.StandAlong);
        TurnoutLayout t = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(20), spec, stand);
        var headBlock = t.Ties.Where(x => x.Center.Z < 5 && x.Start < -2.0).Select(x => x.Center.Z).OrderBy(z => z).ToArray();
        Assert.Equal(new[] { SwitchStandModel.HeadBlockTie0, SwitchStandModel.HeadBlockTie1 }, headBlock.Select(z => Math.Round(z, 3)).ToArray());
        Assert.All(t.Ties.Where(x => x.Center.Z < 5 && x.Start < -2.0), x => Assert.InRange(x.Start, stand.X - spec.StandTieOverhang - 0.06, stand.X - spec.StandTieOverhang + 0.01));
    }

    [Fact]
    public void MirroredStockGeometryMirrorsTheRoutes()
    {
        TurnoutLayout t = TurnoutPlanner.Plan(StockDivergingRoute(20, mirror: true), Straight(40, new Vec3(0, 0, 1)), new TurnoutSpec());
        Assert.True(t.Valid, t.Problem);
        Assert.Equal(1, t.LeftRoute);
        Assert.Equal(0, t.RightRoute);
        Assert.InRange(t.FrogPoint, 20.6, 21.2);
    }

    [Fact]
    public void CurvedAndSharpTurnoutsOnGradeWork()
    {
        // A sharp frog (about #5) off a through route curving the other way, on a 2 % grade.
        TurnoutLayout t = TurnoutPlanner.Plan(Arc(400, 40, 0.02), Arc(-60, 30, 0.02), new TurnoutSpec());
        Assert.True(t.Valid, t.Problem);
        Assert.Equal(1, t.LeftRoute);
        Assert.InRange(t.FrogNumber, 4.0, 6.5);
        RailPiece stock = t.StaticRails[0];
        RailStation last = stock.Stations[stock.Stations.Count - 1];
        Assert.InRange(last.Position.Y, 0.02 * t.RailEnd[1] - 0.05, 0.02 * t.RailEnd[1] + 0.05);
        Assert.All(t.Ties, tie => Assert.True(tie.End > tie.Start));
    }

    [Fact]
    public void AShortRouteTruncatesTheTurnout()
    {
        // The diverging route stops 1 m past the frog point (another switch begins there).
        TurnoutLayout full = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(20), new TurnoutSpec());
        TurnoutLayout t = TurnoutPlanner.Plan(Straight(40, new Vec3(0, 0, 1)), StockDivergingRoute(0, maxLength: 21.9), new TurnoutSpec());
        Assert.True(t.Valid, t.Problem);
        Assert.True(t.Truncated);
        Assert.True(t.RailEnd[1] < full.RailEnd[1]);
    }

    [Fact]
    public void ParallelOrTooShortRoutesAreRejected()
    {
        TurnoutLayout same = TurnoutPlanner.Plan(Straight(30, new Vec3(0, 0, 1)), Straight(30, new Vec3(0, 0, 1)), new TurnoutSpec());
        Assert.False(same.Valid);
        // The frog lies beyond the end of the diverging route.
        TurnoutLayout early = TurnoutPlanner.Plan(Straight(30, new Vec3(0, 0, 1)), Arc(-1000, 30), new TurnoutSpec());
        Assert.False(early.Valid);
        Assert.Contains("frog does not fit", early.Problem);
    }
}
