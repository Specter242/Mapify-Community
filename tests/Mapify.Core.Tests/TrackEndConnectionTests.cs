using Mapify.Core;

namespace Mapify.Core.Tests;

public class TrackEndConnectionTests
{
    private const float Near = 0.01f, Far = 4f;

    [Fact]
    public void ALegsJointEndStaysWithItsJunction()
    {
        // A custom switch's leg at its joint: the approach track's end is the nearest
        // track end and lies on the joint. DV would refuse a branch there and warn
        // "There is an IN junction on this track".
        Assert.Equal(TrackEndAction.Keep,
            TrackEndConnection.Decide(EndAtJunction.Leg, true, true, false, 0f, 0f));
        // Nor may the leg take the junction's in branch when the junction measures nearer
        // than the approach track's end.
        Assert.Equal(TrackEndAction.Keep,
            TrackEndConnection.Decide(EndAtJunction.Leg, true, true, false, 0f, Near));
        Assert.Equal(TrackEndAction.Keep,
            TrackEndConnection.Decide(EndAtJunction.Leg, true, true, true, 0f, 0f));
    }

    [Fact]
    public void TheApproachTrackReconnectsToItsSwitch()
    {
        // The nearest track end belongs to the switch, so the end goes to the switch as before.
        Assert.Equal(TrackEndAction.ConnectToJunction,
            TrackEndConnection.Decide(EndAtJunction.Approach, true, true, true, Near, 0f));
        Assert.Equal(TrackEndAction.ConnectToJunction,
            TrackEndConnection.Decide(EndAtJunction.Approach, true, false, false, Near, float.PositiveInfinity));
    }

    [Fact]
    public void AnEndHoldingAJunctionIsNeverGivenABranch()
    {
        Assert.Equal(TrackEndAction.Keep,
            TrackEndConnection.Decide(EndAtJunction.Approach, true, true, false, Far, Near));
        Assert.Equal(TrackEndAction.Keep,
            TrackEndConnection.Decide(EndAtJunction.Approach, false, true, false, float.PositiveInfinity, Near));
    }

    [Fact]
    public void FreeEndsKeepTheNearestJunctionOrBranchRule()
    {
        Assert.Equal(TrackEndAction.Keep,
            TrackEndConnection.Decide(EndAtJunction.None, false, false, false, float.PositiveInfinity, float.PositiveInfinity));
        Assert.Equal(TrackEndAction.ConnectToBranch,
            TrackEndConnection.Decide(EndAtJunction.None, false, true, false, float.PositiveInfinity, Near));
        Assert.Equal(TrackEndAction.ConnectToJunction,
            TrackEndConnection.Decide(EndAtJunction.None, true, false, false, Near, float.PositiveInfinity));
        // A switch leg's end beside the joint means the switch itself.
        Assert.Equal(TrackEndAction.ConnectToJunction,
            TrackEndConnection.Decide(EndAtJunction.None, true, true, true, Far, Near));
        // Otherwise the nearer of the two; a tie goes to the track end, as it always did.
        Assert.Equal(TrackEndAction.ConnectToJunction,
            TrackEndConnection.Decide(EndAtJunction.None, true, true, false, Near, Far));
        Assert.Equal(TrackEndAction.ConnectToBranch,
            TrackEndConnection.Decide(EndAtJunction.None, true, true, false, Far, Near));
        Assert.Equal(TrackEndAction.ConnectToBranch,
            TrackEndConnection.Decide(EndAtJunction.None, true, true, false, Near, Near));
    }
}
