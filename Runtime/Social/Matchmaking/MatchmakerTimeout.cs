namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// The server timed a ticket out (notification <c>matchmaker_timeout</c>, code 3702).
    /// Immutable.
    /// </summary>
    public sealed class MatchmakerTimeout
    {
        /// <summary>Creates a view.</summary>
        /// <param name="ticket">The ticket that was removed; null when the client held no matching ticket.</param>
        /// <param name="reason">The server reason; see <see cref="MatchTimeoutReasons"/>.</param>
        public MatchmakerTimeout(MatchmakingTicket ticket, string reason)
        {
            Ticket = ticket;
            Reason = reason ?? string.Empty;
        }

        /// <summary>The ticket that was removed. May be null when the client no longer held it.</summary>
        public MatchmakingTicket Ticket { get; }

        /// <summary>
        /// Why the ticket timed out. One of the <see cref="MatchTimeoutReasons"/> values, or
        /// another string when a newer server adds a reason; never null.
        /// </summary>
        public string Reason { get; }
    }

    /// <summary>The <c>reason</c> values of the <c>matchmaker_timeout</c> notification.</summary>
    public static class MatchTimeoutReasons
    {
        /// <summary>The ticket stayed in the pool until its expiry.</summary>
        public const string Expired = "expired";

        /// <summary>The party changed after the ticket was queued, so the ticket is stale.</summary>
        public const string PartyChanged = "party_changed";

        /// <summary>Returns true when <paramref name="reason"/> is a reason this client version knows.</summary>
        public static bool IsKnown(string reason) => reason == Expired || reason == PartyChanged;
    }
}
