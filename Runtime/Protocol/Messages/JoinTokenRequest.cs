namespace Cuvara.Netcode.Protocol.Messages
{
    /// <summary>
    /// client -> game server (5). Must be the first frame on the gameplay socket;
    /// the game server rejects anything else with <c>Expected JoinToken message</c>.
    /// </summary>
    public sealed class JoinTokenRequest : IWireMessage
    {
        public string Token { get; set; } = string.Empty;

        /// <summary>
        /// Wire protocol version this client implements. See
        /// <see cref="Cuvara.Netcode.Protocol.WireProtocolVersion"/>.
        /// </summary>
        /// <remarks>
        /// Checked by the game server INDEPENDENTLY of the gateway's check on
        /// <see cref="AuthRequest"/>. Under ADR-3 these are two connections to two
        /// separately deployed processes, and the gateway never carries a snapshot —
        /// so passing the gateway says nothing about whether this client can read
        /// what this game server encodes.
        /// </remarks>
        public uint ProtocolVersion { get; set; } = Cuvara.Netcode.Protocol.WireProtocolVersion.Current;

        /// <summary>
        /// The Shared.GameLogic content id this client was built against
        /// (<c>SglIdentity.Id</c>, format <c>sgl1-sha256:&lt;64 hex&gt;</c>).
        /// Empty means "not advertised".
        /// </summary>
        /// <remarks>
        /// <para>
        /// The game server compares it with its own id and refuses a different one with
        /// <see cref="Cuvara.Netcode.Protocol.KickReasons.SglVersionMismatch"/>: two builds
        /// that disagree on the shared simulation predict movement and combat the server
        /// never applies, even when they speak the same wire protocol version.
        /// </para>
        /// <para>
        /// <b>Empty is the legacy behaviour.</b> The server admits a client that sends no
        /// id unless it runs with <c>GAMESERVER_REQUIRE_SGL_ID=1</c>. The field is additive
        /// (proto field 3, JSON <c>sgl_id</c> omitted when empty), so it does not move
        /// <see cref="Cuvara.Netcode.Protocol.WireProtocolVersion.Current"/>.
        /// </para>
        /// </remarks>
        public string SglId { get; set; } = string.Empty;
    }
}
