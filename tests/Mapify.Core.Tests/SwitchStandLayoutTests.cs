using Mapify.Core;
using Xunit.Abstractions;

namespace Mapify.Core.Tests;

public class SwitchStandLayoutTests
{
    private readonly ITestOutputHelper output;

    public SwitchStandLayoutTests(ITestOutputHelper output) => this.output = output;

    public static readonly TheoryData<SwitchStandKind> Kinds = new() { SwitchStandKind.HighStand, SwitchStandKind.GroundThrow };

    private static IEnumerable<StandMesh> Meshes(SwitchStandModel m) => new[] { m.Base, m.Spindle, m.Lever, m.Rod };

    /// <summary>A vector turned about +y by <paramref name="degrees"/> (Unity: +90° takes +z to +x).</summary>
    private static Vec3 Yaw(Vec3 v, double degrees)
    {
        double a = degrees * Math.PI / 180;
        return new Vec3(v.X * Math.Cos(a) + v.Z * Math.Sin(a), v.Y, -v.X * Math.Sin(a) + v.Z * Math.Cos(a));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TrianglesFaceTheirNormals(SwitchStandKind kind)
    {
        SwitchStandModel m = SwitchStandModel.Create(kind);
        foreach (StandMesh mesh in Meshes(m))
        {
            Assert.Equal(mesh.Positions.Count, mesh.Normals.Count);
            Assert.Equal(mesh.Positions.Count, mesh.Colors.Count);
            Assert.Equal(0, mesh.Triangles.Count % 3);
            for (int t = 0; t < mesh.Triangles.Count; t += 3)
            {
                int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
                Vec3 front = (mesh.Positions[b] - mesh.Positions[a]).Cross(mesh.Positions[c] - mesh.Positions[a]);
                Vec3 normal = mesh.Normals[a] + mesh.Normals[b] + mesh.Normals[c];
                Assert.True(front.Length > 1e-12, $"{kind}: degenerate triangle {t / 3}");
                Assert.True(front.Dot(normal) > 0, $"{kind}: triangle {t / 3} faces away from its normals");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void SharedMeshesServeBothSidesOfTheTrack(SwitchStandKind kind)
    {
        // A stand on the left has its frame turned 180°, which mirrors z: the static and turning meshes must not care.
        SwitchStandModel m = SwitchStandModel.Create(kind);
        foreach (StandMesh mesh in new[] { m.Base, m.Spindle, m.Rod })
        {
            var points = mesh.Positions.Select(p => (Math.Round(p.X, 6), Math.Round(p.Y, 6), Math.Round(p.Z, 6))).ToHashSet();
            foreach (Vec3 p in mesh.Positions)
                Assert.Contains((Math.Round(p.X, 6), Math.Round(p.Y, 6), Math.Round(-p.Z, 6)), points);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TrianglesStayWithinBudget(SwitchStandKind kind)
    {
        SwitchStandModel m = SwitchStandModel.Create(kind);
        output.WriteLine($"{kind}: base {m.Base.TriangleCount}, spindle {m.Spindle.TriangleCount}, lever {m.Lever.TriangleCount}, rod {m.Rod.TriangleCount}: {m.Triangles} triangles, " +
                         $"{Meshes(m).Sum(x => x.Positions.Count)} vertices");
        Assert.InRange(m.Triangles, 200, kind == SwitchStandKind.HighStand ? 1000 : 600);
    }

    [Fact]
    public void HighStandTargetShowsGreenAlongTheTrackWhenNormalAndRedWhenReversed()
    {
        SwitchStandModel m = SwitchStandModel.Create(SwitchStandKind.HighStand);
        // Face normals of each color, at normal (yaw 0) and reversed (the spindle's yaw at 1).
        foreach (var (reverse, seen, edge) in new[] { (0.0, StandColor.Green, StandColor.Red), (1.0, StandColor.Red, StandColor.Green) })
        {
            double yaw = SwitchStandPoses.SpindleYaw(reverse);
            for (int i = 0; i < m.Spindle.Positions.Count; i++)
            {
                Vec3 n = Yaw(m.Spindle.Normals[i], yaw);
                if (m.Spindle.Colors[i] == seen) Assert.True(Math.Abs(n.Z) > 0.999, $"{seen} faces along the track at {reverse}");
                if (m.Spindle.Colors[i] == edge) Assert.True(Math.Abs(n.Z) < 1e-6, $"{edge} is edge-on at {reverse}");
            }
            // The lamp's lenses agree with the targets.
            StandColor lens = seen == StandColor.Green ? StandColor.GreenLens : StandColor.RedLens;
            Assert.Contains(Enumerable.Range(0, m.Spindle.Positions.Count),
                i => m.Spindle.Colors[i] == lens && Math.Abs(Yaw(m.Spindle.Normals[i], yaw).Z) > 0.999);
        }
    }

    [Fact]
    public void LeversMoveAsTheirStandsDo()
    {
        var high = SwitchStandModel.Create(SwitchStandKind.HighStand);
        StandPose normal = SwitchStandPoses.Lever(high, 0), mid = SwitchStandPoses.Lever(high, 0.5), reversed = SwitchStandPoses.Lever(high, 1);
        Assert.Equal(-1, normal.Forward.Z, 9);            // along the track toward the switch points
        Assert.Equal(1, reversed.Forward.X, 9);           // square to the track, away from it
        Assert.InRange(mid.Forward.Y, 0.3, 0.45);         // lifted out of the keeper at mid throw
        foreach (StandPose p in new[] { normal, mid, reversed })
        {
            Assert.Equal(0, p.Forward.Dot(p.Up), 9);
            Assert.Equal(1, p.Up.Length, 9);
        }

        var ground = SwitchStandModel.Create(SwitchStandKind.GroundThrow);
        normal = SwitchStandPoses.Lever(ground, 0);
        mid = SwitchStandPoses.Lever(ground, 0.5);
        reversed = SwitchStandPoses.Lever(ground, 1);
        Assert.True(normal.Forward.Z < -0.98 && normal.Forward.Y < 0, "rests toward the switch points");
        Assert.True(reversed.Forward.Z > 0.98 && reversed.Forward.Y < 0, "rests toward the frog");
        Assert.Equal(1, mid.Forward.Y, 9);                // upright half way
        Assert.Equal(0, mid.Forward.X, 9);
        Assert.Equal(0, SwitchStandPoses.Ease(0), 12);
        Assert.Equal(1, SwitchStandPoses.Ease(1), 12);
        Assert.Equal(0.5, SwitchStandPoses.Ease(0.5), 12);
    }

    [Fact]
    public void RodFollowsTheSwitchPoints()
    {
        // Lined for the left route, the points (and the head rod) shift right.
        Assert.Equal(SwitchStandModel.RodHalfThrow, SwitchStandPoses.RodShift(-1, standOnRight: true), 12);
        Assert.Equal(-SwitchStandModel.RodHalfThrow, SwitchStandPoses.RodShift(-1, standOnRight: false), 12);
        Assert.Equal(-SwitchStandModel.RodHalfThrow, SwitchStandPoses.RodShift(1, standOnRight: true), 12);
        Assert.Equal(0, SwitchStandPoses.RodShift(0, standOnRight: true), 12);
    }

    [Fact]
    public void StandsClearPassingCarsOnTheirOwnTrack()
    {
        // A car body reaches about 1.6 m from its centerline; the high stand's
        // target and lamp keep 0.2 m more, and the ground throw stays below
        // 0.8 m over rail top (the low part of the clearance rule).
        var high = SwitchStandModel.Create(SwitchStandKind.HighStand);
        StandFootprintPart target = high.Footprint(2.37).Single(p => p.Name == "target");
        Assert.True(target.Tall);
        Assert.InRange(target.U0, 1.80, 1.90);
        foreach (StandFootprintPart part in high.Footprint(2.37).Where(p => p.Name != "rod" && p.Name != "tie"))
            Assert.True(part.U0 >= 1.80, $"high stand {part.Name} reaches {part.U0:0.000} m from the track");

        var ground = SwitchStandModel.Create(SwitchStandKind.GroundThrow);
        Assert.True(ground.Height <= 0.8);
        SwitchStandPoses.LeverSweep(ground, 64, out _, out _, out _, out _, out double top);
        Assert.True(top <= 0.8, $"ground throw lever reaches {top:0.000} m");
        foreach (StandFootprintPart part in ground.Footprint(2.22))
        {
            Assert.False(part.Tall, part.Name);
            if (part.Name != "rod" && part.Name != "tie") Assert.True(part.U0 >= 1.75, $"ground throw {part.Name} reaches {part.U0:0.000} m");
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FootprintHoldsEveryPartOverTheThrow(SwitchStandKind kind)
    {
        SwitchStandModel m = SwitchStandModel.Create(kind);
        List<StandFootprintPart> parts = m.Footprint(m.Across + SwitchStandModel.TieOverhang);
        foreach (StandFootprintPart p in parts)
            output.WriteLine($"{kind} {p.Name}: u {p.U0:0.000}..{p.U1:0.000}, a {p.A0:0.000}..{p.A1:0.000}{(p.Tall ? ", tall" : "")}");
        bool Inside(string name, double u, double a) => parts.Where(p => p.Name == name).Any(p => u >= p.U0 - 1e-9 && u <= p.U1 + 1e-9 && a >= p.A0 - 1e-9 && a <= p.A1 + 1e-9);
        double u0 = m.Across, a0 = SwitchStandModel.StandAlong;
        foreach (Vec3 p in m.Base.Positions) Assert.True(Inside("base", u0 + p.X, a0 + p.Z));
        foreach (Vec3 p in m.Spindle.Positions)
            for (double yaw = 0; yaw <= 90; yaw += 15)
            {
                Vec3 q = Yaw(p, yaw);
                Assert.True(Inside("target", u0 + q.X, a0 + q.Z));
            }
        for (int i = 0; i <= 20; i++)
        {
            StandPose pose = SwitchStandPoses.Lever(m, i / 20.0);
            Vec3 side = pose.Up.Cross(pose.Forward).Normalized;
            foreach (Vec3 p in m.Lever.Positions)
            {
                Vec3 q = pose.Position + side * p.X + pose.Up * p.Y + pose.Forward * p.Z;
                Assert.True(Inside("lever", u0 + q.X, a0 + q.Z));
            }
        }
        foreach (Vec3 p in m.Rod.Positions)
        {
            double u = u0 + p.X;
            if (u < 0.80 - 1e-9) continue; // the head rod lies within the switch's own track
            foreach (double shift in new[] { -SwitchStandModel.RodHalfThrow, SwitchStandModel.RodHalfThrow })
                Assert.True(Inside("rod", u + shift, SwitchStandModel.RodAlong + p.Z));
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ButtonCoversTheLeverAndTriggerCoversTheStand(SwitchStandKind kind)
    {
        SwitchStandModel m = SwitchStandModel.Create(kind);
        SwitchStandPoses.ButtonBox(m, out Vec3 center, out Vec3 size);
        SwitchStandPoses.LeverSweep(m, 33, out double u0, out double u1, out double a0, out double a1, out double top);
        Assert.True(center.X - size.X / 2 < u0 && center.X + size.X / 2 > u1);
        Assert.True(center.Z - size.Z / 2 < a0 && center.Z + size.Z / 2 > a1);
        Assert.True(center.Y + size.Y / 2 > top);
        Assert.True(m.TriggerBottom < 0 && m.TriggerTop > m.Height);
        output.WriteLine($"{kind}: button center {center}, size {size}; trigger {m.TriggerBottom:0.00}..{m.TriggerTop:0.00} m, radius {m.TriggerRadius:0.00} m");
    }

    [Fact]
    public void PaletteCellsAreDistinctAndOnlyLensesGlow()
    {
        var centers = new HashSet<(double, double)>();
        for (int c = 0; c < StandPalette.Cells; c++)
        {
            StandPalette.CellCenter((StandColor)c, out double u, out double v);
            Assert.InRange(u, 0, 1);
            Assert.InRange(v, 0, 1);
            Assert.True(centers.Add((u, v)));
            StandPalette.Entry e = StandPalette.Of((StandColor)c);
            bool glows = e.ER + e.EG + e.EB > 0;
            Assert.Equal((StandColor)c is StandColor.RedLens or StandColor.GreenLens, glows);
        }
    }
}
