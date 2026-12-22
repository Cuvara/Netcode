using System;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// A refusal or failure reported by the Nakama transport. <see cref="GrpcCode"/> is the
    /// gRPC-style code of the plugin's <c>*runtime.Error</c> (nakama docs/API.md, Conventions):
    /// 3 invalid argument, 5 not found, 6 already exists, 7 permission denied, 8 rate limited,
    /// 9 failed precondition, 10 aborted, 13 internal, 16 unauthenticated. A socket that is
    /// not connected uses <see cref="NotConnectedCode"/>; a failure with no code uses
    /// <see cref="UnknownCode"/>. The services turn it into a <see cref="SocialException"/>
    /// with <see cref="SocialErrors.ToSocialException"/>.
    /// </summary>
    public sealed class SocialTransportException : Exception
    {
        /// <summary>The code for a failure the transport could not classify.</summary>
        public const int UnknownCode = -1;

        /// <summary>The code for a call made while the socket is not connected.</summary>
        public const int NotConnectedCode = -2;

        /// <summary>Creates the exception.</summary>
        public SocialTransportException(int grpcCode, string message)
            : base(message)
        {
            GrpcCode = grpcCode;
        }

        /// <summary>Creates the exception with an inner exception.</summary>
        public SocialTransportException(int grpcCode, string message, Exception innerException)
            : base(message, innerException)
        {
            GrpcCode = grpcCode;
        }

        /// <summary>The gRPC-style code, or <see cref="UnknownCode"/> / <see cref="NotConnectedCode"/>.</summary>
        public int GrpcCode { get; }
    }

    /// <summary>Maps transport failures onto <see cref="SocialErrorCode"/>.</summary>
    public static class SocialErrors
    {
        /// <summary>
        /// Maps a transport failure: 3 InvalidArgument; 4 Timeout; 5 NotFound; 6 and 9 Refused;
        /// 7 Banned when the message says "banned", Muted when it says "muted" (ban wins, as on
        /// the server), otherwise Refused; 8 RateLimited; 16 and <see cref="SocialTransportException.NotConnectedCode"/>
        /// NotConnected; anything else Unknown. The message and the inner exception are kept.
        /// </summary>
        public static SocialException ToSocialException(SocialTransportException exception)
        {
            if (exception == null) throw new ArgumentNullException(nameof(exception));
            return new SocialException(Classify(exception.GrpcCode, exception.Message), exception.Message, exception);
        }

        /// <summary>The <see cref="SocialErrorCode"/> for a code and message.</summary>
        public static SocialErrorCode Classify(int grpcCode, string message)
        {
            switch (grpcCode)
            {
                case 3: return SocialErrorCode.InvalidArgument;
                case 4: return SocialErrorCode.Timeout;
                case 5: return SocialErrorCode.NotFound;
                case 6:
                case 9: return SocialErrorCode.Refused;
                case 7:
                    if (Contains(message, "banned")) return SocialErrorCode.Banned;
                    if (Contains(message, "muted")) return SocialErrorCode.Muted;
                    return SocialErrorCode.Refused;
                case 8: return SocialErrorCode.RateLimited;
                case 16:
                case SocialTransportException.NotConnectedCode: return SocialErrorCode.NotConnected;
                default: return SocialErrorCode.Unknown;
            }
        }

        private static bool Contains(string text, string word) =>
            text != null && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
