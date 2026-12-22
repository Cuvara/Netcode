using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// Why a social operation failed. Transport-neutral: an adapter (for example
    /// Cuvara.Netcode.Social.Nakama) maps its own errors onto these codes.
    /// </summary>
    public enum SocialErrorCode
    {
        /// <summary>The adapter could not classify the failure.</summary>
        Unknown = 0,
        /// <summary>The social connection is not open.</summary>
        NotConnected = 1,
        /// <summary>The client-side send rate limiter refused the call; nothing was sent.</summary>
        RateLimited = 2,
        /// <summary>The input failed a client-side check (empty, too long, malformed id).</summary>
        InvalidArgument = 3,
        /// <summary>The server refused the call (join check, permission, game scope).</summary>
        Refused = 4,
        /// <summary>The caller is muted.</summary>
        Muted = 5,
        /// <summary>The caller is banned.</summary>
        Banned = 6,
        /// <summary>The target user, guild, ticket or match does not exist or has expired.</summary>
        NotFound = 7,
        /// <summary>The call did not complete in time.</summary>
        Timeout = 8,
    }

    /// <summary>
    /// Thrown by the async members of the social services. Cancellation is reported
    /// with <see cref="OperationCanceledException"/>, never with this type.
    /// </summary>
    public sealed class SocialException : Exception
    {
        public SocialException(SocialErrorCode code, string message)
            : base(message)
        {
            Code = code;
        }

        public SocialException(SocialErrorCode code, string message, Exception innerException)
            : base(message, innerException)
        {
            Code = code;
        }

        /// <summary>The failure class.</summary>
        public SocialErrorCode Code { get; }
    }
}
