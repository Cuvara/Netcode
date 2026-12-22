#if CUVARA_NETCODE_NAKAMA
using System;
using System.Globalization;
using NakamaSdk = global::Nakama;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>Conversions of SDK DTOs shared by the socket and the HTTP adapter.</summary>
    internal static class NakamaSdkMapping
    {
        /// <summary>The time used when the SDK delivers none or an unparsable one: <see cref="DateTime.MinValue"/> in UTC.</summary>
        public static readonly DateTime UnknownTime = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);

        /// <summary>Parses an RFC 3339 time as UTC; <see cref="UnknownTime"/> when empty or invalid.</summary>
        public static DateTime ParseTime(string rfc3339)
        {
            if (string.IsNullOrEmpty(rfc3339)) return UnknownTime;
            return DateTime.TryParse(
                rfc3339,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var time)
                ? time
                : UnknownTime;
        }

        /// <summary>Converts an SDK channel message.</summary>
        public static SocialChannelMessage ToChannelMessage(NakamaSdk.IApiChannelMessage message) =>
            new SocialChannelMessage(
                message.ChannelId,
                message.MessageId,
                message.SenderId,
                message.Username,
                message.Content,
                ParseTime(message.CreateTime),
                message.RoomName,
                message.GroupId);
    }
}
#endif
