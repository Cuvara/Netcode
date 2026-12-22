using System;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>Options copied by <see cref="NakamaChatService"/> at construction.</summary>
    public sealed class NakamaChatOptions
    {
        private int _rejoinAttempts = 3;
        private TimeSpan _rejoinRetryDelay = TimeSpan.FromSeconds(2);

        /// <summary>Creates the default options.</summary>
        public NakamaChatOptions() { }

        /// <summary>Whether a same-game whisper notification joins its sender's room and reads the latest message. Defaults to true.</summary>
        public bool AutoJoinWhispers { get; set; } = true;

        /// <summary>
        /// Attempts, counting the first, to rejoin a channel after a reconnect when the failure is not a refusal
        /// (Unknown, Timeout, NotConnected). After the last failed attempt the channel is dropped and
        /// <see cref="NakamaChatService.ChannelLeft"/> is raised. Must be positive. Defaults to 3.
        /// </summary>
        public int RejoinAttempts
        {
            get => _rejoinAttempts;
            set
            {
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Rejoin attempts must be positive.");
                _rejoinAttempts = value;
            }
        }

        /// <summary>Delay before the second rejoin attempt; each later wait doubles. Must be positive. Defaults to 2 seconds.</summary>
        public TimeSpan RejoinRetryDelay
        {
            get => _rejoinRetryDelay;
            set
            {
                if (value <= TimeSpan.Zero)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Rejoin retry delay must be positive.");
                _rejoinRetryDelay = value;
            }
        }
    }
}
