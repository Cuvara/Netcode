namespace Cuvara.Netcode.Social
{
    /// <summary>The local player's matchmaker state.</summary>
    public enum MatchmakingState
    {
        /// <summary>No ticket is open.</summary>
        Idle = 0,
        /// <summary>A ticket is in the pool.</summary>
        Queued = 1,
        /// <summary>A match was found; the player has until <see cref="MatchFound.ExpiresAtUtc"/> to enter it.</summary>
        Matched = 2,
    }
}
