namespace Cuvara.Netcode.Protocol
{
    /// <summary>
    /// Machine-readable eviction reasons. Only <see cref="DuplicateLogin"/> and
    /// <see cref="ServerShutdown"/> are emitted today; everything else must be
    /// handled generically rather than switched on exhaustively.
    /// </summary>
    public static class KickReasons
    {
        /// <summary>The same user authenticated on another connection. Gateway only.</summary>
        public const string DuplicateLogin = "duplicate_login";

        /// <summary>
        /// The game server is draining. Sent as <c>disconnect{reason}</c> without
        /// a preceding kick frame.
        /// </summary>
        public const string ServerShutdown = "server_shutdown";

        /// <summary>
        /// The peer refused this client for speaking a wire protocol version it
        /// cannot serve, or for advertising none where one is required.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Arrives as <c>AuthResponse.Error</c> from the gateway or
        /// <c>JoinTokenResponse.Error</c> from the game server, never as a kick — the
        /// refusal happens during the handshake, before there is a session to kick.
        /// It is declared here because it belongs to the same closed set of
        /// machine-readable reason strings, and clients branch on it the same way.
        /// </para>
        /// <para>
        /// <b>Never retry it.</b> Nothing the client can do at runtime changes the
        /// answer: it needs a different build. Treating it as transient burns the
        /// whole reconnect budget against a wall and then reports "could not join",
        /// hiding the one error that actually said what was wrong.
        /// </para>
        /// </remarks>
        public const string ProtocolVersionMismatch = "protocol_version_mismatch";

        /// <summary>
        /// The peer refused this client because the Shared.GameLogic content id it sent
        /// differs from the game server's own, or because it sent none while one is required.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Arrives from two places, never as a kick: as <c>EnterWorldResponse.Error</c> from
        /// the gateway (it compares <c>EnterWorldRequest.SglId</c> with the selected server's
        /// registered id, next to <c>EnterWorldResponse.ServerSglId</c>; required with
        /// <c>--require-sgl-id</c>), and as <c>JoinTokenResponse.Error</c> from the game
        /// server (it compares <c>JoinTokenRequest.SglId</c>, next to
        /// <c>JoinTokenResponse.SglId</c>; required with <c>GAMESERVER_REQUIRE_SGL_ID=1</c>).
        /// Declared here for the same reason as <see cref="ProtocolVersionMismatch"/>.
        /// </para>
        /// <para>
        /// <b>Never retry it.</b> The client and the server were built against different
        /// shared game logic; nothing the client can do at runtime changes the answer. It
        /// needs a different build.
        /// </para>
        /// </remarks>
        public const string SglVersionMismatch = "sgl_version_mismatch";

        /// <summary>
        /// The gateway refused this client because its engine contract
        /// (<c>EnterWorldRequest.EngineContract</c>, <c>MAJOR.MINOR</c>) is not served by the
        /// selected game server: the MAJOR differs, or the server's MINOR is lower than the
        /// client's.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Arrives as <c>EnterWorldResponse.Error</c> from the gateway only, never as a kick,
        /// next to the server's contract in <c>EnterWorldResponse.ServerEngineContract</c>.
        /// Declared here for the same reason as <see cref="ProtocolVersionMismatch"/>.
        /// </para>
        /// <para>
        /// <b>Never retry it.</b> Like <see cref="SglVersionMismatch"/>, the client needs a
        /// different build (or the fleet a newer server); nothing changes at runtime.
        /// </para>
        /// </remarks>
        public const string EngineContractMismatch = "engine_contract_mismatch";
    }
}
