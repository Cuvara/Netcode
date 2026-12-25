using Cuvara.Netcode.Json;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// Notification codes the Nakama plugin sends (backend/nakama on feat/social/s9-social-mod:
    /// friends/friends.go, guild/store.go, chat/hooks.go, matchmaking/records.go). Every one is
    /// non-persistent and its content carries <c>game</c> and <c>kind</c>.
    /// </summary>
    public static class SocialNotificationCodes
    {
        /// <summary>Guild invite, kind <c>guild_invite</c>, <c>ids</c> = <c>{guild_id, inviter_id}</c>.</summary>
        public const int GuildInvite = 301;

        /// <summary>Friend invite, kind <c>friend_request</c>, <c>ids</c> = [acting user].</summary>
        public const int FriendRequest = 1101;

        /// <summary>Friend invite accepted, kind <c>friend_accepted</c>, <c>ids</c> = [acting user].</summary>
        public const int FriendAccepted = 1102;

        /// <summary>Whisper nudge, kind <c>whisper</c>, <c>from</c> = sender user id, no text.</summary>
        public const int Whisper = 2001;

        /// <summary>Match found, kind <c>match_found</c>: <c>match_id</c>, <c>party_id</c> (<c>m:&lt;id&gt;</c>), <c>content</c>, <c>expires_at</c> (unix seconds).</summary>
        public const int MatchFound = 3701;

        /// <summary>Ticket timed out, kind <c>matchmaker_timeout</c>: <c>ticket</c>, <c>reason</c>.</summary>
        public const int MatchmakerTimeout = 3702;

        /// <summary>Match cancelled, kind <c>match_cancelled</c>: <c>reason</c>.</summary>
        public const int MatchCancelled = 3703;
    }

    /// <summary>Reads notification content and applies the ADR-37 game filter.</summary>
    public static class SocialNotifications
    {
        /// <summary>
        /// Parses the content of <paramref name="notification"/> and returns true only when it is a
        /// JSON object whose <c>game</c> equals <paramref name="game"/> (ordinal). A notification of
        /// another game, without a game, or with content that does not parse returns false: the
        /// client drops it (ADR-37 decision 4).
        /// </summary>
        public static bool TryReadForGame(SocialNotification notification, string game, out JsonValue content)
        {
            content = null;
            if (notification == null || string.IsNullOrEmpty(notification.ContentJson)) return false;
            JsonValue parsed;
            try
            {
                parsed = JsonParser.Parse(notification.ContentJson);
            }
            catch (JsonParseException)
            {
                return false;
            }
            if (parsed == null || parsed.Kind != JsonKind.Object) return false;
            if (!string.Equals(parsed.GetString("game"), game, System.StringComparison.Ordinal)) return false;
            content = parsed;
            return true;
        }
    }
}
