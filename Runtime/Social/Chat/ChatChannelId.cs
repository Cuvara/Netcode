using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// Identifies a chat channel by kind and join target. The factories build the join
    /// targets of ADR-37 decision 2: <c>zone.&lt;game&gt;.&lt;map_id&gt;</c>,
    /// <c>party.&lt;game&gt;.&lt;party id&gt;</c>, the Nakama group id for a guild and
    /// <c>whisper.&lt;target user id&gt;</c>. The client never builds a <c>w.</c> room
    /// name: the server rewrites a whisper join.
    /// </summary>
    public readonly struct ChatChannelId : IEquatable<ChatChannelId>
    {
        private ChatChannelId(ChatChannelKind kind, string target)
        {
            Kind = kind;
            Target = target;
        }

        /// <summary>The channel kind.</summary>
        public ChatChannelKind Kind { get; }

        /// <summary>The join target sent to the server. Null only for <c>default</c>.</summary>
        public string Target { get; }

        /// <summary>Zone chat of a map: <c>zone.&lt;game&gt;.&lt;map_id&gt;</c>.</summary>
        /// <exception cref="ArgumentException">
        /// A part is empty or contains '.', or the whole name is longer than
        /// <see cref="ChatLimits.MaxRoomNameBytes"/> bytes in UTF-8. The server checks the
        /// game id and map id format; this factory checks only the length.
        /// </exception>
        public static ChatChannelId Zone(string game, string mapId)
        {
            RequireSegment(game, nameof(game));
            RequireSegment(mapId, nameof(mapId));
            string name = "zone." + game + "." + mapId;
            RequireRoomNameLength(name, nameof(mapId));
            return new ChatChannelId(ChatChannelKind.Zone, name);
        }

        /// <summary>Party chat: <c>party.&lt;game&gt;.&lt;party id&gt;</c>.</summary>
        /// <exception cref="ArgumentException">
        /// A part is empty or contains '.', or the whole name is longer than
        /// <see cref="ChatLimits.MaxRoomNameBytes"/> bytes in UTF-8.
        /// </exception>
        public static ChatChannelId Party(string game, string partyId)
        {
            RequireSegment(game, nameof(game));
            RequireSegment(partyId, nameof(partyId));
            string name = "party." + game + "." + partyId;
            RequireRoomNameLength(name, nameof(partyId));
            return new ChatChannelId(ChatChannelKind.Party, name);
        }

        /// <summary>Guild chat: the target is the Nakama group id.</summary>
        /// <exception cref="ArgumentException">The group id is empty.</exception>
        public static ChatChannelId Guild(string groupId)
        {
            RequireNonEmpty(groupId, nameof(groupId));
            return new ChatChannelId(ChatChannelKind.Guild, groupId);
        }

        /// <summary>Whisper to a user: <c>whisper.&lt;target user id&gt;</c>.</summary>
        /// <exception cref="ArgumentException">The user id is empty.</exception>
        public static ChatChannelId Whisper(string targetUserId)
        {
            RequireNonEmpty(targetUserId, nameof(targetUserId));
            return new ChatChannelId(ChatChannelKind.Whisper, "whisper." + targetUserId);
        }

        /// <inheritdoc />
        public bool Equals(ChatChannelId other) =>
            Kind == other.Kind && string.Equals(Target, other.Target, StringComparison.Ordinal);

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is ChatChannelId other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() =>
            unchecked(((int)Kind * 397) ^ (Target != null ? StringComparer.Ordinal.GetHashCode(Target) : 0));

        /// <summary>Equality operator.</summary>
        public static bool operator ==(ChatChannelId left, ChatChannelId right) => left.Equals(right);

        /// <summary>Inequality operator.</summary>
        public static bool operator !=(ChatChannelId left, ChatChannelId right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString() => Target ?? string.Empty;

        private static void RequireNonEmpty(string value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Value must not be empty.", paramName);
        }

        private static void RequireRoomNameLength(string name, string paramName)
        {
            if (System.Text.Encoding.UTF8.GetByteCount(name) > ChatLimits.MaxRoomNameBytes)
                throw new ArgumentException(
                    "Room name is longer than " + ChatLimits.MaxRoomNameBytes + " bytes.", paramName);
        }

        private static void RequireSegment(string value, string paramName)
        {
            RequireNonEmpty(value, paramName);
            if (value.IndexOf('.') >= 0)
                throw new ArgumentException("Value must not contain '.'.", paramName);
        }
    }
}
