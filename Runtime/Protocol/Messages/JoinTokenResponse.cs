namespace Cuvara.Netcode.Protocol.Messages
{
    /// <summary>
    /// game server -> client (6). On failure the game server closes the socket
    /// straight after this frame.
    /// </summary>
    public sealed class JoinTokenResponse : IWireMessage
    {
        public bool Ok { get; set; }

        public string UserId { get; set; } = string.Empty;

        /// <summary>
        /// <c>Invalid or expired token</c>, <c>Token is for a different server</c>,
        /// <c>Token already used</c>, or <c>Expected JoinToken message</c>.
        /// </summary>
        public string Error { get; set; } = string.Empty;

        /// <summary>
        /// The server's simulation tick rate in Hz — the cadence its movement integration
        /// runs at, and therefore the <c>dt</c> a client must predict with.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Zero means "not sent", not "no ticks".</b> proto3 elides a zero, so a server
        /// predating this field is indistinguishable from one advertising nothing. Treat a
        /// non-positive value as absent and fall back to a configured default. This differs
        /// from <c>EntitySnapshot.Speed</c>, which now has explicit presence (NaN = not sent,
        /// 0 = immobile); a tick rate of zero is never meaningful, so it needs no presence.
        /// </para>
        /// <para>
        /// <b>Why this exists.</b> Tick rate was a constant shared by convention across two
        /// repositories. When the server moved its movement integration to a 60 Hz critical
        /// group while the client still assumed 15, the client predicted four times the
        /// distance the server applied — and at the default speed that is 0.25 world units
        /// per input, which sits *under* the correction-smoothing threshold and so produces
        /// no visible snap at all. It feels soft and slightly wrong rather than broken,
        /// which is the hardest kind of wrong to find.
        /// </para>
        /// </remarks>
        public uint TickRate { get; set; }

        /// <summary>
        /// The game server's own wire protocol version.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Echoed so a NEW client can detect an OLD game server: one predating this field
        /// does not know it, ignores the version the client sent, and replies without
        /// one. A zero coming back is therefore the client's ONLY signal that its
        /// version was never checked — nothing else on the wire reveals it.
        /// </para>
        /// <para>
        /// <b>Zero means "not advertised", not "version zero".</b> Real versions start
        /// at 1 precisely so the two are distinguishable, since proto3 elides a zero.
        /// ProtocolVersion uses the same rule as <c>TickRate</c>; snapshot speed has separate
        /// explicit presence.
        /// </para>
        /// <para>
        /// Present on a REJECTION too, unlike <c>TickRate</c>: a client refused for a
        /// version mismatch has to be told which version it failed against, or the
        /// refusal is as opaque as the parse error it replaces.
        /// </para>
        /// </remarks>
        public uint ProtocolVersion { get; set; }

        /// <summary>
        /// The character this connection plays, taken from the join token's <c>cid</c> claim
        /// (ADR-31, protocol version 3). Echoed so the client binds its local view to the right
        /// character without trusting its own request. Empty on a rejected join and from a
        /// server predating character slots.
        /// </summary>
        public string CharacterId { get; set; } = string.Empty;

        /// <summary>
        /// The game server's own Shared.GameLogic content id (<c>SglIdentity.Id</c>,
        /// format <c>sgl1-sha256:&lt;64 hex&gt;</c>).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Echoed on success AND on every refusal, like <see cref="ProtocolVersion"/>: a
        /// client refused with <see cref="Cuvara.Netcode.Protocol.KickReasons.SglVersionMismatch"/>
        /// has to be told which id it failed against.
        /// </para>
        /// <para>
        /// <b>Empty means an old server that does not advertise it</b>, so the two builds
        /// are NOT known to match - the id the client sent was never checked.
        /// </para>
        /// </remarks>
        public string SglId { get; set; } = string.Empty;
    }
}
