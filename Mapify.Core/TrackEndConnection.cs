namespace Mapify.Core
{
    /// <summary>What a track end already holds when the setup connects the remaining ends.</summary>
    public enum EndAtJunction
    {
        /// <summary>No junction: the end is free.</summary>
        None,

        /// <summary>The end is the junction's in branch: the track that leads up to a switch's points.</summary>
        Approach,

        /// <summary>The end is one of the junction's out branches: a switch leg starting at its joint.</summary>
        Leg,
    }

    public enum TrackEndAction
    {
        /// <summary>Leave the end as it is.</summary>
        Keep,

        /// <summary>RailTrack.ConnectIn/OutToClosestJunction.</summary>
        ConnectToJunction,

        /// <summary>RailTrack.ConnectIn/OutToClosestBranch.</summary>
        ConnectToBranch,
    }

    /// <summary>
    /// How the railway setup connects one end of a track once the switches exist.
    /// </summary>
    /// <remarks>
    /// Derail Valley's RailTrack only assigns a branch to an end without a junction
    /// ("dereference junction first"), and a junction's in branch is the one track
    /// leading to its points. Creating a switch already makes each leg's joint end
    /// an out branch of its junction, so such an end is connected and stays as it is:
    /// matching it again would ask for a branch on a junction end, or, if the
    /// junction measured nearer than the approach track's end, hand the junction's
    /// in branch to its own leg. Every other end keeps Mapify's nearest-junction-or-
    /// branch rule, and an end that holds a junction is never given a branch.
    /// </remarks>
    public static class TrackEndConnection
    {
        /// <param name="end">What the end already holds.</param>
        /// <param name="junctionInRange">A junction lies within snap range of the end.</param>
        /// <param name="branchInRange">Another track's end lies within snap range.</param>
        /// <param name="branchIsLegOfJunction">That track end is one of the nearest junction's out branches.</param>
        /// <param name="junctionDistanceSq">Squared distance to the nearest junction.</param>
        /// <param name="branchDistanceSq">Squared distance to the nearest track end.</param>
        public static TrackEndAction Decide(EndAtJunction end, bool junctionInRange, bool branchInRange,
            bool branchIsLegOfJunction, float junctionDistanceSq, float branchDistanceSq)
        {
            if (end == EndAtJunction.Leg || (!junctionInRange && !branchInRange))
                return TrackEndAction.Keep;

            bool junctionIsClosest = junctionInRange &&
                (!branchInRange || branchIsLegOfJunction || junctionDistanceSq < branchDistanceSq);
            if (junctionIsClosest)
                return TrackEndAction.ConnectToJunction;
            return end == EndAtJunction.None ? TrackEndAction.ConnectToBranch : TrackEndAction.Keep;
        }
    }
}
