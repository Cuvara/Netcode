using System;
using System.Threading;
using Cuvara.Netcode.Transport;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Client
{
    /// <summary>
    /// Connection tuning. Register one instance in the container; nothing in the
    /// networking layer reads global state.
    /// </summary>
    public sealed class NetworkSettings
    {
        /// <summary>Gateway host to dial for the auth + map-assignment hop.</summary>
        public string GatewayHost { get; set; } = "127.0.0.1";

        public int GatewayPort { get; set; } = 8000;

        /// <summary>
        /// Heartbeat cadence. 10 s on both hops, matching <c>pingInterval</c> in the
        /// gateway and <c>Connection.PingInterval</c> in the game server.
        /// </summary>
        public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>
        /// How long a connection may go without a pong before we declare it dead.
        /// 30 s, matching <c>pongTimeout</c> on both servers, so both ends give up
        /// at about the same time.
        /// </summary>
        public TimeSpan PongTimeout { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>Dial + handshake budget for one connection attempt.</summary>
        public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>
        /// The Shared.GameLogic content id this build was compiled against, sent to the gateway
        /// in the map request (<c>EnterWorldRequest.SglId</c>) and to the game server in the join
        /// request (<c>JoinTokenRequest.SglId</c>). Set it to Shared.GameLogic's
        /// <c>SglIdentity.Id</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Empty (the default) means "not advertised"</b> and keeps the legacy behaviour: the
        /// requests carry no <c>sgl_id</c> at all. A gateway running with
        /// <c>--require-sgl-id</c> or a game server running with
        /// <c>GAMESERVER_REQUIRE_SGL_ID=1</c> refuses such a client with
        /// <c>sgl_version_mismatch</c>.
        /// </para>
        /// <para>
        /// The package does not read <c>SglIdentity</c> itself: the Shared.GameLogic version the
        /// package is tested against may predate it, and the id that matters is the one the
        /// application was built with, not the one the package was tested with.
        /// </para>
        /// <para>
        /// A refusal surfaces as a <see cref="NetworkException"/> whose
        /// <see cref="NetworkException.Refusal"/> is <see cref="NetworkRefusal.SglVersionMismatch"/>
        /// and which carries both ids (<see cref="NetworkException.ClientSglId"/>,
        /// <see cref="NetworkException.ServerSglId"/>). It is never retried: the client needs a
        /// different build.
        /// </para>
        /// </remarks>
        public string SglId { get; set; } = string.Empty;

        /// <summary>
        /// The engine contract this build implements, in <c>MAJOR.MINOR</c> format, sent to the
        /// gateway in the map request (<c>EnterWorldRequest.EngineContract</c>). Set it to
        /// Shared.GameLogic's <c>SglIdentity.EngineContract</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Empty (the default) means "not advertised"</b> and keeps the legacy behaviour: the
        /// request carries no <c>engine_contract</c> at all. Such a client is admitted unless the
        /// gateway runs with <c>--require-sgl-id</c>.
        /// </para>
        /// <para>
        /// When both sides advertise a contract, the gateway requires an equal MAJOR and a
        /// server MINOR greater than or equal to this MINOR; otherwise it refuses with
        /// <c>engine_contract_mismatch</c>. The package does not parse or compare the value.
        /// </para>
        /// <para>
        /// The package does not read <c>SglIdentity</c> itself, for the same reason as
        /// <see cref="SglId"/>: the contract that matters is the one the application was built
        /// with, not the one the package was tested with.
        /// </para>
        /// <para>
        /// A refusal surfaces as a <see cref="NetworkException"/> whose
        /// <see cref="NetworkException.Refusal"/> is
        /// <see cref="NetworkRefusal.EngineContractMismatch"/> and which carries both contracts
        /// (<see cref="NetworkException.ClientEngineContract"/>,
        /// <see cref="NetworkException.ServerEngineContract"/>). It is never retried.
        /// </para>
        /// </remarks>
        public string EngineContract { get; set; } = string.Empty;

        /// <summary>
        /// Whether to run the sealed-session handshake on the gameplay hop after the join
        /// reply. Must match the game server's <c>--sealed</c> setting.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Defaults to <c>false</c>, matching the server's own default
        /// (<c>SealedRequirement.Disabled</c>), so an existing deployment is unaffected.
        /// </para>
        /// <para>
        /// <b>This is a deployment-wide setting, not a negotiation, and ADR-22 is explicit
        /// that it must not become one.</b> A protocol that can be talked down to cleartext
        /// will be, so neither side offers a fallback and neither side asks the other what it
        /// supports. The cost is that a mismatch is a misconfiguration rather than a
        /// degradation:
        /// </para>
        /// <list type="bullet">
        /// <item><description>
        /// <b>Client on, server off:</b> the server never sends a hello, so the client's read
        /// times out. It is reported as such, with the mismatch named as the likely cause,
        /// rather than being left to hang — which is what this setting existing at all is
        /// worth.
        /// </description></item>
        /// <item><description>
        /// <b>Client off, server on:</b> the server refuses the session and closes. The
        /// client sees a closed connection during the join.
        /// </description></item>
        /// </list>
        /// <para>
        /// A JSON client can never seal — the handshake messages are absent from the JSON
        /// message set on purpose, so key material cannot be rendered into a human-readable
        /// payload — and a server that requires sealing refuses one outright rather than
        /// serving it in the clear.
        /// </para>
        /// </remarks>
        public bool RequireSealedSession { get; set; }

        /// <summary>
        /// Refuse a game server that does not prove its identity with an ADR-25 signature.
        /// Off by default.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Off is not a weaker security posture, it is the only correct default during the
        /// migration: the server and gateway ship the field first, and a client that demanded it
        /// earlier would refuse every live deployment. Turn it on once the backend it talks to
        /// is known to sign.
        /// </para>
        /// <para>
        /// <b>This does not make a plaintext gateway hop safe.</b> With
        /// <see cref="GatewayUseTls"/> off, the identity key itself arrives over a hop an active
        /// attacker controls, so requiring a signature only forces the attacker to sign with the
        /// key they already substituted. The pair that actually authenticates the server is this
        /// flag AND gateway TLS, which is why the result reports the conjunction rather than
        /// either half.
        /// </para>
        /// </remarks>
        public bool RequireServerIdentity { get; set; }

        /// <summary>
        /// Wrap the <b>gateway</b> connection in TLS, because the gateway terminates TLS
        /// itself (ADR-23). Off by default, matching the gateway's own default.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This covers the client↔gateway hop and nothing else. The gameplay hop is sealed
        /// at the message layer instead (<see cref="RequireSealedSession"/>, ADR-22), and
        /// the client↔Nakama meta hop is a third, separate decision made by whatever
        /// Nakama URL the game is configured with — a scheme of <c>http://</c> there is
        /// plaintext no matter what this property says.
        /// </para>
        /// <para>
        /// <b>There is no matching "and skip validation" switch, by design.</b> To reach a
        /// dev gateway holding a self-signed certificate, pin it with
        /// <see cref="GatewayTlsPinnedCertificate"/>; that is stricter than the public
        /// trust store, not looser. See <see cref="TlsOptions"/>.
        /// </para>
        /// <para>
        /// Mismatches, so neither side is a silent no-op: client on / server off means the
        /// handshake fails and <c>ConnectAsync</c> throws, because the gateway answers a
        /// ClientHello with the first bytes of a wire frame. Client off / server on means
        /// the same in reverse — the gateway sees a wire frame where a ClientHello should
        /// be. Neither degrades to cleartext.
        /// </para>
        /// </remarks>
        public bool GatewayUseTls { get; set; }

        /// <summary>
        /// DER bytes of the one certificate the gateway is allowed to present. Null (the
        /// default) means the platform's trust store decides.
        /// </summary>
        /// <remarks>
        /// Ignored unless <see cref="GatewayUseTls"/> is on. Use
        /// <see cref="TlsOptions.FromPem"/> to load a PEM file. This is the supported way
        /// to talk to a self-signed dev gateway.
        /// </remarks>
        public byte[] GatewayTlsPinnedCertificate { get; set; }

        /// <summary>
        /// Name to validate the gateway's certificate against, when it differs from
        /// <see cref="GatewayHost"/>. Empty (the default) means use <c>GatewayHost</c>.
        /// </summary>
        /// <remarks>
        /// For dialling <c>127.0.0.1</c> a certificate issued for a real name. The name
        /// still has to match — this changes which name, not whether.
        /// </remarks>
        public string GatewayTlsTargetHost { get; set; } = string.Empty;

        /// <summary>
        /// Pre-shared key for the <b>gameplay</b> hop's KCP datagram encryption: 64 hex
        /// characters (32 bytes), equal to the game server's <c>TRANSPORT_KEY</c>. Empty (the
        /// default) means plaintext datagrams, which is the dev setting.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Realtime gameplay is KCP/UDP only; this key is read by
        /// <see cref="DefaultTransportFactory"/> when it builds the <see cref="KcpTransport"/>
        /// (<c>RegisterNetworking</c> passes it automatically). It has no effect on the
        /// gateway hop, which is TCP and protected by <see cref="GatewayUseTls"/>.
        /// </para>
        /// <para>
        /// This is kcp-go-compatible AES-CFB with a CRC, i.e. confidentiality against a
        /// passive observer without authentication. Authenticated confidentiality of the
        /// gameplay stream is the sealed session (<see cref="RequireSealedSession"/>, ADR-22).
        /// A key that differs from the server's makes both ends drop every datagram, which is
        /// reported as a KCP/UDP connect timeout naming the key as a possible cause.
        /// </para>
        /// <para>Never log the value.</para>
        /// </remarks>
        public string TransportKey { get; set; } = string.Empty;

        /// <summary>True when <see cref="TransportKey"/> is set.</summary>
        public bool HasTransportKey => !string.IsNullOrWhiteSpace(TransportKey);

        /// <summary>
        /// Builds the <see cref="TlsOptions"/> these settings describe, or null when
        /// <see cref="GatewayUseTls"/> is off.
        /// </summary>
        public TlsOptions BuildGatewayTlsOptions()
        {
            if (!GatewayUseTls)
            {
                return null;
            }

            return new TlsOptions
            {
                TargetHost = GatewayTlsTargetHost,
                PinnedCertificate = GatewayTlsPinnedCertificate,
            };
        }

        /// <summary>
        /// How long to wait for the server's sealed hello before giving up.
        /// </summary>
        /// <remarks>
        /// Separate from <see cref="ConnectTimeout"/> and deliberately short: the server
        /// answers immediately or not at all, since the hello needs no lookup and no I/O.
        /// A long budget here buys nothing and turns the commonest misconfiguration into a
        /// long silence.
        /// </remarks>
        public TimeSpan SealedHandshakeTimeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Budget for one <c>enter_world</c> round trip, separate from
        /// <see cref="ConnectTimeout"/> and deliberately larger than the gateway's
        /// own handler window (18 s against a cold map — it may allocate a server
        /// and wait for it to register before answering).
        /// </summary>
        /// <remarks>
        /// This existed as a bug before it existed as a setting: enter_world used
        /// to run under <see cref="ConnectTimeout"/>'s 10 s, so a cold-map first
        /// join was cancelled client-side at 10 s while succeeding server-side at
        /// ~12 — and the cancellation escaped the join-retry loop, aborting the
        /// whole connect (#54, server side rpg-mmo-server#235).
        /// </remarks>
        public TimeSpan EnterWorldTimeout { get; set; } = TimeSpan.FromSeconds(20);

        /// <summary>
        /// How many times to retry the join. Each attempt re-runs
        /// <c>enter_world</c>, because a join token is single-use with a 30 s TTL
        /// and pinned to one server: replaying one is rejected with
        /// <c>Token already used</c>.
        /// </summary>
        public int JoinAttempts { get; set; } = 3;

        /// <summary>Pause between join attempts, before jitter.</summary>
        public TimeSpan JoinRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>
        /// Upper bound of the random extra added to every retry and reconnect
        /// pause. A fixed delay synchronises a storm: after a server restart every
        /// client observes the close in the same instant, and identical pauses
        /// bring them all back in the same instant too — the reconnect wave the
        /// jitter exists to spread.
        /// </summary>
        public TimeSpan RetryJitter { get; set; } = TimeSpan.FromMilliseconds(500);

        /// <summary>
        /// Reconnect automatically when the session ends with the server's
        /// <c>server_shutdown</c> reason. Requires an <c>IAuthProvider</c> — the
        /// reconnect needs a fresh (or cached-and-still-valid) credential, and only
        /// a provider can answer that without a cold re-auth.
        /// </summary>
        /// <remarks>
        /// The server holds the entity for 30 s after a disconnect precisely so a
        /// client can come back into its own body; until this flag existed nothing
        /// in the package consumed that window (#54). The first round waits a full
        /// backoff pause: a drain reaches every client at once, and an immediate
        /// retry is a synchronized storm.
        /// </remarks>
        public bool ReconnectOnServerShutdown { get; set; } = true;

        /// <summary>
        /// Reconnect automatically when the gameplay socket dies without anyone
        /// choosing it: <see cref="Connection.DisconnectCause.PeerClosed"/>,
        /// <see cref="Connection.DisconnectCause.HeartbeatTimeout"/> and
        /// <see cref="Connection.DisconnectCause.TransportError"/> — the ordinary
        /// mobile disconnections (NAT expiry, Wi-Fi hand-off, app suspend). The
        /// first round is immediate; backoff starts from the second. Requires an
        /// <c>IAuthProvider</c>. Never applies to a user-initiated close, an
        /// eviction, or a protocol fault — see <see cref="ReconnectPolicy"/>. This
        /// setting controls session-loss reconnects only; it does not disable
        /// bounded transient retries during a first connect.
        /// </summary>
        public bool ReconnectOnConnectionLoss { get; set; } = true;

        /// <summary>
        /// Upper bound on reconnect rounds and transient first-connect retries. <see cref="ReconnectBudget"/> is the
        /// bound that normally ends the loop; this one exists so a budget set very
        /// large cannot turn into an unbounded retry.
        /// </summary>
        public int ReconnectAttempts { get; set; } = 12;

        /// <summary>
        /// Base pause of the reconnect backoff, before jitter. Doubles every
        /// round (1 s, 2 s, 4 s, 8 s…) up to <see cref="ReconnectMaxDelay"/>.
        /// </summary>
        /// <remarks>
        /// Was 2 s and linear (2, 4, 6…) before 0.31.0. Exponential with a 1 s base
        /// gets a client whose Wi-Fi blipped back in world in ~1 s instead of ~2 s,
        /// and still spreads a restart storm: the pauses of five rounds sum to 23 s
        /// plus jitter, inside the entity hold.
        /// </remarks>
        public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>Cap on a single backoff pause, before jitter.</summary>
        public TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(8);

        /// <summary>
        /// Total time automatic reconnects or transient first-connect retries may
        /// keep trying, measured from the start of the operation. A round whose pause would end past the budget is not started;
        /// <see cref="NetworkClient.ReconnectFailed"/> fires with a
        /// <see cref="ReconnectExhaustedException"/> instead. Initial-connect
        /// retries rethrow the final underlying failure after logging the count and elapsed time.
        /// </summary>
        /// <remarks>
        /// 60 s. The game server holds a dropped player's entity for 30 s — but
        /// measured from when <em>it</em> notices the drop, not from when the client
        /// does. On a client-side network loss the server's own 30 s heartbeat
        /// timeout runs first, so the hold can end up to ~60 s after the client's
        /// close; on a server freeze or restart the hold does not even start until
        /// the server is back. Measured 2026-09-07 against a game server frozen for
        /// 45 s: a 25 s budget gave up four rounds in, seconds before the server
        /// re-registered, while the hold was still ahead of it. 60 s covers both
        /// shapes; past it the hold is gone anyway and a fresh login is the honest
        /// path. A round that is in flight when the budget expires is allowed to
        /// finish — its timeouts (<see cref="ConnectTimeout"/>,
        /// <see cref="EnterWorldTimeout"/>) bound it, not this. After the budget the
        /// session stays <see cref="NetworkClientState.Ended"/>; a later
        /// <see cref="NetworkClient.ConnectAsync(string, System.Threading.CancellationToken)"/>
        /// joins as a fresh login and, if the hold has expired, into a body rebuilt
        /// from persisted state.
        /// </remarks>
        public TimeSpan ReconnectBudget { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>
        /// How long the client waits for a keyframe before asking again while snapshots
        /// continue to arrive. Must be positive; the default preserves the 2 second retry interval.
        /// </summary>
        public TimeSpan KeyframeRetryInterval
        {
            get => _keyframeRetryInterval;
            set
            {
                if (value <= TimeSpan.Zero)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Keyframe retry interval must be positive.");
                _keyframeRetryInterval = value;
            }
        }

        private TimeSpan _keyframeRetryInterval = TimeSpan.FromMilliseconds(2000);

        /// <summary>
        /// Keep the gateway connection open for the whole session.
        /// </summary>
        /// <remarks>
        /// The gateway is not in the gameplay data path (ADR-3), so the connection
        /// is droppable after <c>enter_world</c> — but eviction
        /// (<c>duplicate_login</c>) is only ever pushed there, and the gateway
        /// destroys the session record when the socket closes. Keeping it costs one
        /// idle socket and a ping every 10 s, and it is the only way the client
        /// learns it was displaced by another login.
        /// </remarks>
        public bool KeepGatewayConnection { get; set; } = true;

        /// <summary>
        /// How the client pauses between join retries and reconnect rounds. The
        /// default is a realtime delay on the player loop, which is right for a
        /// running game. Tests replace it with a synchronous no-op: the EditMode
        /// runner in headless CI can spin coroutine steps without ever pumping the
        /// editor tick that completes a real <c>UniTask.Delay</c>, so a policy test
        /// that crosses one stalls there forever while passing in an interactive
        /// Editor.
        /// </summary>
        public Func<TimeSpan, CancellationToken, UniTask> DelayScheduler { get; set; } =
            (delay, ct) => UniTask.Delay(delay, DelayType.Realtime, PlayerLoopTiming.Update, ct);

        /// <summary>
        /// How a connection waits between heartbeat pings. Separate from
        /// <see cref="DelayScheduler"/> on purpose: tests make that one complete
        /// synchronously, and a heartbeat loop on a synchronous delay would spin.
        /// A test drives the heartbeat by handing back a task it completes itself.
        /// The default is realtime, so a paused or slowed game still answers the
        /// server's liveness check instead of being dropped at 30 s.
        /// </summary>
        public Func<TimeSpan, CancellationToken, UniTask> HeartbeatScheduler { get; set; } =
            (delay, ct) => UniTask.Delay(delay, DelayType.Realtime, PlayerLoopTiming.Update, ct);

        /// <summary>
        /// Monotonic milliseconds for every elapsed-time decision the package makes:
        /// heartbeat age, round-trip time, reconnect budget. Never wall-clock — a
        /// phone that syncs its clock, or a machine that suspends and corrects on
        /// resume, must not look like 30 s of silence. Wall-clock (UTC) is still used
        /// where the protocol carries a timestamp, and only there.
        /// </summary>
        public Func<long> MonotonicClock { get; set; } = MonotonicClockDefault.NowMs;

        /// <summary>
        /// Outbound send queue depth per connection, matching the game server's
        /// bounded channel. When it overflows the oldest frame is dropped: stale
        /// input is worthless, and blocking the caller would stall the frame that
        /// produced it.
        /// </summary>
        public int SendQueueCapacity { get; set; } = 64;

        /// <summary>Maps a supported connection profile onto this instance without changing transport keys or timing.</summary>
        public NetworkSettings ApplyProfile(ConnectionProfileData profile)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }
            if (!profile.IsSchemaSupported)
            {
                throw new ArgumentException(
                    $"Unsupported profile schema version {profile.schemaVersion}; current version is {ConnectionProfileData.CurrentSchemaVersion}.",
                    nameof(profile));
            }

            GatewayHost = profile.gatewayHost;
            GatewayPort = profile.gatewayPort;
            GatewayUseTls = profile.gatewayUseTls;
            GatewayTlsPinnedCertificate = string.IsNullOrEmpty(profile.gatewayTlsPinnedCertificatePem) ? null : TlsOptions.FromPem(profile.gatewayTlsPinnedCertificatePem);
            GatewayTlsTargetHost = profile.gatewayTlsTargetHost;
            RequireSealedSession = profile.requireSealedSession;
            RequireServerIdentity = profile.requireServerIdentity;
            return this;
        }

        /// <summary>Creates settings mapped from a supported connection profile.</summary>
        public static NetworkSettings FromProfile(ConnectionProfileData profile)
        {
            return new NetworkSettings().ApplyProfile(profile);
        }
    }
}
