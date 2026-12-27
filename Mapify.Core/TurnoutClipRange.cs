namespace Mapify.Core
{
    /// <summary>
    /// The rails the game's mesh generator still sweeps on a track whose ends,
    /// or whole length, a procedural turnout draws itself. A fully drawn track
    /// keeps rails on points int.MaxValue..int.MinValue, so the range is found
    /// by comparison, never by subtracting those bounds.
    /// </summary>
    public static class TurnoutClipRange
    {
        /// <summary>
        /// The point indices to sweep for rails in a chunk covering
        /// [<paramref name="minIndex"/>, <paramref name="maxIndex"/>] of a track
        /// with <paramref name="pointCount"/> kinked points, when generated rails
        /// are kept on points <paramref name="railFrom"/>..<paramref name="railTo"/>.
        /// MeshSweeperJob sweeps fromIndex..toIndex + 1, clamped to the last
        /// point, so the sweep covers <paramref name="from"/>..<paramref name="to"/> + 1.
        /// False if fewer than two points remain.
        /// </summary>
        public static bool Rails(int railFrom, int railTo, int minIndex, int maxIndex, int pointCount, out int from, out int to)
        {
            int start = minIndex > railFrom ? minIndex : railFrom;
            int last = maxIndex + 1 < pointCount - 1 ? maxIndex + 1 : pointCount - 1;
            int end = last < railTo ? last : railTo;
            if (end <= start)
            {
                from = to = -1;
                return false;
            }
            from = start;
            to = end - 1;
            return true;
        }
    }
}
