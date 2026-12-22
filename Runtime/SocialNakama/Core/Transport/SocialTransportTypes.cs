using System;
using System.Collections.Generic;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>Nakama chat channel type (same numeric values as <c>Nakama.ChannelType</c>).</summary>
    public enum SocialChannelType
    {
        /// <summary>A named room: zone, party and whisper rooms (ADR-37 decision 2).</summary>
        Room = 1,
        /// <summary>A direct-message channel. The server always refuses it (ADR-37 decision 2).</summary>
        DirectMessage = 2,
        /// <summary>A group channel: the guild channel, target is the Nakama group id.</summary>
        Group = 3,
    }

    /// <summary>A channel the server joined.</summary>
    public sealed class SocialChannel
    {
        /// <summary>Creates a channel.</summary>
        public SocialChannel(string channelId, string roomName, string groupId)
        {
            ChannelId = channelId ?? string.Empty;
            RoomName = roomName ?? string.Empty;
            GroupId = groupId ?? string.Empty;
        }

        /// <summary>Nakama's channel id, used to write, leave and read history.</summary>
        public string ChannelId { get; }

        /// <summary>The room name as the server joined it (a whisper is <c>w.&lt;hash&gt;</c>); empty for a group channel.</summary>
        public string RoomName { get; }

        /// <summary>The group id of a group channel; otherwise empty.</summary>
        public string GroupId { get; }
    }

    /// <summary>A chat message as the socket or the history call delivers it.</summary>
    public sealed class SocialChannelMessage
    {
        /// <summary>Creates a message.</summary>
        public SocialChannelMessage(
            string channelId,
            string messageId,
            string senderId,
            string username,
            string contentJson,
            DateTime createTimeUtc,
            string roomName,
            string groupId)
        {
            ChannelId = channelId ?? string.Empty;
            MessageId = messageId ?? string.Empty;
            SenderId = senderId ?? string.Empty;
            Username = username ?? string.Empty;
            ContentJson = contentJson ?? string.Empty;
            CreateTimeUtc = createTimeUtc;
            RoomName = roomName ?? string.Empty;
            GroupId = groupId ?? string.Empty;
        }

        /// <summary>Nakama's channel id.</summary>
        public string ChannelId { get; }

        /// <summary>The message id.</summary>
        public string MessageId { get; }

        /// <summary>The sender's user id; empty for a server message.</summary>
        public string SenderId { get; }

        /// <summary>The sender's username.</summary>
        public string Username { get; }

        /// <summary>The raw content, a JSON object. The server rewrites a client message to <c>{"text": ..., "game": ...}</c>.</summary>
        public string ContentJson { get; }

        /// <summary>When the server stored the message, UTC.</summary>
        public DateTime CreateTimeUtc { get; }

        /// <summary>The room name for a room channel; otherwise empty.</summary>
        public string RoomName { get; }

        /// <summary>The group id for a group channel; otherwise empty.</summary>
        public string GroupId { get; }
    }

    /// <summary>The server's acknowledgement of a written message.</summary>
    public sealed class SocialMessageAck
    {
        /// <summary>Creates an acknowledgement.</summary>
        public SocialMessageAck(string channelId, string messageId, string username, DateTime createTimeUtc)
        {
            ChannelId = channelId ?? string.Empty;
            MessageId = messageId ?? string.Empty;
            Username = username ?? string.Empty;
            CreateTimeUtc = createTimeUtc;
        }

        /// <summary>Nakama's channel id.</summary>
        public string ChannelId { get; }

        /// <summary>The stored message id.</summary>
        public string MessageId { get; }

        /// <summary>The sender's username.</summary>
        public string Username { get; }

        /// <summary>When the server stored the message, UTC.</summary>
        public DateTime CreateTimeUtc { get; }
    }

    /// <summary>One page of channel history.</summary>
    public sealed class SocialMessagePage
    {
        /// <summary>Creates a page.</summary>
        public SocialMessagePage(IReadOnlyList<SocialChannelMessage> messages, string nextCursor)
        {
            Messages = messages ?? Array.Empty<SocialChannelMessage>();
            NextCursor = nextCursor ?? string.Empty;
        }

        /// <summary>The messages in the order the server returned them.</summary>
        public IReadOnlyList<SocialChannelMessage> Messages { get; }

        /// <summary>The cursor of the next page; empty when there is none.</summary>
        public string NextCursor { get; }
    }

    /// <summary>An in-app notification. ADR-37: always non-persistent, content <c>{game, kind, ...}</c>, never message text.</summary>
    public sealed class SocialNotification
    {
        /// <summary>Creates a notification.</summary>
        public SocialNotification(string id, int code, string subject, string contentJson, string senderId, DateTime createTimeUtc)
        {
            Id = id ?? string.Empty;
            Code = code;
            Subject = subject ?? string.Empty;
            ContentJson = contentJson ?? string.Empty;
            SenderId = senderId ?? string.Empty;
            CreateTimeUtc = createTimeUtc;
        }

        /// <summary>The notification id.</summary>
        public string Id { get; }

        /// <summary>The notification code (<see cref="SocialNotificationCodes"/>).</summary>
        public int Code { get; }

        /// <summary>The subject; the plugin sets it to the <c>kind</c>.</summary>
        public string Subject { get; }

        /// <summary>The raw content, a JSON object.</summary>
        public string ContentJson { get; }

        /// <summary>The sending user id; empty for the system.</summary>
        public string SenderId { get; }

        /// <summary>When the server created the notification, UTC.</summary>
        public DateTime CreateTimeUtc { get; }
    }

    /// <summary>Nakama's own matchmaker-matched message.</summary>
    public sealed class SocialMatchmakerMatched
    {
        /// <summary>Creates the message.</summary>
        public SocialMatchmakerMatched(string ticket, string matchId, string token)
        {
            Ticket = ticket ?? string.Empty;
            MatchId = matchId ?? string.Empty;
            Token = token ?? string.Empty;
        }

        /// <summary>The ticket that matched.</summary>
        public string Ticket { get; }

        /// <summary>Nakama's match id. Not the ADR-37 match id; never sent to the gateway.</summary>
        public string MatchId { get; }

        /// <summary>Nakama's match token. Never used.</summary>
        public string Token { get; }
    }

    /// <summary>Online status changes of followed users.</summary>
    public sealed class SocialStatusPresence
    {
        /// <summary>Creates the event.</summary>
        public SocialStatusPresence(IReadOnlyList<string> joinedUserIds, IReadOnlyList<string> leftUserIds)
        {
            JoinedUserIds = joinedUserIds ?? Array.Empty<string>();
            LeftUserIds = leftUserIds ?? Array.Empty<string>();
        }

        /// <summary>Users that came online.</summary>
        public IReadOnlyList<string> JoinedUserIds { get; }

        /// <summary>Users that went offline.</summary>
        public IReadOnlyList<string> LeftUserIds { get; }
    }

    /// <summary>A matchmaker ticket request as the client sends it.</summary>
    public sealed class SocialMatchmakerRequest
    {
        /// <summary>Creates a request.</summary>
        public SocialMatchmakerRequest(
            string query,
            int minCount,
            int maxCount,
            IReadOnlyDictionary<string, string> stringProperties,
            IReadOnlyDictionary<string, double> numericProperties)
        {
            Query = query ?? "*";
            MinCount = minCount;
            MaxCount = maxCount;
            StringProperties = stringProperties ?? new Dictionary<string, string>();
            NumericProperties = numericProperties ?? new Dictionary<string, double>();
        }

        /// <summary>The query. The server replaces it with one scoped to game and content.</summary>
        public string Query { get; }

        /// <summary>The minimum ticket count. The server overwrites it.</summary>
        public int MinCount { get; }

        /// <summary>The maximum ticket count. The server overwrites it.</summary>
        public int MaxCount { get; }

        /// <summary>String properties. The server reads only <c>content</c>.</summary>
        public IReadOnlyDictionary<string, string> StringProperties { get; }

        /// <summary>Numeric properties. The server overwrites them.</summary>
        public IReadOnlyDictionary<string, double> NumericProperties { get; }
    }
}
