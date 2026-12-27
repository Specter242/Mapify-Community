using System;
using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>
    /// American switch stands of the 1920s to 1950s that Mapify can draw in
    /// place of Derail Valley's stand (lever, counterweight and round target).
    /// </summary>
    public enum SwitchStandKind
    {
        /// <summary>A tall harp stand: harp-shaped frame, hand lever, a turning red and green target and a switch lamp.</summary>
        HighStand = 1,
        /// <summary>A low ground throw (Racor style): a housing on the head-block ties, a lever swung over end to end, and a small target.</summary>
        GroundThrow = 2,
    }

    /// <summary>Cells of the stands' shared palette texture.</summary>
    public enum StandColor
    {
        Iron = 0,
        Rust = 1,
        Red = 2,
        Green = 3,
        White = 4,
        Black = 5,
        RedLens = 6,
        GreenLens = 7,
        Steel = 8,
    }

    /// <summary>The palette: albedo (sRGB), metallic, smoothness and emission per cell.</summary>
    public static class StandPalette
    {
        public const int Cells = 9;
        /// <summary>Cells per row of the palette texture (4 × 4 cells).</summary>
        public const int Columns = 4;

        public struct Entry
        {
            public double R, G, B;
            public double Metallic, Smoothness;
            /// <summary>Emitted color (linear, before the material's emission strength); black for none.</summary>
            public double ER, EG, EB;
        }

        public static Entry Of(StandColor color)
        {
            switch (color)
            {
                case StandColor.Iron: return new Entry { R = 0.17, G = 0.16, B = 0.15, Metallic = 0.35, Smoothness = 0.28 };
                case StandColor.Rust: return new Entry { R = 0.33, G = 0.21, B = 0.14, Metallic = 0.10, Smoothness = 0.15 };
                case StandColor.Red: return new Entry { R = 0.78, G = 0.09, B = 0.06, Smoothness = 0.35 };
                case StandColor.Green: return new Entry { R = 0.10, G = 0.52, B = 0.24, Smoothness = 0.35 };
                case StandColor.White: return new Entry { R = 0.84, G = 0.82, B = 0.76, Smoothness = 0.30 };
                case StandColor.Black: return new Entry { R = 0.06, G = 0.06, B = 0.06, Smoothness = 0.30 };
                case StandColor.RedLens: return new Entry { R = 0.85, G = 0.12, B = 0.08, Smoothness = 0.85, ER = 1.0, EG = 0.12, EB = 0.05 };
                case StandColor.GreenLens: return new Entry { R = 0.12, G = 0.75, B = 0.45, Smoothness = 0.85, ER = 0.10, EG = 1.0, EB = 0.45 };
                case StandColor.Steel: return new Entry { R = 0.42, G = 0.41, B = 0.40, Metallic = 0.60, Smoothness = 0.40 };
                default: throw new ArgumentOutOfRangeException(nameof(color));
            }
        }

        /// <summary>Texture coordinates of a cell's center, with v up from the texture's bottom row.</summary>
        public static void CellCenter(StandColor color, out double u, out double v)
        {
            int index = (int)color;
            int column = index % Columns, row = index / Columns;
            u = (column + 0.5) / Columns;
            v = (row + 0.5) / Columns;
        }
    }

    /// <summary>
    /// A small mesh with flat or smooth normals and one palette color per vertex.
    /// Triangles face along their outward normal in Unity's winding (clockwise
    /// seen from the front: the front normal is <c>(b - a) × (c - a)</c>).
    /// </summary>
    public sealed class StandMesh
    {
        public readonly List<Vec3> Positions = new List<Vec3>();
        public readonly List<Vec3> Normals = new List<Vec3>();
        public readonly List<StandColor> Colors = new List<StandColor>();
        public readonly List<int> Triangles = new List<int>();

        public int TriangleCount => Triangles.Count / 3;

        public void Bounds(out Vec3 min, out Vec3 max)
        {
            double x0 = double.PositiveInfinity, y0 = x0, z0 = x0, x1 = double.NegativeInfinity, y1 = x1, z1 = x1;
            foreach (Vec3 p in Positions)
            {
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
            }
            min = new Vec3(x0, y0, z0);
            max = new Vec3(x1, y1, z1);
        }

        private int Vertex(Vec3 p, Vec3 n, StandColor c)
        {
            Positions.Add(p);
            Normals.Add(n);
            Colors.Add(c);
            return Positions.Count - 1;
        }

        /// <summary>A triangle, wound so that it faces <paramref name="outward"/>.</summary>
        private void Triangle(int a, int b, int c, Vec3 outward)
        {
            Vec3 front = (Positions[b] - Positions[a]).Cross(Positions[c] - Positions[a]);
            if (front.Dot(outward) >= 0)
            {
                Triangles.Add(a); Triangles.Add(b); Triangles.Add(c);
            }
            else
            {
                Triangles.Add(a); Triangles.Add(c); Triangles.Add(b);
            }
        }

        /// <summary>A flat quad (corners in order around it) facing <paramref name="normal"/>.</summary>
        public void Quad(Vec3 a, Vec3 b, Vec3 c, Vec3 d, Vec3 normal, StandColor color)
        {
            int i0 = Vertex(a, normal, color), i1 = Vertex(b, normal, color), i2 = Vertex(c, normal, color), i3 = Vertex(d, normal, color);
            Triangle(i0, i1, i2, normal);
            Triangle(i0, i2, i3, normal);
        }

        /// <summary>A box with half extents <paramref name="half"/> along the orthonormal axes <paramref name="ax"/>, <paramref name="ay"/>, <paramref name="az"/>.</summary>
        public void Box(Vec3 center, Vec3 ax, Vec3 ay, Vec3 az, Vec3 half, StandColor color)
        {
            Vec3 x = ax * half.X, y = ay * half.Y, z = az * half.Z;
            Vec3 c = center;
            Quad(c + x - y - z, c + x + y - z, c + x + y + z, c + x - y + z, ax, color);
            Quad(c - x - y - z, c - x - y + z, c - x + y + z, c - x + y - z, -ax, color);
            Quad(c - x + y - z, c - x + y + z, c + x + y + z, c + x + y - z, ay, color);
            Quad(c - x - y - z, c + x - y - z, c + x - y + z, c - x - y + z, -ay, color);
            Quad(c - x - y + z, c + x - y + z, c + x + y + z, c - x + y + z, az, color);
            Quad(c - x - y - z, c - x + y - z, c + x + y - z, c + x - y - z, -az, color);
        }

        /// <summary>An axis-aligned box from <paramref name="min"/> to <paramref name="max"/>.</summary>
        public void Box(Vec3 min, Vec3 max, StandColor color)
        {
            Box((min + max) * 0.5, new Vec3(1, 0, 0), Vec3.Up, new Vec3(0, 0, 1), (max - min) * 0.5, color);
        }

        /// <summary>A bar of rectangular section from <paramref name="a"/> to <paramref name="b"/>, its width along <paramref name="across"/>.</summary>
        public void Bar(Vec3 a, Vec3 b, Vec3 across, double width, double thickness, StandColor color, double extend = 0)
        {
            Vec3 axis = (b - a).Normalized;
            Vec3 w = (across - axis * across.Dot(axis)).Normalized;
            Vec3 t = axis.Cross(w).Normalized;
            double length = (b - a).Length + 2 * extend;
            Box((a + b) * 0.5, w, t, axis, new Vec3(width / 2, thickness / 2, length / 2), color);
        }

        /// <summary>
        /// A prism of <paramref name="sides"/> sides from <paramref name="a"/> to <paramref name="b"/>
        /// with smooth side normals; caps colored <paramref name="capColor"/> where asked for.
        /// </summary>
        public void Cylinder(Vec3 a, Vec3 b, double radius, int sides, StandColor color, bool capA = true, bool capB = true,
            StandColor? capColor = null, Vec3? reference = null)
        {
            Vec3 axis = (b - a).Normalized;
            Vec3 r0 = reference ?? (Math.Abs(axis.Y) < 0.9 ? Vec3.Up : new Vec3(1, 0, 0));
            Vec3 u = (r0 - axis * r0.Dot(axis)).Normalized;
            Vec3 v = axis.Cross(u).Normalized;
            var ringA = new int[sides];
            var ringB = new int[sides];
            for (int i = 0; i < sides; i++)
            {
                double angle = 2 * Math.PI * (i + 0.5) / sides;
                Vec3 n = u * Math.Cos(angle) + v * Math.Sin(angle);
                ringA[i] = Vertex(a + n * radius, n, color);
                ringB[i] = Vertex(b + n * radius, n, color);
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                double mid = 2 * Math.PI * (i + 1) / sides;
                Vec3 outward = u * Math.Cos(mid) + v * Math.Sin(mid);
                Triangle(ringA[i], ringB[i], ringB[j], outward);
                Triangle(ringA[i], ringB[j], ringA[j], outward);
            }
            StandColor cap = capColor ?? color;
            if (capA) Cap(a, -axis, u, v, radius, sides, cap);
            if (capB) Cap(b, axis, u, v, radius, sides, cap);
        }

        private void Cap(Vec3 center, Vec3 normal, Vec3 u, Vec3 v, double radius, int sides, StandColor color)
        {
            var ring = new int[sides];
            for (int i = 0; i < sides; i++)
            {
                double angle = 2 * Math.PI * (i + 0.5) / sides;
                ring[i] = Vertex(center + (u * Math.Cos(angle) + v * Math.Sin(angle)) * radius, normal, color);
            }
            for (int i = 1; i + 1 < sides; i++) Triangle(ring[0], ring[i], ring[i + 1], normal);
        }

        /// <summary>
        /// A disc target: its faces (normal ±<paramref name="normal"/>) in
        /// <paramref name="face"/>, its rim in <paramref name="rim"/>.
        /// </summary>
        public void Disc(Vec3 center, Vec3 normal, double radius, double thickness, int sides, StandColor face, StandColor rim)
        {
            Vec3 n = normal.Normalized * (thickness / 2);
            Cylinder(center - n, center + n, radius, sides, rim, true, true, face, Vec3.Up);
        }

        /// <summary>A square frustum with horizontal ends, from half width <paramref name="h0"/> at <paramref name="y0"/> to <paramref name="h1"/> at <paramref name="y1"/>.</summary>
        public void Frustum(Vec3 center, double y0, double h0, double y1, double h1, StandColor color)
        {
            var corners = new[] { new Vec3(1, 0, 1), new Vec3(1, 0, -1), new Vec3(-1, 0, -1), new Vec3(-1, 0, 1) };
            for (int i = 0; i < 4; i++)
            {
                Vec3 c0 = corners[i], c1 = corners[(i + 1) % 4];
                Vec3 a = center + new Vec3(c0.X * h0, y0, c0.Z * h0), b = center + new Vec3(c1.X * h0, y0, c1.Z * h0);
                Vec3 c = center + new Vec3(c1.X * h1, y1, c1.Z * h1), d = center + new Vec3(c0.X * h1, y1, c0.Z * h1);
                Vec3 side = (c0 + c1) * 0.5;
                Vec3 normal = (new Vec3(side.X * (y1 - y0), h0 - h1, side.Z * (y1 - y0))).Normalized;
                Quad(a, b, c, d, normal, color);
            }
            Quad(center + new Vec3(h1, y1, h1), center + new Vec3(h1, y1, -h1), center + new Vec3(-h1, y1, -h1), center + new Vec3(-h1, y1, h1), Vec3.Up, color);
        }
    }

    /// <summary>A plan box of a stand part in the junction frame: <c>U</c> across from the track toward the stand, <c>A</c> along from the joint.</summary>
    public struct StandFootprintPart
    {
        public string Name;
        public double U0, U1, A0, A1;
        /// <summary>Above 0.8 m over rail top somewhere (the crank, lever or target of a high stand).</summary>
        public bool Tall;
    }

    /// <summary>
    /// The geometry of one stand kind. Coordinates are in the stand frame: the
    /// origin on the spindle axis at rail-top height, x outward from the track,
    /// y up, z along the track toward the frog. Every static mesh is symmetric in
    /// z, so one mesh serves stands on either side of the track; the lever, the
    /// rod and the head-block ties are placed by <see cref="SwitchStandPoses"/>.
    /// </summary>
    public sealed class SwitchStandModel
    {
        /// <summary>Head-block ties (tie centers from the joint, as on the stock junction): the stand sits between them.</summary>
        public const double HeadBlockTie0 = 1.125, HeadBlockTie1 = 1.875;
        /// <summary>The stand's spindle, in the crib between the head-block ties.</summary>
        public const double StandAlong = 1.5;
        /// <summary>The head rod, where the stock junction's head rod (<c>bar</c>) meets the switch points, 1.632 m from their tips.</summary>
        public const double RodAlong = 1.632;
        /// <summary>Lateral travel of the head rod each way from mid throw (the stock bar moves 0.099 m in all).</summary>
        public const double RodHalfThrow = 0.049;
        public const double RailTop = 0.0;
        /// <summary>Tie tops below rail top (stock junction).</summary>
        public const double TieTop = -0.147;
        public const double TieWidth = 0.324, TieDepth = 0.223;
        /// <summary>The stock junction's long tie under its stand ends 2.87 to 2.89 m from the track; the extension of the other head-block tie matches it.</summary>
        public const double StockHeadBlockTieEnd = 2.88;
        /// <summary>Where the stock junction's other ties end (from the track centerline); an extension starts inside it.</summary>
        public const double StockTieEnd = 1.18;
        /// <summary>A procedural turnout's head-block ties reach this far past the spindle.</summary>
        public const double TieOverhang = 0.32;
        /// <summary>Throw time, as Derail Valley's stand animation (a 2 s clip played at speed 2) and the turnout's switch points.</summary>
        public const double ThrowSeconds = 1.0;
        /// <summary>The connecting rod starts here, from the track centerline, outside the stock rail's foot.</summary>
        private const double ConnectingRodStart = 0.80;
        private double ConnectingRodInner => ConnectingRodStart - Across;

        public SwitchStandKind Kind;
        /// <summary>The spindle's distance from the track centerline (the joint tangent line).</summary>
        public double Across;
        /// <summary>Everything that does not move: base plate, bolts, crank housing, harp, keepers.</summary>
        public readonly StandMesh Base = new StandMesh();
        /// <summary>Turns about the y axis with the throw: spindle, targets, lamp.</summary>
        public readonly StandMesh Spindle = new StandMesh();
        /// <summary>The hand lever in its own frame: pivot at the origin, the arm along +z, its top along +y.</summary>
        public readonly StandMesh Lever = new StandMesh();
        /// <summary>The lever's pivot in the stand frame.</summary>
        public Vec3 LeverPivot;
        public double LeverLength;
        /// <summary>The head rod and connecting rod at mid throw, in the stand frame with z relative to the rod's own line.</summary>
        public readonly StandMesh Rod = new StandMesh();
        /// <summary>Interaction volume around the stand (Derail Valley's <c>SwitchTrigger</c> capsule), along y in the stand frame.</summary>
        public double TriggerBottom, TriggerTop, TriggerRadius;
        /// <summary>Highest point above rail top.</summary>
        public double Height;
        /// <summary>The spindle (targets and lamp) is kept for distant views; the rest is drawn near.</summary>
        public double LodSize;

        /// <summary>Poses sampled over a throw for the lever's sweep.</summary>
        public const int SweepSteps = 90;

        public int Triangles => Base.TriangleCount + Spindle.TriangleCount + Lever.TriangleCount + Rod.TriangleCount;

        public static SwitchStandModel Create(SwitchStandKind kind)
        {
            switch (kind)
            {
                case SwitchStandKind.HighStand: return HighStand();
                case SwitchStandKind.GroundThrow: return GroundThrow();
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static readonly Vec3 X = new Vec3(1, 0, 0), Y = Vec3.Up, Z = new Vec3(0, 0, 1);

        /// <summary>
        /// The harp stand, for main-line and passing-siding switches. The spindle
        /// stands 2.05 m from the track, so its 0.40 m targets keep 1.85 m from
        /// the track centerline, clear of passing car bodies (1.6 m). The hand
        /// lever, hinged on the spindle at the harp's top, turns with it through
        /// 90°: along the track toward the switch points when normal, square to
        /// the track and away from it when reversed. The target and lamp show
        /// green along the track when normal and red when reversed.
        /// </summary>
        private static SwitchStandModel HighStand()
        {
            var m = new SwitchStandModel { Kind = SwitchStandKind.HighStand, Across = 2.05, LeverLength = 0.58 };
            double plate0 = TieTop, plate1 = TieTop + 0.035;
            // Base plate across both head-block ties, with four bolts into them.
            m.Base.Box(new Vec3(-0.16, plate0, -0.48), new Vec3(0.16, plate1, 0.48), StandColor.Iron);
            foreach (double x in new[] { -0.11, 0.11 })
                foreach (double z in new[] { -0.40, 0.40 })
                    m.Base.Box(new Vec3(x - 0.022, plate1, z - 0.022), new Vec3(x + 0.022, plate1 + 0.02, z + 0.022), StandColor.Steel);
            // Crank housing on the plate.
            m.Base.Box(new Vec3(-0.09, plate1, -0.10), new Vec3(0.09, 0.03, 0.10), StandColor.Iron);
            // The harp: two flat bars rising from the plate's ends and bowing in to the spindle bearing.
            var harp = new[] { new Vec3(0, plate1, 0.42), new Vec3(0, 0.20, 0.40), new Vec3(0, 0.45, 0.33), new Vec3(0, 0.62, 0.22), new Vec3(0, 0.72, 0.09), new Vec3(0, 0.76, 0.045) };
            foreach (double sign in new[] { -1.0, 1.0 })
            {
                for (int i = 0; i + 1 < harp.Length; i++)
                {
                    Vec3 a = new Vec3(harp[i].X, harp[i].Y, harp[i].Z * sign), b = new Vec3(harp[i + 1].X, harp[i + 1].Y, harp[i + 1].Z * sign);
                    m.Base.Bar(a, b, X, 0.055, 0.022, StandColor.Iron, 0.008);
                }
            }
            // Spindle bearing at the harp's top.
            m.Base.Cylinder(new Vec3(0, 0.74, 0), new Vec3(0, 0.80, 0), 0.06, 8, StandColor.Iron);
            // Spindle with the targets and the lamp.
            m.Spindle.Cylinder(new Vec3(0, 0.03, 0), new Vec3(0, 2.37, 0), 0.026, 8, StandColor.Black);
            double targetY = 2.05, targetRadius = 0.20;
            m.Spindle.Disc(new Vec3(0, targetY, 0), Z, targetRadius, 0.012, 16, StandColor.Green, StandColor.Black);   // faces along the track: normal
            m.Spindle.Disc(new Vec3(0, targetY, 0), X, targetRadius, 0.012, 16, StandColor.Red, StandColor.Black);     // faces along the track when reversed
            // Switch lamp: body, roof, chimney; green lenses along the track (normal), red ones across.
            double lamp0 = 2.37, lamp1 = 2.59, half = 0.085;
            m.Spindle.Box(new Vec3(-half, lamp0, -half), new Vec3(half, lamp1, half), StandColor.Black);
            m.Spindle.Frustum(Vec3.Zero, lamp1, half + 0.01, lamp1 + 0.06, 0.035, StandColor.Black);
            m.Spindle.Cylinder(new Vec3(0, lamp1 + 0.06, 0), new Vec3(0, lamp1 + 0.13, 0), 0.022, 8, StandColor.Black, false, true);
            double lensY = (lamp0 + lamp1) / 2, lensRadius = 0.05;
            m.Spindle.Cylinder(new Vec3(0, lensY, half - 0.002), new Vec3(0, lensY, half + 0.012), lensRadius, 12, StandColor.Black, false, true, StandColor.GreenLens, Y);
            m.Spindle.Cylinder(new Vec3(0, lensY, -half + 0.002), new Vec3(0, lensY, -half - 0.012), lensRadius, 12, StandColor.Black, false, true, StandColor.GreenLens, Y);
            m.Spindle.Cylinder(new Vec3(half - 0.002, lensY, 0), new Vec3(half + 0.012, lensY, 0), lensRadius, 12, StandColor.Black, false, true, StandColor.RedLens, Y);
            m.Spindle.Cylinder(new Vec3(-half + 0.002, lensY, 0), new Vec3(-half - 0.012, lensY, 0), lensRadius, 12, StandColor.Black, false, true, StandColor.RedLens, Y);
            m.Height = lamp1 + 0.13;
            // Hand lever: a hinge on the spindle, the flat bar, and a grip at its end.
            m.LeverPivot = new Vec3(0, 0.82, 0);
            m.Lever.Box(new Vec3(-0.035, -0.03, -0.035), new Vec3(0.035, 0.03, 0.06), StandColor.Iron);
            m.Lever.Box(new Vec3(-0.012, -0.022, 0.04), new Vec3(0.012, 0.022, m.LeverLength - 0.05), StandColor.Iron);
            m.Lever.Box(new Vec3(-0.018, -0.03, m.LeverLength - 0.06), new Vec3(0.018, 0.03, m.LeverLength), StandColor.Rust);
            AddRod(m);
            m.TriggerBottom = -0.25;
            m.TriggerTop = m.Height + 0.15;
            m.TriggerRadius = 0.50;
            m.LodSize = m.Height - TieTop;
            return m;
        }

        /// <summary>
        /// The ground throw, for yard and industry switches: a low housing on the
        /// head-block ties 1.90 m from the track, a 0.58 m lever lying along the
        /// track that is swung over end to end in the plane along it (toward the
        /// switch points when normal), and a small red and green target 0.4 to
        /// 0.66 m above rail top that turns 90°. Nothing rises above 0.8 m.
        /// </summary>
        private static SwitchStandModel GroundThrow()
        {
            var m = new SwitchStandModel { Kind = SwitchStandKind.GroundThrow, Across = 1.90, LeverLength = 0.58 };
            double plate0 = TieTop, plate1 = TieTop + 0.03;
            m.Base.Box(new Vec3(-0.13, plate0, -0.58), new Vec3(0.13, plate1, 0.58), StandColor.Iron);
            foreach (double x in new[] { -0.09, 0.09 })
                foreach (double z in new[] { -0.40, 0.40 })
                    m.Base.Box(new Vec3(x - 0.02, plate1, z - 0.02), new Vec3(x + 0.02, plate1 + 0.018, z + 0.02), StandColor.Steel);
            // Housing with a lid, and the boss of the lever shaft on its outer side.
            m.Base.Box(new Vec3(-0.10, plate1, -0.13), new Vec3(0.10, 0.03, 0.13), StandColor.Iron);
            m.Base.Box(new Vec3(-0.085, 0.03, -0.11), new Vec3(0.085, 0.06, 0.11), StandColor.Iron);
            m.Base.Cylinder(new Vec3(0.10, 0.0, 0), new Vec3(0.15, 0.0, 0), 0.045, 8, StandColor.Iron, false, true, null, Y);
            // Keepers at both ends: a pad the lever rests on between two cheeks.
            foreach (double sign in new[] { -1.0, 1.0 })
            {
                double z = sign * 0.50;
                m.Base.Box(new Vec3(0.135, plate1, z - 0.04), new Vec3(0.215, -0.097, z + 0.04), StandColor.Iron);
                m.Base.Box(new Vec3(0.135, -0.097, z - 0.03), new Vec3(0.152, -0.05, z + 0.03), StandColor.Iron);
                m.Base.Box(new Vec3(0.198, -0.097, z - 0.03), new Vec3(0.215, -0.05, z + 0.03), StandColor.Iron);
            }
            // Spindle and target.
            m.Spindle.Cylinder(new Vec3(0, 0.06, 0), new Vec3(0, 0.70, 0), 0.016, 8, StandColor.Black);
            double targetY = 0.53, targetRadius = 0.13;
            m.Spindle.Disc(new Vec3(0, targetY, 0), Z, targetRadius, 0.01, 12, StandColor.Green, StandColor.Black);
            m.Spindle.Disc(new Vec3(0, targetY, 0), X, targetRadius, 0.01, 12, StandColor.Red, StandColor.Black);
            m.Spindle.Cylinder(new Vec3(0, 0.70, 0), new Vec3(0, 0.72, 0), 0.025, 8, StandColor.Black);
            m.Height = 0.72;
            // Lever: hub on the shaft, arm, and grip.
            m.LeverPivot = new Vec3(0.175, 0.0, 0);
            m.Lever.Box(new Vec3(-0.025, -0.05, -0.05), new Vec3(0.025, 0.05, 0.05), StandColor.Iron);
            m.Lever.Box(new Vec3(-0.012, -0.02, 0.04), new Vec3(0.012, 0.02, m.LeverLength - 0.06), StandColor.Iron);
            m.Lever.Box(new Vec3(-0.018, -0.028, m.LeverLength - 0.07), new Vec3(0.018, 0.028, m.LeverLength), StandColor.Rust);
            AddRod(m);
            m.TriggerBottom = -0.35;
            m.TriggerTop = 1.35;
            m.TriggerRadius = 0.55;
            m.LodSize = 1.2;
            return m;
        }

        /// <summary>
        /// The head rod between the switch points and the connecting rod to the
        /// stand's crank, in the crib below the rail base (as the stock bar), at
        /// mid throw. x is in the stand frame; z = 0 is the rod's own line.
        /// </summary>
        private static void AddRod(SwitchStandModel m)
        {
            double y0 = -0.195, y1 = -0.162;
            double far = -(m.Across + 0.86), inner = m.ConnectingRodInner;
            m.Rod.Box(new Vec3(far, y0, -0.035), new Vec3(inner, y1, 0.035), StandColor.Rust);
            // Clips up to the switch points' webs, 0.665 m each side of the track.
            foreach (double u in new[] { -0.665, 0.665 })
            {
                double x = u - m.Across;
                m.Rod.Box(new Vec3(x - 0.02, y1, -0.03), new Vec3(x + 0.02, -0.10, 0.03), StandColor.Rust);
            }
            m.Rod.Box(new Vec3(inner - 0.02, -0.188, -0.016), new Vec3(-0.06, -0.156, 0.016), StandColor.Rust);
        }

        /// <summary>
        /// The parts' plan boxes in the junction frame, over the whole throw
        /// (<see cref="SwitchStandPoses"/>): the source of the clearance footprint
        /// for placement tools. <paramref name="tieEnd"/>
        /// is where the head-block ties end (a procedural turnout's or the stock junction's).
        /// </summary>
        public List<StandFootprintPart> Footprint(double tieEnd)
        {
            var parts = new List<StandFootprintPart>();
            double a = StandAlong, u = Across;
            Base.Bounds(out Vec3 bmin, out Vec3 bmax);
            parts.Add(new StandFootprintPart { Name = "base", U0 = u + bmin.X, U1 = u + bmax.X, A0 = a + bmin.Z, A1 = a + bmax.Z, Tall = bmax.Y > 0.8 });
            foreach (double tie in new[] { HeadBlockTie0, HeadBlockTie1 })
                parts.Add(new StandFootprintPart { Name = "tie", U0 = 1.232, U1 = tieEnd, A0 = tie - TieWidth / 2, A1 = tie + TieWidth / 2 });
            Rod.Bounds(out Vec3 rmin, out Vec3 rmax);
            parts.Add(new StandFootprintPart
            {
                // The connecting rod outside the stock rail; the head rod lies within the switch's own track.
                Name = "rod", U0 = u + ConnectingRodInner - RodHalfThrow, U1 = u + rmax.X + RodHalfThrow,
                A0 = RodAlong + rmin.Z, A1 = RodAlong + rmax.Z,
            });
            SwitchStandPoses.LeverSweep(this, SweepSteps, out double lu0, out double lu1, out double la0, out double la1, out double ly1);
            double pad = 0.005; // between the sampled poses
            parts.Add(new StandFootprintPart { Name = "lever", U0 = u + lu0 - pad, U1 = u + lu1 + pad, A0 = a + la0 - pad, A1 = a + la1 + pad, Tall = ly1 > 0.8 });
            Spindle.Bounds(out Vec3 smin, out Vec3 smax);
            double reach = 0;
            foreach (Vec3 p in Spindle.Positions) reach = Math.Max(reach, Math.Sqrt(p.X * p.X + p.Z * p.Z));
            parts.Add(new StandFootprintPart { Name = "target", U0 = u - reach, U1 = u + reach, A0 = a - reach, A1 = a + reach, Tall = smax.Y > 0.8 });
            return parts;
        }
    }

    /// <summary>A position and two axes (forward and up) in the stand frame.</summary>
    public struct StandPose
    {
        public Vec3 Position, Forward, Up;
    }

    /// <summary>
    /// The moving parts at a point of the throw, in the stand frame of a stand on
    /// the right of the track (x outward, z toward the frog). For a stand on the
    /// left, mirror z (<see cref="Mirror"/>): its frame is turned 180° so that x
    /// still points away from the track.
    /// </summary>
    public static class SwitchStandPoses
    {
        /// <summary>The harp lever is lifted out of its keeper by this much at mid throw.</summary>
        public const double LeverLiftDegrees = 22;
        /// <summary>The ground throw's lever rests this far below horizontal at either end.</summary>
        public const double GroundLeverRestDegrees = 8;

        /// <summary>Eased throw progress, as the turnout's switch points (smoothstep).</summary>
        public static double Ease(double t)
        {
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// Degrees the spindle (targets, lamp, and the high stand's lever) has
        /// turned about +y from normal, in Unity's sense (+90 takes +z to +x):
        /// -90 when reversed, as the high stand's lever turns from -z to +x.
        /// </summary>
        public static double SpindleYaw(double reverse) => -90.0 * reverse;

        /// <summary>The lever at <paramref name="reverse"/> (0 normal, 1 reversed): its pivot, arm direction and top.</summary>
        public static StandPose Lever(SwitchStandModel model, double reverse)
        {
            if (model.Kind == SwitchStandKind.HighStand)
            {
                // Turns with the spindle from along the track (toward the points, -z) to square away from it (+x), lifted at mid throw.
                double yaw = reverse * Math.PI / 2;
                double lift = LeverLiftDegrees * Math.PI / 180 * Math.Sin(Math.PI * reverse);
                var flat = new Vec3(Math.Sin(yaw), 0, -Math.Cos(yaw));
                Vec3 forward = flat * Math.Cos(lift) + Vec3.Up * Math.Sin(lift);
                Vec3 up = Vec3.Up * Math.Cos(lift) - flat * Math.Sin(lift);
                return new StandPose { Position = model.LeverPivot, Forward = forward, Up = up };
            }
            // Swung over in the plane along the track, from toward the points (-z) through upright to toward the frog (+z).
            double rest = GroundLeverRestDegrees * Math.PI / 180;
            double beta = -rest + reverse * (Math.PI + 2 * rest);
            var arm = new Vec3(0, Math.Sin(beta), -Math.Cos(beta));
            var top = new Vec3(0, Math.Cos(beta), Math.Sin(beta));
            return new StandPose { Position = model.LeverPivot, Forward = arm, Up = top };
        }

        /// <summary>
        /// The rod's offset along x (outward) for a selected route lying
        /// <paramref name="routeSide"/> (-1 the leftmost, +1 the rightmost route,
        /// seen along the track from the joint). Lined for the left route, both
        /// points shift right: the right point closes against its stock rail.
        /// </summary>
        public static double RodShift(double routeSide, bool standOnRight)
        {
            double right = -routeSide * SwitchStandModel.RodHalfThrow;
            return standOnRight ? right : -right;
        }

        /// <summary>A stand-frame vector of a right-hand stand, for a stand on <paramref name="left"/>.</summary>
        public static Vec3 Mirror(Vec3 v, bool left) => left ? new Vec3(v.X, v.Y, -v.Z) : v;

        /// <summary>Plan and height extent of the lever over the whole throw, sampled at <paramref name="steps"/> points, in the stand frame.</summary>
        public static void LeverSweep(SwitchStandModel model, int steps, out double u0, out double u1, out double a0, out double a1, out double top)
        {
            u0 = a0 = double.PositiveInfinity;
            u1 = a1 = top = double.NegativeInfinity;
            model.Lever.Bounds(out Vec3 min, out Vec3 max);
            for (int i = 0; i <= steps; i++)
            {
                StandPose pose = Lever(model, i / (double)steps);
                Vec3 side = pose.Up.Cross(pose.Forward).Normalized;
                foreach (double x in new[] { min.X, max.X })
                    foreach (double y in new[] { min.Y, max.Y })
                        foreach (double z in new[] { min.Z, max.Z })
                        {
                            Vec3 p = pose.Position + side * x + pose.Up * y + pose.Forward * z;
                            u0 = Math.Min(u0, p.X); u1 = Math.Max(u1, p.X);
                            a0 = Math.Min(a0, p.Z); a1 = Math.Max(a1, p.Z);
                            top = Math.Max(top, p.Y);
                        }
            }
        }

        /// <summary>
        /// The box around the lever's whole throw and the stand's body, in the
        /// stand frame of a right-hand stand: where Derail Valley's lever button
        /// (the stand's direct interaction) takes clicks and touches.
        /// </summary>
        public static void ButtonBox(SwitchStandModel model, out Vec3 center, out Vec3 size)
        {
            LeverSweep(model, SwitchStandModel.SweepSteps, out double u0, out double u1, out double a0, out double a1, out double top);
            double margin = 0.06;
            double y0 = model.Kind == SwitchStandKind.HighStand ? model.LeverPivot.Y - 0.25 : SwitchStandModel.TieTop;
            double x0 = Math.Min(u0, -0.12) - margin, x1 = u1 + margin;
            double z0 = a0 - margin, z1 = a1 + margin;
            double y1 = top + margin;
            center = new Vec3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
            size = new Vec3(x1 - x0, y1 - y0, z1 - z0);
        }
    }
}
