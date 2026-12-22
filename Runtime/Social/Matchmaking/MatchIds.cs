using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// The <c>party_id</c> value that carries a match into an instance (ADR-37 decision 5).
    /// The client sends the unchanged enter-world request with <c>party_id = "m:&lt;match id&gt;"</c>.
    /// A storage party id is hex and never contains ':', so the prefix is unambiguous.
    /// </summary>
    public static class MatchIds
    {
        /// <summary>The prefix of a match party id. Same value as the server constant in backend/shared.</summary>
        public const string PartyIdPrefix = "m:";

        /// <summary>Builds the party id for a match id.</summary>
        /// <exception cref="ArgumentException">The match id is null, empty or contains ':'.</exception>
        public static string ToPartyId(string matchId)
        {
            if (string.IsNullOrEmpty(matchId))
            {
                throw new ArgumentException("A match id cannot be empty.", nameof(matchId));
            }
            if (matchId.IndexOf(':') >= 0)
            {
                throw new ArgumentException("A match id cannot contain ':'.", nameof(matchId));
            }
            return PartyIdPrefix + matchId;
        }

        /// <summary>Returns whether a party id names a match (has the prefix and a non-empty id).</summary>
        public static bool IsMatchPartyId(string partyId)
        {
            return TryParse(partyId, out _);
        }

        /// <summary>
        /// Extracts the match id from a party id. Returns false for null, a storage party id,
        /// an empty id after the prefix, or an id that contains ':'.
        /// </summary>
        public static bool TryParse(string partyId, out string matchId)
        {
            matchId = null;
            if (partyId == null || !partyId.StartsWith(PartyIdPrefix, StringComparison.Ordinal))
            {
                return false;
            }
            string id = partyId.Substring(PartyIdPrefix.Length);
            if (id.Length == 0 || id.IndexOf(':') >= 0)
            {
                return false;
            }
            matchId = id;
            return true;
        }
    }
}
