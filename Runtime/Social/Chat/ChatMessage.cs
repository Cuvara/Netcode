using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>A chat message as delivered by the server (already filtered).</summary>
    public sealed class ChatMessage
    {
        /// <summary>Creates a message.</summary>
        public ChatMessage(
            string messageId,
            ChatChannelId channel,
            string senderUserId,
            string senderUsername,
            string text,
            DateTime createdAtUtc)
        {
            MessageId = messageId;
            Channel = channel;
            SenderUserId = senderUserId;
            SenderUsername = senderUsername;
            Text = text;
            CreatedAtUtc = createdAtUtc;
        }

        /// <summary>Server-assigned message id.</summary>
        public string MessageId { get; }

        /// <summary>The channel the message belongs to.</summary>
        public ChatChannelId Channel { get; }

        /// <summary>User id of the sender.</summary>
        public string SenderUserId { get; }

        /// <summary>Display name of the sender.</summary>
        public string SenderUsername { get; }

        /// <summary>Message text after the authoritative server filter.</summary>
        public string Text { get; }

        /// <summary>Server creation time, UTC.</summary>
        public DateTime CreatedAtUtc { get; }
    }
}
