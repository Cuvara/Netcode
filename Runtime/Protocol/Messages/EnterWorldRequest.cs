namespace Cuvara.Netcode.Protocol.Messages
{
    /// <summary>client -> gateway (3). Asks the gateway to assign a game server.</summary>
    /// <remarks>
    /// <para>
    /// <see cref="PartyId"/> selects between the two things this one message can ask for, and
    /// ADR-26 decision 1 is why the protocol has one message rather than two:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// <b>empty</b> -- a MAP server for <see cref="MapId"/>, the flow that has always existed.
    /// </description></item>
    /// <item><description>
    /// <b>non-empty</b> -- a DUNGEON INSTANCE of the content named by <see cref="MapId"/>, for
    /// this party. The first member's request allocates a pod; every later member is handed the
    /// SAME address, because the instance is keyed by the party and not by the content.
    /// </description></item>
    /// </list>
    /// <para>
    /// The gateway verifies the caller really is in the named party, once per entry. Naming a
    /// party you are not in is refused with <c>not a member of that party</c> -- it does not
    /// quietly fall back to a map, so a client that sets this by mistake fails loudly.
    /// </para>
    /// </remarks>
    public sealed class EnterWorldRequest : IWireMessage
    {
        /// <summary>The map to enter, or the dungeon content to instance.</summary>
        public string MapId { get; set; } = string.Empty;

        /// <summary>
        /// Non-empty asks for a dungeon instance for this party. Empty asks for a map server.
        /// </summary>
        public string PartyId { get; set; } = string.Empty;

        /// <summary>
        /// Character to play, from the account's roster (ADR-31, protocol version 3).
        /// </summary>
        /// <remarks>
        /// The gateway does not trust it: it must equal the <c>cid</c> claim of the gateway
        /// token Nakama minted for this session, which is where ownership was checked -- so the
        /// auth provider must mint its token for the SAME character. Empty means the account's
        /// default character (slot 0), the behaviour of every client that predates slots, and
        /// is omitted from the wire so such an entry is byte-identical to a pre-slot client's.
        /// </remarks>
        public string CharacterId { get; set; } = string.Empty;

        /// <summary>
        /// The Shared.GameLogic content id this client was built against
        /// (<c>SglIdentity.Id</c>, format <c>sgl1-sha256:&lt;64 hex&gt;</c>).
        /// Empty means "not advertised".
        /// </summary>
        /// <remarks>
        /// <para>
        /// The gateway compares it with the id the selected game server registered and refuses
        /// a different non-empty id with
        /// <see cref="Cuvara.Netcode.Protocol.KickReasons.SglVersionMismatch"/>, before it
        /// mints a join token, so a mismatched build never reaches the gameplay hop.
        /// </para>
        /// <para>
        /// <b>Empty is the legacy behaviour.</b> The gateway admits a client that sends no id
        /// unless it runs with <c>--require-sgl-id</c>. The field is additive (proto field 4,
        /// JSON <c>sgl_id</c> omitted when empty), so it does not move
        /// <see cref="Cuvara.Netcode.Protocol.WireProtocolVersion.Current"/>.
        /// </para>
        /// </remarks>
        public string SglId { get; set; } = string.Empty;

        /// <summary>
        /// The engine contract this client implements, in <c>MAJOR.MINOR</c> format
        /// (<c>SglIdentity.EngineContract</c>). Empty means "not advertised".
        /// </summary>
        /// <remarks>
        /// <para>
        /// When both sides advertise a value, the gateway requires an equal MAJOR and a server
        /// MINOR greater than or equal to the client's MINOR; otherwise it refuses with
        /// <see cref="Cuvara.Netcode.Protocol.KickReasons.EngineContractMismatch"/>.
        /// </para>
        /// <para>
        /// <b>Empty is the legacy behaviour</b> and is admitted unless the gateway runs with
        /// <c>--require-sgl-id</c>. Additive (proto field 5, JSON <c>engine_contract</c>
        /// omitted when empty); no protocol version bump.
        /// </para>
        /// </remarks>
        public string EngineContract { get; set; } = string.Empty;
    }
}
