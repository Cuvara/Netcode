using System;

namespace Cuvara.Netcode.Protocol.Messages
{
    /// <summary>
    /// gateway -> client (4). Carries the game server to dial directly; the
    /// gateway is a redirector and never sees gameplay traffic (ADR-3).
    /// </summary>
    public sealed class EnterWorldResponse : IWireMessage
    {
        /// <summary><c>host:port</c> of the assigned game server.</summary>
        public string ServerAddr { get; set; } = string.Empty;

        /// <summary>
        /// Single-use, 30-second join token pinned to that one server. Replaying
        /// it is rejected with <c>Token already used</c>; a retry needs a fresh
        /// <c>enter_world</c>.
        /// </summary>
        public string JoinToken { get; set; } = string.Empty;

        /// <summary>
        /// Realtime transport the <b>game server</b> speaks: <c>tcp</c> or
        /// <c>kcp</c>. Empty means <c>tcp</c>. It is unrelated to the transport
        /// used to reach the gateway — the two are configured independently.
        /// </summary>
        public string Transport { get; set; } = string.Empty;

        /// <summary>Gateway error string, from the closed set. Empty on success.</summary>
        public string Error { get; set; } = string.Empty;

        /// <summary>
        /// The game server's per-pod Ed25519 identity public key, 32 bytes (ADR-25), or empty
        /// from a gateway that predates it.
        /// </summary>
        /// <remarks>
        /// <b>Read this before concluding that a verified signature authenticates the server.</b>
        /// The key arrives HERE, on the gateway hop. Over plaintext an active attacker
        /// substitutes both this key and the signature on the gameplay hop, and the check
        /// passes against the attacker's own key — so the signature is worth exactly as much as
        /// this hop is authenticated, and nothing more. That conjunction is computed once, in
        /// <c>ServerIdentityResult.Verified</c>.
        /// </remarks>
        public byte[] ServerPublicKey { get; set; } = Array.Empty<byte>();

        /// <summary>
        /// The selected game server's own Shared.GameLogic content id (<c>SglIdentity.Id</c>,
        /// format <c>sgl1-sha256:&lt;64 hex&gt;</c>).
        /// </summary>
        /// <remarks>
        /// Echoed on success AND on every refusal, so a client refused with
        /// <see cref="Cuvara.Netcode.Protocol.KickReasons.SglVersionMismatch"/> can name the
        /// build it failed against. <b>Empty means the server did not advertise it</b>, so the
        /// id the client sent was NOT checked.
        /// </remarks>
        public string ServerSglId { get; set; } = string.Empty;

        /// <summary>
        /// The selected game server's engine contract, in <c>MAJOR.MINOR</c> format.
        /// </summary>
        /// <remarks>
        /// Echoed on success AND on every refusal, so a client refused with
        /// <see cref="Cuvara.Netcode.Protocol.KickReasons.EngineContractMismatch"/> can name
        /// the contract it failed against. <b>Empty means the server did not advertise a
        /// contract</b>, so the contract was NOT checked.
        /// </remarks>
        public string ServerEngineContract { get; set; } = string.Empty;
    }
}
