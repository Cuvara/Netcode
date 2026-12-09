using Cuvara.Netcode.Protocol;

namespace Cuvara.Netcode.Client
{
    /// <summary>What the game server's echoed Shared.GameLogic id says about an admitted join.</summary>
    internal enum SglIdAgreement
    {
        /// <summary>The client sent no id: nothing to compare (legacy behaviour).</summary>
        NotAdvertised = 0,

        /// <summary>
        /// The client sent an id and the server echoed none: an old server that never checked
        /// it, so the two builds are NOT known to match.
        /// </summary>
        NotChecked,

        /// <summary>Both ends name the same id.</summary>
        Match,

        /// <summary>
        /// The ids differ and the server admitted the client anyway (a server that only warns).
        /// Prediction may diverge from what the server applies; the client never refuses on it.
        /// </summary>
        MismatchAdmitted,
    }

    /// <summary>
    /// The Shared.GameLogic id half of the join handshake: the refusal the client surfaces and
    /// the reading of the server's echo on success. Pure and Unity-free, so the headless suite
    /// compiles it; <see cref="GameSessionClient"/> is the only caller.
    /// </summary>
    /// <remarks>
    /// The package never reads <c>SglIdentity</c> itself. The client id is whatever the
    /// application configured in <see cref="NetworkSettings.SglId"/>.
    /// </remarks>
    internal static class SglIdCheck
    {
        /// <summary>How an id appears in a message: the id itself, or a marker when empty.</summary>
        public static string Describe(string id)
        {
            return string.IsNullOrEmpty(id) ? "(not advertised)" : id;
        }

        /// <summary>
        /// The failure for a <see cref="KickReasons.SglVersionMismatch"/> refusal, carrying the
        /// id this client sent and the id the server echoed.
        /// </summary>
        public static NetworkException Refusal(string clientSglId, string serverSglId)
        {
            return new NetworkException(
                "game server refused the join: this client was built against Shared.GameLogic " +
                Describe(clientSglId) + ", the server runs " + Describe(serverSglId) +
                "; update the client",
                KickReasons.SglVersionMismatch,
                clientSglId,
                serverSglId);
        }

        /// <summary>Compares the id this client sent with the id an admitting server echoed.</summary>
        public static SglIdAgreement Evaluate(string clientSglId, string serverSglId)
        {
            if (string.IsNullOrEmpty(clientSglId))
            {
                return SglIdAgreement.NotAdvertised;
            }

            if (string.IsNullOrEmpty(serverSglId))
            {
                return SglIdAgreement.NotChecked;
            }

            return string.Equals(clientSglId, serverSglId, System.StringComparison.Ordinal)
                ? SglIdAgreement.Match
                : SglIdAgreement.MismatchAdmitted;
        }
    }
}
