using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>An open matchmaker ticket. Immutable.</summary>
    public sealed class MatchmakingTicket
    {
        /// <summary>Creates a ticket view.</summary>
        public MatchmakingTicket(string ticketId, string contentId, DateTime queuedAtUtc)
        {
            TicketId = ticketId;
            ContentId = contentId;
            QueuedAtUtc = queuedAtUtc;
        }

        /// <summary>The ticket id the matchmaker issued.</summary>
        public string TicketId { get; }

        /// <summary>The content (map or dungeon) id the player queued for.</summary>
        public string ContentId { get; }

        /// <summary>When the ticket was queued, in UTC.</summary>
        public DateTime QueuedAtUtc { get; }
    }
}
