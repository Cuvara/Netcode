using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>Outcome of <see cref="ChatSendGuard.Check"/>.</summary>
    public enum ChatSendStatus
    {
        /// <summary>The text may be sent.</summary>
        Ok = 0,
        /// <summary>The text is null, empty or only white space.</summary>
        Empty = 1,
        /// <summary>The text is longer than <see cref="ChatLimits.MaxMessageLength"/>.</summary>
        TooLong = 2,
        /// <summary>The <see cref="IChatFilter"/> rejected the text.</summary>
        Filtered = 3,
        /// <summary>The send rate limiter has no token.</summary>
        RateLimited = 4,
    }

    /// <summary>Result of <see cref="ChatSendGuard.Check"/>.</summary>
    public readonly struct ChatSendCheck
    {
        /// <summary>Creates a result.</summary>
        public ChatSendCheck(ChatSendStatus status, string text)
        {
            Status = status;
            Text = text;
        }

        /// <summary>The outcome.</summary>
        public ChatSendStatus Status { get; }

        /// <summary>The text to send (after the filter; the input when the filter returned no text or a masked text of another length) when <see cref="Status"/> is <see cref="ChatSendStatus.Ok"/>; otherwise null.</summary>
        public string Text { get; }
    }

    /// <summary>
    /// The client-side checks of one chat send: empty, too long, filter, rate limit.
    /// This order differs from the server hook order of ADR-37 (mute, rate limit, length,
    /// filter) on purpose: the rate limit runs last on the client so that a send the client
    /// refuses anyway never uses a token. A rate limiter token is taken only when every
    /// earlier check passed. A <see cref="ChatFilterVerdict.Masked"/> text is used only when
    /// it has the same length as the input; otherwise the input text is sent unmasked and the
    /// server filter, which is authoritative, masks it. Implementations of
    /// <see cref="IChatService.SendAsync"/> run this first.
    /// </summary>
    public sealed class ChatSendGuard
    {
        private readonly IChatFilter _filter;
        private readonly ChatSendRateLimiter _limiter;

        /// <summary>Creates a guard.</summary>
        /// <param name="filter">Null uses <see cref="PassThroughChatFilter.Instance"/>.</param>
        /// <param name="limiter">Null creates a limiter with the default rate and burst.</param>
        public ChatSendGuard(IChatFilter filter = null, ChatSendRateLimiter limiter = null)
        {
            _filter = filter ?? PassThroughChatFilter.Instance;
            _limiter = limiter ?? new ChatSendRateLimiter();
        }

        /// <summary>The limiter, for <see cref="ChatSendRateLimiter.SecondsUntilNextToken"/>.</summary>
        public ChatSendRateLimiter Limiter => _limiter;

        /// <summary>Runs the checks for <paramref name="text"/>.</summary>
        public ChatSendCheck Check(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return new ChatSendCheck(ChatSendStatus.Empty, null);
            if (text.Length > ChatLimits.MaxMessageLength)
                return new ChatSendCheck(ChatSendStatus.TooLong, null);

            ChatFilterResult filtered = _filter.Filter(text);
            if (filtered.Verdict == ChatFilterVerdict.Rejected)
                return new ChatSendCheck(ChatSendStatus.Filtered, null);

            if (!_limiter.TryAcquire())
                return new ChatSendCheck(ChatSendStatus.RateLimited, null);

            string toSend = filtered.Text;
            if (toSend == null || toSend.Length != text.Length)
                toSend = text;

            return new ChatSendCheck(ChatSendStatus.Ok, toSend);
        }

        /// <summary>
        /// Maps a non-Ok status to the <see cref="SocialException"/> an implementation throws:
        /// <see cref="SocialErrorCode.RateLimited"/> for a rate limit, otherwise
        /// <see cref="SocialErrorCode.InvalidArgument"/>.
        /// </summary>
        public static SocialException ToException(ChatSendStatus status)
        {
            switch (status)
            {
                case ChatSendStatus.RateLimited:
                    return new SocialException(SocialErrorCode.RateLimited, "Chat send rate limit reached.");
                case ChatSendStatus.Empty:
                    return new SocialException(SocialErrorCode.InvalidArgument, "Chat message is empty.");
                case ChatSendStatus.TooLong:
                    return new SocialException(SocialErrorCode.InvalidArgument,
                        "Chat message is longer than " + ChatLimits.MaxMessageLength + " characters.");
                case ChatSendStatus.Filtered:
                    return new SocialException(SocialErrorCode.InvalidArgument, "Chat message was rejected by the filter.");
                default:
                    throw new ArgumentOutOfRangeException(nameof(status), status, "Status is not an error.");
            }
        }
    }
}
