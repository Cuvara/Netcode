using Cuvara.Netcode.Protocol;

namespace Cuvara.Netcode.Client
{
    /// <summary>
    /// The named build-compatibility refusals a <see cref="NetworkException"/> can carry, so an
    /// application can switch on <see cref="NetworkException.Refusal"/> instead of comparing
    /// server error strings.
    /// </summary>
    /// <remarks>
    /// Both refusals are permanent: the client needs a different build (or the fleet a newer
    /// server). The package never retries them in the join loop and never reconnects on them.
    /// Every other failure, including an unknown server string, is <see cref="None"/>.
    /// </remarks>
    public enum NetworkRefusal
    {
        /// <summary>Not a build-compatibility refusal.</summary>
        None = 0,

        /// <summary>
        /// The client and the game server were built against different Shared.GameLogic content
        /// (<see cref="KickReasons.SglVersionMismatch"/>). Refused by the gateway on
        /// <c>enter_world</c> or by the game server on <c>join_token</c>.
        /// </summary>
        SglVersionMismatch = 1,

        /// <summary>
        /// The selected game server does not serve this client's engine contract
        /// (<see cref="KickReasons.EngineContractMismatch"/>). Refused by the gateway on
        /// <c>enter_world</c>.
        /// </summary>
        EngineContractMismatch = 2,
    }
}
