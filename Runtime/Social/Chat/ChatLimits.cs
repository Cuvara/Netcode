namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// Chat contract values of ADR-37 decisions 2 and 6. They are identical in the client
    /// check and in the authoritative Nakama hook.
    /// </summary>
    public static class ChatLimits
    {
        /// <summary>Longest accepted message in UTF-16 code units (<c>string.Length</c>). A longer text is refused, never truncated.</summary>
        public const int MaxMessageLength = 200;

        /// <summary>Character that replaces a masked code unit.</summary>
        public const char MaskChar = '*';

        /// <summary>Longest zone or party room name in UTF-8 bytes (the whole <c>zone.&lt;game&gt;.&lt;id&gt;</c> name). The server refuses a longer name.</summary>
        public const int MaxRoomNameBytes = 64;

        /// <summary>Default send rate in messages per second (same as the server limiter).</summary>
        public const double DefaultMessagesPerSecond = 1.0;

        /// <summary>Default send burst in messages (same as the server limiter).</summary>
        public const int DefaultBurst = 5;
    }
}
