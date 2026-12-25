namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// The server cancelled a match it had made or a ticket it held (notification
    /// <c>match_cancelled</c>, code 3703). Immutable.
    /// </summary>
    public sealed class MatchCancelled
    {
        /// <summary>Creates a view.</summary>
        /// <param name="reason">The server reason; see <see cref="MatchCancelReasons"/>.</param>
        public MatchCancelled(string reason)
        {
            Reason = reason ?? string.Empty;
        }

        /// <summary>
        /// Why the server cancelled. One of the <see cref="MatchCancelReasons"/> values, or
        /// another string when a newer server adds a reason; never null.
        /// </summary>
        public string Reason { get; }
    }

    /// <summary>The <c>reason</c> values of the <c>match_cancelled</c> notification.</summary>
    public static class MatchCancelReasons
    {
        /// <summary>A party changed after queueing, or the matched group does not fit the content (stale party version, wrong leader, duplicate member, size outside the content bounds).</summary>
        public const string PartyChanged = "party_changed";

        /// <summary>A ticket of the match no longer exists or no longer fits (cancelled, requeued, expired), or the content is no longer configured.</summary>
        public const string TicketGone = "ticket_gone";

        /// <summary>The server could not write the match (a concurrent update or a storage failure). Queue again.</summary>
        public const string Conflict = "conflict";

        /// <summary>Returns true when <paramref name="reason"/> is a reason this client version knows.</summary>
        public static bool IsKnown(string reason) =>
            reason == PartyChanged || reason == TicketGone || reason == Conflict;
    }
}
