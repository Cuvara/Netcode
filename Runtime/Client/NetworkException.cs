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
    /// unknown value generically — the set is the server's to extend. The
    /// build-compatibility refusals are also named by <see cref="Refusal"/>, which is
    /// the value to switch on.
    /// </remarks>
    public sealed class NetworkException : Exception
    {
        public NetworkException(string message, string serverError = "")
            : this(message, serverError, string.Empty, string.Empty, string.Empty, string.Empty)
        {
        }

        /// <summary>
        /// A failure that also names the Shared.GameLogic content ids of both ends, for a
        /// <see cref="KickReasons.SglVersionMismatch"/> refusal.
        /// </summary>
        public NetworkException(string message, string serverError, string clientSglId, string serverSglId)
            : this(message, serverError, clientSglId, serverSglId, string.Empty, string.Empty)
        {
        }

        /// <summary>
        /// A failure that names both the Shared.GameLogic content ids and the engine contracts
        /// of both ends, for a gateway <see cref="KickReasons.SglVersionMismatch"/> or
        /// <see cref="KickReasons.EngineContractMismatch"/> refusal.
        /// </summary>
        public NetworkException(
            string message,
            string serverError,
            string clientSglId,
            string serverSglId,
            string clientEngineContract,
            string serverEngineContract)
            : base(message)
        {
            ServerError = serverError ?? string.Empty;
            ClientSglId = clientSglId ?? string.Empty;
            ServerSglId = serverSglId ?? string.Empty;
            ClientEngineContract = clientEngineContract ?? string.Empty;
            ServerEngineContract = serverEngineContract ?? string.Empty;
        }

        public string ServerError { get; }

        /// <summary>
        /// The named build-compatibility refusal, derived from <see cref="ServerError"/>;
        /// <see cref="NetworkRefusal.None"/> for every other failure. Switch on this to show
        /// "update your client" instead of "could not join": the package never retries either
        /// refusal.
        /// </summary>
        public NetworkRefusal Refusal
        {
            get
            {
                switch (ServerError)
                {
                    case KickReasons.SglVersionMismatch:
                        return NetworkRefusal.SglVersionMismatch;
                    case KickReasons.EngineContractMismatch:
                        return NetworkRefusal.EngineContractMismatch;
                    default:
                        return NetworkRefusal.None;
                }
            }
        }

        /// <summary>
        /// Whether the gateway or the game server refused this client because it was built
        /// against different shared game logic (<see cref="KickReasons.SglVersionMismatch"/>).
        /// Show "update your client": nothing the client can do at runtime changes the answer,
        /// and the package never retries it.
        /// </summary>
        public bool IsSglVersionMismatch => ServerError == KickReasons.SglVersionMismatch;

        /// <summary>
        /// Whether the gateway refused this client because the selected game server does not
        /// serve its engine contract (<see cref="KickReasons.EngineContractMismatch"/>). Never
        /// retried, like <see cref="IsSglVersionMismatch"/>.
        /// </summary>
        public bool IsEngineContractMismatch => ServerError == KickReasons.EngineContractMismatch;

        /// <summary>
        /// The Shared.GameLogic content id this client sent (<see cref="NetworkSettings.SglId"/>).
        /// Empty when the client did not advertise one, and on every failure that is not a
        /// build-compatibility refusal (<see cref="Refusal"/> is <see cref="NetworkRefusal.None"/>).
        /// </summary>
        public string ClientSglId { get; }

        /// <summary>
        /// The Shared.GameLogic content id the gateway or the game server echoed with its
        /// refusal. Empty when the server sent none, and on every failure that is not a
        /// build-compatibility refusal.
        /// </summary>
        public string ServerSglId { get; }

        /// <summary>
        /// The engine contract this client sent (<see cref="NetworkSettings.EngineContract"/>).
        /// Empty when the client did not advertise one, on a game server refusal (the join
        /// request carries no contract), and on every failure that is not a gateway
        /// build-compatibility refusal.
        /// </summary>
        public string ClientEngineContract { get; }

        /// <summary>
        /// The selected game server's engine contract, as the gateway echoed it with its
        /// refusal. Empty when the gateway sent none, and on every failure that is not a gateway
        /// build-compatibility refusal.
        /// </summary>
        public string ServerEngineContract { get; }
    }
}
