namespace Mapify.Editor
{
    /// <summary>
    /// Which switch stand the game draws for a switch. Maps exported before
    /// this field existed read <see cref="Vanilla"/>: Derail Valley's own stand.
    /// </summary>
    public enum SwitchStandStyle
    {
        /// <summary>Derail Valley's stand: a lever with a counterweight and a round target.</summary>
        Vanilla = 0,
        /// <summary>An American harp stand with a turning red and green target and a switch lamp (main track).</summary>
        HighStand = 1,
        /// <summary>An American low ground throw with a small target (yards and industry tracks).</summary>
        GroundThrow = 2,
    }
}
