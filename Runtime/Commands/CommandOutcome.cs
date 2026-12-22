using Cuvara.Netcode.Client;

namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// The typed result of a customer command: a decoded value, or an error code. Never an
    /// exception for a failure the server or the channel reports.
    /// </summary>
    /// <typeparam name="T">The response payload type.</typeparam>
    /// <remarks>
    /// <see cref="Error"/> is one of: a server code passed through unchanged
    /// (<c>unknown_opcode</c>, <c>invalid_payload</c>, <c>rate_limited</c>, <c>unavailable</c> or an
    /// opcode-specific code), a <see cref="CommandChannelErrors"/> name (the server never
    /// answered), or <see cref="CustomCommandErrors.DecodeFailed"/> (the server answered Ok but
    /// the payload could not be decoded).
    /// </remarks>
    public readonly struct CommandOutcome<T>
    {
        /// <summary>Creates an outcome. Prefer <see cref="Success"/> and <see cref="Failure"/>.</summary>
        public CommandOutcome(bool ok, T value, string error, uint seq)
        {
            Ok = ok;
            Value = value;
            Error = error ?? string.Empty;
            Seq = seq;
        }

        /// <summary>True when the server executed the command and the response decoded.</summary>
        public bool Ok { get; }

        /// <summary>The decoded response. <c>default</c> unless <see cref="Ok"/>.</summary>
        public T Value { get; }

        /// <summary>The error code when not <see cref="Ok"/>; empty on success.</summary>
        public string Error { get; }

        /// <summary>The <c>CommandRequest.Seq</c> this answers; 0 for a failure raised before a send.</summary>
        public uint Seq { get; }

        /// <summary>
        /// True when the failure was raised on this side of the command channel, i.e. the server
        /// never answered (<see cref="CommandChannelErrors.IsLocal"/>). A
        /// <see cref="CustomCommandErrors.DecodeFailed"/> is not local: the server did answer.
        /// </summary>
        public bool IsLocalFailure => !Ok && CommandChannelErrors.IsLocal(Error);

        /// <summary>True when the server answered Ok but the response payload could not be decoded.</summary>
        public bool IsDecodeFailure => !Ok && Error == CustomCommandErrors.DecodeFailed;

        /// <summary>A successful outcome.</summary>
        public static CommandOutcome<T> Success(T value, uint seq) =>
            new CommandOutcome<T>(true, value, string.Empty, seq);

        /// <summary>A failed outcome carrying <paramref name="error"/>.</summary>
        public static CommandOutcome<T> Failure(string error, uint seq) =>
            new CommandOutcome<T>(false, default, error, seq);

        public override string ToString() =>
            Ok ? $"CommandOutcome(seq={Seq}, ok)" : $"CommandOutcome(seq={Seq}, error={Error})";
    }
}
