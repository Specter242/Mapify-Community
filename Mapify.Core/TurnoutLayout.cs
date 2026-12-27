using System;
using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>
    /// A double-precision vector in Unity's axes (x east, y up, z north). Cross
    /// products use the usual component formula, so <c>up.Cross(forward)</c> is
    /// Unity's right-hand side of a track, as in <c>Quaternion.LookRotation</c>.
    /// </summary>
    public readonly struct Vec3
    {
        public readonly double X, Y, Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 Up = new Vec3(0, 1, 0);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, double s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator *(double s, Vec3 a) => new Vec3(a.X * s, a.Y * s, a.Z * s);

        public double Dot(Vec3 o) => X * o.X + Y * o.Y + Z * o.Z;
        public Vec3 Cross(Vec3 o) => new Vec3(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

        public Vec3 Normalized
        {
            get
            {
                double l = Length;
                return l > 1e-12 ? new Vec3(X / l, Y / l, Z / l) : Zero;
            }
        }

        public static Vec3 Lerp(Vec3 a, Vec3 b, double t) => a + (b - a) * t;

        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
    }

    /// <summary>Position and orthonormal axes of a route at one arc length.</summary>
    public struct RouteFrame
    {
        public Vec3 Position, Forward, Up, Right;
    }

    /// <summary>
    /// One route of a turnout, from the joint outward: stations in travel order
    /// with their up vectors (which may carry the track's roll). Arc length is
    /// the cumulative distance between stations.
    /// </summary>
    public sealed class TurnoutRoute
    {
        private readonly Vec3[] positions;
        private readonly Vec3[] forwards;
        private readonly Vec3[] ups;
        private readonly double[] arc;

        /// <param name="positions">Stations in travel order.</param>
        /// <param name="ups">Up vector at each station.</param>
        /// <param name="forwards">Optional exact tangents in travel order; estimated from the stations if null.</param>
        public TurnoutRoute(IList<Vec3> positions, IList<Vec3> ups, IList<Vec3> forwards = null)
        {
            if (positions == null || ups == null || positions.Count < 2 || ups.Count != positions.Count)
                throw new ArgumentException("A route needs at least two stations with one up vector each");
            if (forwards != null && forwards.Count != positions.Count)
                throw new ArgumentException("A route needs one forward vector per station");
            int n = positions.Count;
            this.positions = new Vec3[n];
            this.forwards = new Vec3[n];
            this.ups = new Vec3[n];
            arc = new double[n];
            for (int i = 0; i < n; i++)
            {
                this.positions[i] = positions[i];
                if (i > 0) arc[i] = arc[i - 1] + (positions[i] - positions[i - 1]).Length;
            }
            for (int i = 0; i < n; i++)
            {
                Vec3 f = forwards != null && forwards[i].Length > 1e-9
                    ? forwards[i].Normalized
                    : (this.positions[Math.Min(i + 1, n - 1)] - this.positions[Math.Max(i - 1, 0)]).Normalized;
                this.forwards[i] = f;
                Vec3 u = ups[i] - f * ups[i].Dot(f);
                this.ups[i] = u.Length > 1e-9 ? u.Normalized : Vec3.Up;
            }
        }

        public int Count => positions.Length;
        public double Length => arc[arc.Length - 1];
        public double StationS(int index) => arc[index];

        /// <summary>The first station at or beyond <paramref name="s"/> (the last station if none).</summary>
        public int FirstStationAtOrAfter(double s)
        {
            int lo = 0, hi = arc.Length - 1;
            if (s <= arc[0]) return 0;
            if (s > arc[hi]) return hi;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (arc[mid] >= s) hi = mid; else lo = mid;
            }
            return arc[lo] >= s ? lo : hi;
        }

        /// <summary>The frame at arc length <paramref name="s"/>, extrapolated along the end tangents outside the route.</summary>
        public RouteFrame At(double s)
        {
            int n = arc.Length;
            Vec3 p, f, u;
            if (s <= 0)
            {
                f = forwards[0];
                p = positions[0] + f * s;
                u = ups[0];
            }
            else if (s >= arc[n - 1])
            {
                f = forwards[n - 1];
                p = positions[n - 1] + f * (s - arc[n - 1]);
                u = ups[n - 1];
            }
            else
            {
                int i = Math.Max(0, FirstStationAtOrAfter(s) - 1);
                double span = arc[i + 1] - arc[i];
                double t = span > 1e-12 ? (s - arc[i]) / span : 0;
                p = Vec3.Lerp(positions[i], positions[i + 1], t);
                f = Vec3.Lerp(forwards[i], forwards[i + 1], t).Normalized;
                u = Vec3.Lerp(ups[i], ups[i + 1], t);
            }
            Vec3 right = u.Cross(f).Normalized;
            if (right.Length < 0.5) right = Vec3.Up.Cross(f).Normalized;
            return new RouteFrame { Position = p, Forward = f, Right = right, Up = f.Cross(right).Normalized };
        }
    }

    /// <summary>
    /// Dimensions of a procedural turnout. Rail and tie values match the stock
    /// Derail Valley junction: 1.435 m gauge, a
    /// 70.2 mm rail head, 0.106 m point throw, 0.324 × 0.223 m ties every
    /// 0.75 m with their tops 0.147 m below rail top.
    /// </summary>
    public sealed class TurnoutSpec
    {
        public double Gauge = 1.435;
        /// <summary>Distance from the rail's center line to the running edge of its head.</summary>
        public double HeadHalfWidth = 0.0351;
        public double FrogFlangeway = 0.048;
        public double GuardFlangeway = 0.048;
        /// <summary>Width of the frog's V where its point starts.</summary>
        public double FrogPointWidth = 0.012;
        /// <summary>Width of the V where the wing rails start to flare.</summary>
        public double WingEndWidth = 0.10;
        public double WingFlareLength = 0.8;
        public double WingFlareOffset = 0.08;
        public double GuardBeforeThroat = 1.5;
        public double GuardAfterPoint = 1.5;
        public double GuardFlareLength = 0.5;
        public double GuardFlareOffset = 0.05;
        /// <summary>Arc length of the switch point tips from the joint.</summary>
        public double PointTip = 0.0;
        /// <summary>Lateral travel of a switch point tip, as on the stock junction.</summary>
        public double PointThrow = 0.106;
        /// <summary>Smallest head width of a planed switch point, as a fraction of the full head.</summary>
        public double PointMinScale = 0.08;
        /// <summary>How much lower than the stock rail a switch point's tip is.</summary>
        public double PointDrop = 0.006;
        public double TieFirst = 0.375;
        public double TieSpacing = 0.75;
        public double TieWidth = 0.324;
        public double TieDepth = 0.223;
        /// <summary>Depth of a tie's top below rail top.</summary>
        public double TieTop = 0.147;
        /// <summary>Tie length beyond the center of the outermost rail.</summary>
        public double TieOverhang = 0.479;
        public double TieJitter = 0.03;
        /// <summary>Tie length beyond a switch stand's base.</summary>
        public double StandTieOverhang = 0.32;
        /// <summary>
        /// Ties whose centers lie this close along the track to the stand are its
        /// head-block ties and reach under it: the one tie under Derail Valley's
        /// stand (1.875 m), both ties flanking an American stand set in the crib
        /// between them (1.125 and 1.875 m for a stand at 1.5 m).
        /// </summary>
        public double StandTieReach = 0.5;
        /// <summary>Track kept between the end of the frog and guard rails and the generated rails.</summary>
        public double ZoneMargin = 0.5;
        /// <summary>Station spacing along rails, as in the game's point sets.</summary>
        public double Step = 0.5;
        /// <summary>Station spacing where a rail narrows (planed points, the frog's V) or bends (wing and guard rails).</summary>
        public double FineStep = 0.125;
        /// <summary>Spacing of the separation samples between the routes.</summary>
        public double MatchStep = 0.1;
        /// <summary>The separation samples stop once the routes are this much farther apart than the gauge.</summary>
        public double MatchBeyondGauge = 0.8;
        /// <summary>Stock rail anchors on the running side are left out where another rail comes this close.</summary>
        public double AnchorClearance = 0.3;

        public double RailOffset => Gauge / 2 + HeadHalfWidth;
        public double HeadWidth => 2 * HeadHalfWidth;
    }

    /// <summary>A cross-section of a rail: the center line at rail top, the up vector, the head width scale and a drop.</summary>
    public struct RailStation
    {
        public Vec3 Position;
        public Vec3 Up;
        /// <summary>Width of the rail as a fraction of a full rail, kept against the running edge.</summary>
        public double Scale;
        /// <summary>How far the rail top is below <see cref="Position"/>.</summary>
        public double Drop;
    }

    /// <summary>A rail swept through its stations.</summary>
    public sealed class RailPiece
    {
        public string Name;
        /// <summary>+1 if the running edge is on the rail's right (a left-hand rail), -1 if on its left.</summary>
        public int GaugeSide;
        public readonly List<RailStation> Stations = new List<RailStation>();
    }

    /// <summary>
    /// A switch point with its closure rail. It is laid closed against its stock
    /// rail and opens by turning <see cref="OpenAngle"/> degrees about
    /// <see cref="Axis"/> through <see cref="Pivot"/>, at the frog throat, like
    /// the stock junction's moving rails.
    /// </summary>
    public sealed class MovingRail
    {
        public RailPiece Rail;
        public Vec3 Pivot;
        public Vec3 Axis;
        /// <summary>Signed degrees about <see cref="Axis"/>, positive clockwise seen from above (Unity's convention).</summary>
        public double OpenAngle;
        /// <summary>Input route whose selection closes this point.</summary>
        public int ClosedForRoute;
    }

    /// <summary>A timber across both routes: its top center, axes, and its extent along <see cref="Right"/>.</summary>
    public struct TurnoutTie
    {
        public Vec3 Center;
        public Vec3 Forward, Up, Right;
        public double Start, End;
        public int Variant;
    }

    /// <summary>A rail fastening on a tie, on one side of a rail.</summary>
    public struct RailAnchor
    {
        public Vec3 Position;
        public Vec3 Forward, Up, Right;
        /// <summary>+1 on the rail's right side, -1 on its left.</summary>
        public int Side;
    }

    /// <summary>
    /// The planned parts of a two-way turnout. Route indices refer to the order
    /// the routes were passed to <see cref="TurnoutPlanner.Plan"/>.
    /// </summary>
    public sealed class TurnoutLayout
    {
        public bool Valid;
        public string Problem;
        public int LeftRoute, RightRoute;
        /// <summary>Arc length along the left route of the frog's theoretical point, where the running edges cross.</summary>
        public double FrogPoint;
        public double FrogAngleDegrees;
        public double FrogNumber;
        public double Throat;
        /// <summary>True if a route ended before the frog and guard rails were complete.</summary>
        public bool Truncated;
        /// <summary>Per input route: arc length where generated rails resume (a station of that route).</summary>
        public readonly double[] RailEnd = new double[2];
        /// <summary>Per input route: the station index at <see cref="RailEnd"/>.</summary>
        public readonly int[] RailEndStation = new int[2];
        /// <summary>Per input route: arc length up to which the turnout ties replace generated sleepers.</summary>
        public readonly double[] TieEnd = new double[2];
        public readonly List<RailPiece> StaticRails = new List<RailPiece>();
        public readonly MovingRail[] MovingRails = new MovingRail[2];
        public readonly List<TurnoutTie> Ties = new List<TurnoutTie>();
        public readonly List<RailAnchor> Anchors = new List<RailAnchor>();

        /// <summary>
        /// Openness of each moving rail (0 closed, 1 open) when <paramref name="route"/> is selected.
        /// </summary>
        public double Openness(int movingRail, int route) => MovingRails[movingRail].ClosedForRoute == route ? 0.0 : 1.0;
    }

    /// <summary>
    /// Plans a procedural turnout between two routes leaving one joint with a
    /// common tangent: stock rails along the outer rails, switch points with
    /// closure rails that turn about the frog throat, a frog with its point,
    /// wing rails and flangeways, guard rails opposite the frog, and timbers
    /// across both routes. It works from the routes' actual geometry (curved
    /// through routes, any frog angle, grades) and derives the frog position from
    /// where the routes are one gauge apart.
    /// </summary>
    public static class TurnoutPlanner
    {
        private const int MatchIterations = 32;

        public static TurnoutLayout Plan(TurnoutRoute a, TurnoutRoute b, TurnoutSpec spec, Vec3? stand = null)
        {
            if (a == null || b == null) throw new ArgumentNullException(a == null ? nameof(a) : nameof(b));
            spec = spec ?? new TurnoutSpec();
            var layout = new TurnoutLayout();

            double probe = Math.Min(8.0, Math.Min(a.Length, b.Length));
            if (probe < 2.0) return Fail(layout, "a route is shorter than 2 m");
            RouteFrame fa = a.At(probe);
            double side = (b.At(probe).Position - fa.Position).Dot(fa.Right);
            if (Math.Abs(side) < 0.01) return Fail(layout, $"the routes are {Math.Abs(side):0.###} m apart {probe:0.#} m from the joint");
            bool aLeft = side > 0;
            TurnoutRoute left = aLeft ? a : b, right = aLeft ? b : a;
            layout.LeftRoute = aLeft ? 0 : 1;
            layout.RightRoute = aLeft ? 1 : 0;

            var m = new Matcher(left, right);
            Grid grid = Grid.Build(m, spec.MatchStep, spec.Gauge + spec.MatchBeyondGauge);
            if (grid.Count < 3) return Fail(layout, "the routes overlap too little");

            double gauge = spec.Gauge, hw = spec.HeadHalfWidth, c = spec.RailOffset, g2 = gauge / 2;
            double frogPoint = grid.SAtSeparation(gauge);
            if (double.IsNaN(frogPoint))
                return Fail(layout, $"the routes are only {grid.MaxSeparation:0.###} m apart where they end ({grid.MaxS:0.#} m), so the frog does not fit");
            double throat = grid.SAtSeparation(gauge - spec.FrogFlangeway);
            double pointV = grid.SAtSeparation(gauge + spec.FrogPointWidth);
            double legsApart = grid.SAtSeparation(gauge + 2 * spec.HeadWidth);
            double wingEnd = grid.SAtSeparation(gauge + spec.WingEndWidth);

            RouteFrame tl = left.At(frogPoint), tr = right.At(m.Match(frogPoint));
            double angle = Math.Acos(Clamp(Plan2(tl.Forward).Dot(Plan2(tr.Forward)), -1, 1));
            layout.FrogPoint = frogPoint;
            layout.FrogAngleDegrees = angle * 180 / Math.PI;
            layout.FrogNumber = angle > 1e-6 ? 1 / Math.Tan(angle) : double.PositiveInfinity;
            layout.Throat = throat;

            double guardStart = Math.Max(1.0, throat - spec.GuardBeforeThroat);
            double guardEnd = (double.IsNaN(pointV) ? frogPoint : pointV) + spec.GuardAfterPoint;
            double wanted = spec.ZoneMargin + Max(
                double.IsNaN(legsApart) ? double.PositiveInfinity : legsApart,
                guardEnd + spec.GuardFlareLength,
                (double.IsNaN(wingEnd) ? frogPoint : wingEnd) + spec.WingFlareLength);

            // Zone ends: on stations of each route, so generated rails resume exactly there.
            double endL = Math.Min(wanted, grid.MaxS);
            layout.Truncated = wanted > grid.MaxS;
            int iL = left.FirstStationAtOrAfter(endL - 1e-6);
            int iR = right.FirstStationAtOrAfter(m.Match(endL) - 1e-6);
            if (layout.Truncated)
            {
                // A route ends here: stop the turnout at its last station.
                iL = Math.Min(iL, left.Count - 1);
                iR = Math.Min(iR, right.Count - 1);
            }
            double railEndL = left.StationS(iL), railEndR = right.StationS(iR);
            layout.RailEnd[layout.LeftRoute] = railEndL;
            layout.RailEnd[layout.RightRoute] = railEndR;
            layout.RailEndStation[layout.LeftRoute] = iL;
            layout.RailEndStation[layout.RightRoute] = iR;

            Func<double, double> dL = grid.SeparationAtLeft;
            Func<double, double> dR = grid.SeparationAtRight;
            // Each closure rail ends where it meets the wing rail continuing it: the
            // left route's right rail meets the line one flangeway outside the right
            // route's running edge, and vice versa.
            double wingOffset = g2 - spec.FrogFlangeway - hw;
            double throatL = SolveCrossing(left, c, right, -wingOffset, throat);
            double throatR = SolveCrossing(right, -c, left, wingOffset, m.Match(throat));
            double wingStartR = ProjectOnto(right, Offset(left, throatL, c), throatR - 3, throatR + 3);
            double wingStartL = ProjectOnto(left, Offset(right, throatR, -c), throatL - 3, throatL + 3);
            double tip = Math.Max(0, spec.PointTip);

            // Stock rails.
            layout.StaticRails.Add(Piece("stock rail left", left, +1, Samples(0, railEndL, spec.Step), s => -c, s => 1, s => 0));
            layout.StaticRails.Add(Piece("stock rail right", right, -1, Samples(0, railEndR, spec.Step), s => c, s => 1, s => 0));

            // Switch points with their closure rails, turning about the throat.
            Func<double, double> planedL = s => Clamp(dL(s) / spec.HeadWidth, spec.PointMinScale, 1);
            Func<double, double> planedR = s => Clamp(dR(s) / spec.HeadWidth, spec.PointMinScale, 1);
            double fullHead = grid.SAtSeparation(spec.HeadWidth);
            double planeEndL = double.IsNaN(fullHead) ? throat : Math.Min(throat, Math.Max(tip, fullHead));
            double planeEndR = m.Match(planeEndL);
            RailPiece pointL = Piece("switch point left", left, -1, Samples(tip, throatL, spec.Step, spec.FineStep, planeEndL), s => c, planedL,
                s => spec.PointDrop * (1 - planedL(s)));
            RailPiece pointR = Piece("switch point right", right, +1, Samples(tip, throatR, spec.Step, spec.FineStep, planeEndR), s => -c, planedR,
                s => spec.PointDrop * (1 - planedR(s)));
            layout.MovingRails[0] = Moving(pointL, left.At(throatL), c, -1, spec.PointThrow, layout.LeftRoute);
            layout.MovingRails[1] = Moving(pointR, right.At(throatR), -c, +1, spec.PointThrow, layout.RightRoute);

            // Wing rails continue the closure rails past the throat, one flangeway from the frog's running edges.
            double wingStraightEnd = double.IsNaN(wingEnd) ? frogPoint : wingEnd;
            double wingStopL = Math.Min(wingStraightEnd + spec.WingFlareLength, railEndL);
            double wingStraightEndR = m.Match(wingStraightEnd);
            double wingStopR = Math.Min(wingStraightEndR + spec.WingFlareLength, railEndR);
            RailPiece wingL = Piece("wing rail left", left, +1, Samples(wingStartL, wingStopL, 2 * spec.FineStep, 0, wingStraightEnd),
                s => wingOffset - spec.WingFlareOffset * Flare(s, wingStraightEnd, spec.WingFlareLength), s => 1, s => 0);
            RailPiece wingR = Piece("wing rail right", right, -1, Samples(wingStartR, wingStopR, 2 * spec.FineStep, 0, wingStraightEndR),
                s => -wingOffset + spec.WingFlareOffset * Flare(s, wingStraightEndR, spec.WingFlareLength), s => 1, s => 0);
            // Each wing rail starts exactly where its closure rail ends (the two offset lines meet there to within millimeters).
            StartAt(wingL, layout.MovingRails[1].Pivot);
            StartAt(wingR, layout.MovingRails[0].Pivot);
            layout.StaticRails.Add(wingL);
            layout.StaticRails.Add(wingR);

            // The frog's V: each leg keeps its running edge and grows from half the point width to a full rail.
            if (!double.IsNaN(pointV) && pointV < railEndL)
            {
                double pointVR = m.Match(pointV);
                Func<double, double> legL = s => Clamp((dL(s) - gauge) / 2 / spec.HeadWidth, 0, 1);
                Func<double, double> legR = s => Clamp((dR(s) - gauge) / 2 / spec.HeadWidth, 0, 1);
                double fullL = double.IsNaN(legsApart) ? railEndL : Math.Min(legsApart, railEndL);
                layout.StaticRails.Add(Piece("frog point left", left, -1, Samples(pointV, railEndL, spec.Step, spec.FineStep, fullL), s => c, legL, s => 0));
                if (pointVR < railEndR)
                    layout.StaticRails.Add(Piece("frog point right", right, +1, Samples(pointVR, railEndR, spec.Step, spec.FineStep, m.Match(fullL)), s => -c, legR, s => 0));
            }

            // Guard rails opposite the frog, flared at both ends.
            double guardOffset = g2 - spec.GuardFlangeway - hw;
            double gl0 = Math.Max(0, guardStart - spec.GuardFlareLength), gl1 = Math.Min(railEndL, guardEnd + spec.GuardFlareLength);
            if (gl1 - gl0 > 2 * spec.GuardFlareLength)
                layout.StaticRails.Add(Piece("guard rail left", left, -1, Samples(gl0, gl1, 2 * spec.FineStep, 0, guardStart, guardEnd),
                    s => -guardOffset + spec.GuardFlareOffset * GuardFlare(s, guardStart, guardEnd, spec.GuardFlareLength), s => 1, s => 0));
            double gs = m.Match(guardStart), ge = m.Match(guardEnd);
            double gr0 = Math.Max(0, gs - spec.GuardFlareLength), gr1 = Math.Min(railEndR, ge + spec.GuardFlareLength);
            if (gr1 - gr0 > 2 * spec.GuardFlareLength)
                layout.StaticRails.Add(Piece("guard rail right", right, +1, Samples(gr0, gr1, 2 * spec.FineStep, 0, gs, ge),
                    s => guardOffset - spec.GuardFlareOffset * GuardFlare(s, gs, ge, spec.GuardFlareLength), s => 1, s => 0));

            // Timbers across both routes, square to the straighter route (the through
            // route of an ordinary turnout, as on the stock junction).
            double tieLimitL = Math.Min(railEndL, grid.LeftAtRight(railEndR));
            double tieLimitR = Math.Min(railEndR, m.Match(railEndL));
            bool squareToLeft = Turn(left, tieLimitL) <= Turn(right, tieLimitR);
            TurnoutRoute main = squareToLeft ? left : right, other = squareToLeft ? right : left;
            var toOther = squareToLeft ? m : new Matcher(right, left);
            double tieLimit = squareToLeft ? tieLimitL : tieLimitR;
            double standS = double.NaN;
            if (stand.HasValue) standS = Project(main, stand.Value, 0, Math.Max(tieLimit, 3.0));
            var headBlockTies = new List<int>();
            int standTie = -1;
            double standBest = double.PositiveInfinity;
            double lastTie = double.NaN;
            for (int k = 0; ; k++)
            {
                double s = spec.TieFirst + k * spec.TieSpacing;
                if (s + spec.TieSpacing / 2 > tieLimit + 1e-6) break;
                double so = toOther.Match(s);
                RouteFrame fm = main.At(s), fo = other.At(so);
                RouteFrame l = squareToLeft ? fm : fo, r = squareToLeft ? fo : fm;
                double sl = squareToLeft ? s : so;
                Vec3 forward = fm.Forward, across = fm.Right;
                Vec3 up = forward.Cross(across).Normalized;
                Vec3 mid = (l.Position + r.Position) * 0.5;
                double start = (l.Position - l.Right * c - mid).Dot(across) - spec.TieOverhang - spec.TieJitter * Hash(k, 1);
                double end = (r.Position + r.Right * c - mid).Dot(across) + spec.TieOverhang + spec.TieJitter * Hash(k, 2);
                layout.Ties.Add(new TurnoutTie
                {
                    Center = mid - up * spec.TieTop, Forward = forward, Up = up, Right = across,
                    Start = start, End = end, Variant = (int)(Hash(k, 3) * 4 + 4) % 4,
                });
                if (!double.IsNaN(standS))
                {
                    if (Math.Abs(s - standS) <= spec.StandTieReach) headBlockTies.Add(layout.Ties.Count - 1);
                    if (Math.Abs(s - standS) < standBest)
                    {
                        standBest = Math.Abs(s - standS);
                        standTie = layout.Ties.Count - 1;
                    }
                }
                lastTie = s;

                // Fastenings: both sides of the stock rails where nothing runs close, and the outer sides of the wing rails.
                bool clear = dL(sl) > spec.AnchorClearance && (sl < guardStart - spec.GuardFlareLength || sl > guardEnd + spec.GuardFlareLength);
                AddAnchor(layout, l, -c, -1);
                if (clear) AddAnchor(layout, l, -c, +1);
                AddAnchor(layout, r, c, +1);
                if (clear) AddAnchor(layout, r, c, -1);
                if (sl > throat + 0.2 && sl < wingStraightEnd)
                {
                    AddAnchor(layout, l, wingOffset, -1);
                    AddAnchor(layout, r, -wingOffset, +1);
                }
            }
            if (headBlockTies.Count == 0 && standTie >= 0 && standBest < spec.TieSpacing) headBlockTies.Add(standTie);
            foreach (int index in headBlockTies)
            {
                TurnoutTie t = layout.Ties[index];
                double lateral = (stand.Value - t.Center).Dot(t.Right);
                if (lateral < t.Start) t.Start = lateral - spec.StandTieOverhang;
                if (lateral > t.End) t.End = lateral + spec.StandTieOverhang;
                layout.Ties[index] = t;
            }
            if (!double.IsNaN(lastTie))
            {
                int mainRoute = squareToLeft ? layout.LeftRoute : layout.RightRoute;
                layout.TieEnd[mainRoute] = lastTie + spec.TieSpacing / 2;
                layout.TieEnd[1 - mainRoute] = toOther.Match(lastTie) + spec.TieSpacing / 2;
            }

            layout.Valid = true;
            return layout;
        }

        /// <summary>Change of horizontal heading between the joint and <paramref name="s"/>, in radians.</summary>
        private static double Turn(TurnoutRoute route, double s)
        {
            return Math.Acos(Clamp(Plan2(route.At(0).Forward).Dot(Plan2(route.At(s).Forward)), -1, 1));
        }

        private static TurnoutLayout Fail(TurnoutLayout layout, string problem)
        {
            layout.Valid = false;
            layout.Problem = problem;
            return layout;
        }

        private static MovingRail Moving(RailPiece rail, RouteFrame atThroat, double offset, int openSide, double throw_, int closedFor)
        {
            Vec3 pivot = atThroat.Position + atThroat.Right * offset;
            Vec3 tip = rail.Stations[0].Position;
            Vec3 arm = tip - pivot;
            double length = arm.Length;
            // Right-hand vector at the tip, from the first two stations.
            Vec3 along = (rail.Stations[Math.Min(1, rail.Stations.Count - 1)].Position - tip).Normalized;
            Vec3 tipRight = atThroat.Up.Cross(along).Normalized;
            Vec3 opening = tipRight * openSide;
            // Turning by a small angle about the up axis moves the tip by angle * (axis x arm).
            double sign = atThroat.Up.Cross(arm).Dot(opening) >= 0 ? 1 : -1;
            double angle = length > 1e-6 ? Math.Atan(throw_ / length) * 180 / Math.PI : 0;
            return new MovingRail { Rail = rail, Pivot = pivot, Axis = atThroat.Up, OpenAngle = sign * angle, ClosedForRoute = closedFor };
        }

        private static void StartAt(RailPiece piece, Vec3 position)
        {
            if (piece.Stations.Count == 0) return;
            RailStation first = piece.Stations[0];
            first.Position = position;
            piece.Stations[0] = first;
        }

        private static void AddAnchor(TurnoutLayout layout, RouteFrame f, double offset, int side)
        {
            layout.Anchors.Add(new RailAnchor { Position = f.Position + f.Right * offset, Forward = f.Forward, Up = f.Up, Right = f.Right, Side = side });
        }

        private static RailPiece Piece(string name, TurnoutRoute route, int gaugeSide, List<double> samples,
            Func<double, double> offset, Func<double, double> scale, Func<double, double> drop)
        {
            var piece = new RailPiece { Name = name, GaugeSide = gaugeSide };
            foreach (double s in samples)
            {
                RouteFrame f = route.At(s);
                double d = drop(s);
                piece.Stations.Add(new RailStation
                {
                    Position = f.Position + f.Right * offset(s) - f.Up * d,
                    Up = f.Up,
                    Scale = scale(s),
                    Drop = d,
                });
            }
            return piece;
        }

        /// <summary>
        /// Stations from <paramref name="from"/> to <paramref name="to"/> every
        /// <paramref name="step"/>, plus the break points, and every
        /// <paramref name="fineStep"/> before the first break point (where a rail
        /// is planed or a frog leg grows).
        /// </summary>
        private static List<double> Samples(double from, double to, double step, double fineStep = 0, params double[] breaks)
        {
            var list = new List<double>();
            if (!(to > from)) return list;
            double fineEnd = from;
            if (fineStep > 0 && breaks.Length > 0 && !double.IsNaN(breaks[0])) fineEnd = Math.Min(to, breaks[0]);
            for (double s = from; s < to - 1e-6;)
            {
                list.Add(s);
                s += s < fineEnd ? fineStep : step;
            }
            list.Add(to);
            foreach (double b in breaks)
                if (!double.IsNaN(b) && b > from + 1e-3 && b < to - 1e-3)
                    list.Add(b);
            list.Sort();
            var unique = new List<double>(list.Count);
            foreach (double s in list)
                if (unique.Count == 0 || s - unique[unique.Count - 1] > 1e-3)
                    unique.Add(s);
            if (unique.Count == 1) unique.Add(to);
            return unique;
        }

        /// <summary>0 before <paramref name="start"/>, rising smoothly to 1 over <paramref name="length"/>.</summary>
        private static double Flare(double s, double start, double length)
        {
            double t = Clamp((s - start) / length, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static double GuardFlare(double s, double start, double end, double length)
        {
            return Math.Max(1 - Flare(s, start - length, length), Flare(s, end, length));
        }

        private static Vec3 Offset(TurnoutRoute route, double s, double offset)
        {
            RouteFrame f = route.At(s);
            return f.Position + f.Right * offset;
        }

        /// <summary>Arc length on <paramref name="route"/> whose cross-section passes through <paramref name="p"/>, searched in [lo, hi].</summary>
        private static double ProjectOnto(TurnoutRoute route, Vec3 p, double lo, double hi)
        {
            Func<double, double> g = s =>
            {
                RouteFrame f = route.At(s);
                return (p - f.Position).Dot(f.Forward);
            };
            if (g(lo) <= 0) return lo;
            if (g(hi) >= 0) return hi;
            for (int i = 0; i < MatchIterations; i++)
            {
                double mid = (lo + hi) / 2;
                if (g(mid) > 0) lo = mid; else hi = mid;
            }
            return (lo + hi) / 2;
        }

        /// <summary>
        /// Arc length on <paramref name="a"/> near <paramref name="guess"/> where the
        /// line <paramref name="offsetA"/> beside it crosses the line
        /// <paramref name="offsetB"/> beside <paramref name="b"/>.
        /// </summary>
        private static double SolveCrossing(TurnoutRoute a, double offsetA, TurnoutRoute b, double offsetB, double guess)
        {
            Func<double, double> h = s =>
            {
                Vec3 p = Offset(a, s, offsetA);
                double t = ProjectOnto(b, p, s - 5, s + 5);
                RouteFrame f = b.At(t);
                return (p - f.Position).Dot(f.Right) - offsetB;
            };
            double lo = Math.Max(0, guess - 2), hi = guess + 2;
            double hlo = h(lo), hhi = h(hi);
            if (Math.Sign(hlo) == Math.Sign(hhi)) return guess;
            for (int i = 0; i < MatchIterations; i++)
            {
                double mid = (lo + hi) / 2;
                double hm = h(mid);
                if (Math.Sign(hm) == Math.Sign(hlo)) { lo = mid; hlo = hm; } else hi = mid;
            }
            return (lo + hi) / 2;
        }

        /// <summary>Arc length on <paramref name="route"/> whose cross-section passes through <paramref name="p"/>.</summary>
        private static double Project(TurnoutRoute route, Vec3 p, double lo, double hi)
        {
            Func<double, double> g = s =>
            {
                RouteFrame f = route.At(s);
                return Plan2(p - f.Position).Dot(Plan2(f.Forward));
            };
            if (g(lo) <= 0) return lo;
            if (g(hi) >= 0) return hi;
            for (int i = 0; i < MatchIterations; i++)
            {
                double mid = (lo + hi) / 2;
                if (g(mid) > 0) lo = mid; else hi = mid;
            }
            return (lo + hi) / 2;
        }

        /// <summary>The horizontal direction of <paramref name="v"/> (or <paramref name="v"/> itself if vertical).</summary>
        private static Vec3 Plan2(Vec3 v)
        {
            var flat = new Vec3(v.X, 0, v.Z);
            return flat.Length > 1e-9 ? flat.Normalized : v.Normalized;
        }

        private static double Hash(int k, int salt)
        {
            unchecked
            {
                uint h = (uint)(k * 73856093) ^ (uint)(salt * 19349663);
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (h & 0xFFFFFF) / (double)0x1000000 * 2 - 1;
            }
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        private static double Max(double a, double b, double c)
        {
            double m = Math.Max(a, b);
            if (double.IsInfinity(a)) m = b;
            return Math.Max(m, c);
        }

        /// <summary>Pairs arc lengths of the left route with the right route's cross-sections.</summary>
        private sealed class Matcher
        {
            public readonly TurnoutRoute Left, Right;

            public Matcher(TurnoutRoute left, TurnoutRoute right)
            {
                Left = left;
                Right = right;
            }

            /// <summary>Arc length on the right route in the plane square to the left route at <paramref name="s"/>.</summary>
            public double Match(double s)
            {
                RouteFrame f = Left.At(s);
                Func<double, double> g = t => (Right.At(t).Position - f.Position).Dot(f.Forward);
                double lo = Math.Max(0, s - 2), hi = s + 2;
                while (g(lo) > 0 && lo > -50) lo -= 4;
                while (g(hi) < 0 && hi < s + 200) hi += 4;
                for (int i = 0; i < MatchIterations; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (g(mid) < 0) lo = mid; else hi = mid;
                }
                return (lo + hi) / 2;
            }

            public double Separation(double s, double sRight)
            {
                RouteFrame f = Left.At(s);
                return (Right.At(sRight).Position - f.Position).Dot(f.Right);
            }
        }

        /// <summary>Separation of the routes sampled along the left route, where both routes exist.</summary>
        private sealed class Grid
        {
            private readonly List<double> s = new List<double>();
            private readonly List<double> sRight = new List<double>();
            private readonly List<double> d = new List<double>();

            public int Count => s.Count;
            public double MaxS => s[s.Count - 1];
            public double MaxSeparation => d[d.Count - 1];

            public static Grid Build(Matcher m, double step, double stopSeparation)
            {
                var grid = new Grid();
                double lastRight = 0;
                for (double t = 0; t <= m.Left.Length + 1e-9; t += step)
                {
                    double tr = Math.Max(lastRight, m.Match(t));
                    if (tr > m.Right.Length + 1e-6) break;
                    grid.s.Add(t);
                    grid.sRight.Add(tr);
                    double d = m.Separation(t, tr);
                    grid.d.Add(d);
                    lastRight = tr;
                    if (d > stopSeparation) break;
                }
                return grid;
            }

            /// <summary>First left arc length (at or after <paramref name="from"/>) where the separation reaches <paramref name="target"/>; NaN if never.</summary>
            public double SAtSeparation(double target, double from = 0)
            {
                for (int i = 1; i < d.Count; i++)
                {
                    if (s[i] < from || d[i] < target) continue;
                    if (d[i - 1] >= target) return Math.Max(from, s[i - 1]);
                    double t = (target - d[i - 1]) / (d[i] - d[i - 1]);
                    return s[i - 1] + t * (s[i] - s[i - 1]);
                }
                return double.NaN;
            }

            public double SeparationAtLeft(double t) => Interpolate(s, d, t);

            public double SeparationAtRight(double t) => Interpolate(sRight, d, t);

            public double LeftAtRight(double t) => Interpolate(sRight, s, t, true);

            private static double Interpolate(List<double> xs, List<double> ys, double x, bool extrapolate = false)
            {
                int n = xs.Count;
                if (x <= xs[0]) return ys[0];
                if (x >= xs[n - 1])
                {
                    if (!extrapolate || n < 2) return ys[n - 1];
                    return ys[n - 1] + (x - xs[n - 1]);
                }
                int lo = 0, hi = n - 1;
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) / 2;
                    if (xs[mid] <= x) lo = mid; else hi = mid;
                }
                double span = xs[hi] - xs[lo];
                double t = span > 1e-12 ? (x - xs[lo]) / span : 0;
                return ys[lo] + t * (ys[hi] - ys[lo]);
            }
        }
    }
}
