using System.Collections.Generic;
using DV.PointSet;
using Mapify.Core;

namespace Mapify.Utils
{
    /// <summary>
    /// Stretches of tracks whose rails and sleepers a procedural turnout draws
    /// itself, so the game's mesh generator leaves them out
    /// (<c>RailwayMeshGeneratorPatch</c>). Rails are clipped on points of the
    /// track's kinked point set, so the turnout's rails meet the generated ones
    /// exactly; sleepers by arc length.
    /// </summary>
    public static class TurnoutTrackClips
    {
        public sealed class Clip
        {
            /// <summary>First kinked point index that keeps generated rails.</summary>
            public int RailFrom;
            /// <summary>Last kinked point index that keeps generated rails.</summary>
            public int RailTo = int.MaxValue;
            /// <summary>Generated sleepers are kept from this arc length on.</summary>
            public double SleeperFrom = double.NegativeInfinity;
            /// <summary>Generated sleepers are kept up to this arc length.</summary>
            public double SleeperTo = double.PositiveInfinity;
        }

        private static readonly Dictionary<RailTrack, Clip> clips = new Dictionary<RailTrack, Clip>();

        public static int Count => clips.Count;

        public static bool TryGet(RailTrack track, out Clip clip) => clips.TryGetValue(track, out clip);

        private static Clip For(RailTrack track)
        {
            if (!clips.TryGetValue(track, out Clip clip))
                clips[track] = clip = new Clip();
            return clip;
        }

        /// <summary>The turnout draws the track's start, up to kinked point <paramref name="railPoint"/> and arc length <paramref name="sleeperSpan"/>.</summary>
        public static void ClipStart(RailTrack track, int railPoint, double sleeperSpan)
        {
            Clip clip = For(track);
            if (railPoint > clip.RailFrom) clip.RailFrom = railPoint;
            if (sleeperSpan > clip.SleeperFrom) clip.SleeperFrom = sleeperSpan;
        }

        /// <summary>The turnout draws the track's end, from kinked point <paramref name="railPoint"/> and arc length <paramref name="sleeperSpan"/>.</summary>
        public static void ClipEnd(RailTrack track, int railPoint, double sleeperSpan)
        {
            Clip clip = For(track);
            if (railPoint < clip.RailTo) clip.RailTo = railPoint;
            if (sleeperSpan < clip.SleeperTo) clip.SleeperTo = sleeperSpan;
        }

        /// <summary>The turnout draws the whole track.</summary>
        public static void ClipAll(RailTrack track)
        {
            Clip clip = For(track);
            clip.RailFrom = int.MaxValue;
            clip.RailTo = int.MinValue;
            clip.SleeperFrom = double.PositiveInfinity;
            clip.SleeperTo = double.NegativeInfinity;
        }

        /// <summary>
        /// The range of point indices to sweep for rails in a chunk covering
        /// [<paramref name="minIndex"/>, <paramref name="maxIndex"/>] (the sweep
        /// also reaches maxIndex + 1, up to the last point). False if none.
        /// </summary>
        public static bool RailRange(Clip clip, int minIndex, int maxIndex, int pointCount, out int from, out int to) =>
            TurnoutClipRange.Rails(clip.RailFrom, clip.RailTo, minIndex, maxIndex, pointCount, out from, out to);

        /// <summary>The sleeper indices of a chunk to keep. False if none.</summary>
        public static bool SleeperRange(Clip clip, EquiPointSet points, int minIndex, int maxIndex, out int from, out int to)
        {
            from = minIndex;
            to = maxIndex;
            while (from <= to && points.points[from].span < clip.SleeperFrom) from++;
            while (to >= from && points.points[to].span > clip.SleeperTo) to--;
            return from <= to;
        }

        public static void Clear() => clips.Clear();
    }
}
