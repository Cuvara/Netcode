using System;
using Cuvara.Netcode.Protocol;

namespace Cuvara.Netcode.Client
{
    /// <summary>
    /// A handshake or session failure reported by a server: a rejected auth, a
    /// refused map assignment, a rejected join token.
    /// </summary>
    /// <remarks>
    /// <see cref="ServerError"/> carries the server's own error string, which comes
    /// from a closed set on the gateway side. Match on it if you must, but treat an
    /// unknown value generically — the set is the server's to extend.
    /// </remarks>
    public sealed class NetworkException : Exception
    {
        public NetworkException(string message, string serverError = "")
            : this(message, serverError, string.Empty, string.Empty)
        {
        }

        /// <summary>
        /// A failure that also names the Shared.GameLogic content ids of both ends, for a
        /// <see cref="KickReasons.SglVersionMismatch"/> refusal.
        /// </summary>
        public NetworkException(string message, string serverError, string clientSglId, string serverSglId)
            : base(message)
        {
            ServerError = serverError ?? string.Empty;
            ClientSglId = clientSglId ?? string.Empty;
            ServerSglId = serverSglId ?? string.Empty;
        }

        public string ServerError { get; }

        /// <summary>
        /// Whether the game server refused this client because it was built against different
        /// shared game logic (<see cref="KickReasons.SglVersionMismatch"/>). Show "update your
        /// client": nothing the client can do at runtime changes the answer, and the package
        /// never retries it.
        /// </summary>
        public bool IsSglVersionMismatch => ServerError == KickReasons.SglVersionMismatch;

        /// <summary>
        /// The Shared.GameLogic content id this client sent (<see cref="NetworkSettings.SglId"/>).
        /// Empty when the client did not advertise one, and on every failure that is not an
        /// <see cref="IsSglVersionMismatch"/> refusal.
        /// </summary>
        public string ClientSglId { get; }

        /// <summary>
        /// The Shared.GameLogic content id the game server echoed with its refusal. Empty when
        /// the server sent none, and on every failure that is not an
        /// <see cref="IsSglVersionMismatch"/> refusal.
        /// </summary>
        public string ServerSglId { get; }
    }
}
