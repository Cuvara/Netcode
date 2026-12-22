using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>A match the matchmaker made for the local player. Immutable.</summary>
    public sealed class MatchFound
    {
        /// <summary>Creates a match-found view.</summary>
        public MatchFound(string matchId, string contentId, DateTime expiresAtUtc)
        {
            MatchId = matchId;
            ContentId = contentId;
            ExpiresAtUtc = expiresAtUtc;
        }

        /// <summary>The match id from the server's match record.</summary>
        public string MatchId { get; }

        /// <summary>The content id to enter; send it as <c>map_id</c> of the enter-world request.</summary>
        public string ContentId { get; }

        /// <summary>When the window to enter the match closes, in UTC.</summary>
        public DateTime ExpiresAtUtc { get; }

        /// <summary>
        /// The <c>party_id</c> for the enter-world request: <c>m:&lt;match id&gt;</c>.
        /// </summary>
        /// <exception cref="ArgumentException">The match id is empty or contains ':'.</exception>
        public string PartyIdForEnterWorld => MatchIds.ToPartyId(MatchId);
    }
}
