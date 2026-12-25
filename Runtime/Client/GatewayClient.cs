using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Codec;
using Cuvara.Netcode.Connection;
using Cuvara.Netcode.Diagnostics;
using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Transport;

namespace Cuvara.Netcode.Client
{
    /// <summary>
    /// The first hop: authenticate, then ask for a map server.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The gateway is a redirector, never a gameplay proxy (ADR-3) — nothing after
    /// <c>enter_world</c> goes through it. It is kept connected only so the client
    /// can be told it was evicted, and so the gateway's session record survives (it
    /// destroys the record when the socket closes).
    /// </para>
    /// <para>
    /// The handshake runs frame-by-frame before the loops start, so
    /// <see cref="StartMonitoring"/> must be called after the last
    /// <see cref="EnterWorldAsync"/> — including any retries.
    /// </para>
    /// </remarks>
    public sealed class GatewayClient : IDisposable
    {
        private readonly NetworkSettings _settings;
        private readonly ITransportFactory _transports;
        private readonly IWireCodec _codec;
        private readonly INetLog _log;

        private WireConnection _connection;
        private bool _monitoring;

        public GatewayClient(NetworkSettings settings, ITransportFactory transports, IWireCodec codec, INetLog log)
        {
            _settings = settings;
            _transports = transports;
            _codec = codec;
            _log = log;
        }

        /// <summary>Raised once when the gateway connection ends, however it ends.</summary>
        public event Action<DisconnectInfo> Closed;

        public string UserId { get; private set; } = string.Empty;

        /// <summary>
        /// The wire protocol version the gateway reported on the last successful
        /// authentication. Zero means it advertised none, i.e. it predates the field
        /// and never checked ours — see
        /// <see cref="WireProtocolVersion.IsUnversioned"/>.
        /// </summary>
        public uint GatewayProtocolVersion { get; private set; }

        /// <summary>True once the socket exists, whether or not the loops are running.</summary>
        public bool IsConnected => _connection != null;

        /// <summary>True once the connection has been handed to its loops.</summary>
        public bool IsMonitoring => _monitoring;

        /// <summary>Dials the gateway and authenticates with a JWT.</summary>
        public async UniTask AuthenticateAsync(string jwt, CancellationToken cancellationToken)
        {
            if (_connection != null)
            {
                throw new InvalidOperationException("gateway client is already connected");
            }

            // The gateway hop is TCP (optionally TLS) and never KCP; the gameplay hop is
            // KCP and never TCP. TLS is a property of the gateway deployment, known before the first byte,
            // so the kind is chosen here rather than negotiated. The factory throws if it
            // was asked for TLS without options, instead of handing back cleartext.
            var transport = _transports.Create(
                _settings.GatewayUseTls ? TransportKind.TcpTls : TransportKind.Tcp);
            var connection = new WireConnection("gateway", transport, _codec, _settings, _log);
            _connection = connection;
            connection.Closed += OnClosed;

            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(_settings.ConnectTimeout);

                await transport.ConnectAsync(_settings.GatewayHost, _settings.GatewayPort, timeout.Token);
                await connection.SendFrameAsync(
                    MsgType.Auth,
                    new AuthRequest { Token = jwt, ProtocolVersion = WireProtocolVersion.Current },
                    timeout.Token);

                var frame = await ExpectAsync(connection, MsgType.AuthResp, timeout.Token);
                if (!(frame.Payload is AuthResponse response))
                {
                    throw new NetworkException("gateway sent an auth response we could not decode");
                }

                if (!response.Ok)
                {
                    throw new NetworkException(
                        $"gateway rejected authentication: {response.Error}", response.Error);
                }

                // The gateway ACCEPTED us, so it either agreed with our version or is
                // old enough not to have looked. Those two are worth telling apart,
                // and this reply is the only place either is observable.
                GatewayProtocolVersion = response.ProtocolVersion;
                if (WireProtocolVersion.IsUnversioned(response.ProtocolVersion))
                {
                    // Not an error: the servers' shipping default admits unversioned
                    // peers, and symmetry means we admit an unversioned server too.
                    // Refusing here would make the client the strictest party in the
                    // system and lock a working fleet out of itself. But it IS logged,
                    // because "nobody checked" must never be indistinguishable from
                    // "checked and agreed" — that silence is the whole defect.
                    _log.Warn(
                        "gateway did not advertise a wire protocol version; this client speaks " +
                        WireProtocolVersion.Current +
                        " and the agreement is unverified (the gateway predates the field)");
                }
                else if (!WireProtocolVersion.IsCompatible(response.ProtocolVersion))
                {
                    // Defence in depth: the gateway is supposed to have refused us
                    // already. Reaching here means it accepted a version it does not
                    // itself speak, so the two of us disagree and it did not notice —
                    // exactly the silent-misparse state this mechanism exists to
                    // prevent. Refusing loudly beats proceeding on a known conflict.
                    throw new NetworkException(
                        $"gateway speaks wire protocol version {response.ProtocolVersion}, " +
                        $"this client speaks {WireProtocolVersion.Current}",
                        KickReasons.ProtocolVersionMismatch);
                }

                UserId = response.UserId;
            }

            _log.Info($"authenticated with the gateway as '{UserId}'");
        }

        /// <summary>
        /// Asks for a server hosting <paramref name="mapId"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Call this again for every join attempt. The token it returns is
        /// single-use and expires in 30 s, so a retry that replays one is rejected
        /// with <c>Token already used</c> rather than merely failing again.
        /// </para>
        /// <para>
        /// The request carries <see cref="NetworkSettings.SglId"/> and
        /// <see cref="NetworkSettings.EngineContract"/> (each omitted when empty). A gateway
        /// refusal on either throws a <see cref="NetworkException"/> whose
        /// <see cref="NetworkException.Refusal"/> names it and which carries the client and
        /// server values of both; it is never retried.
        /// </para>
        /// </remarks>
        public UniTask<MapAssignment> EnterWorldAsync(string mapId, CancellationToken cancellationToken) =>
            EnterWorldCoreAsync(mapId, null, null, cancellationToken);

        /// <summary>
        /// Asks for a server for <paramref name="mapId"/> -- or, with a
        /// <paramref name="partyId"/>, a dungeon instance of it -- playing
        /// <paramref name="characterId"/>.
        /// </summary>
        /// <param name="mapId">The map to enter, or the dungeon content to instance.</param>
        /// <param name="partyId">Null or empty for a map; a party id for a dungeon instance.</param>
        /// <param name="characterId">
        /// The roster character to play (ADR-31), or null/empty for the account's default. The
        /// gateway refuses an id that differs from the <c>cid</c> claim of the token this
        /// connection authenticated with, so the auth provider must have minted that token for
        /// the same character.
        /// </param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public UniTask<MapAssignment> EnterWorldAsync(
            string mapId, string partyId, string characterId, CancellationToken cancellationToken) =>
            EnterWorldCoreAsync(mapId, partyId, characterId, cancellationToken);

        /// <summary>
        /// Asks for a DUNGEON INSTANCE of <paramref name="contentId"/> for
        /// <paramref name="partyId"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Every member of the party calls this with the same two arguments and is handed the
        /// SAME address: the instance is keyed by the party, not by the content, so two parties
        /// running the same dungeon get two servers (ADR-26 decision 2).
        /// </para>
        /// <para>
        /// The gateway checks membership against Nakama before it allocates anything. Naming a
        /// party you are not in throws with <c>not a member of that party</c>, and a party that
        /// no longer exists throws with <c>party does not exist</c> -- two distinct messages
        /// because they send a player to different places, and neither is retryable. A Nakama
        /// outage is a THIRD answer and is retryable; do not collapse them.
        /// </para>
        /// <para>
        /// Leaving a dungeon is not a call on this class: it is the ordinary map transfer the
        /// game server already handles, so a party returns home the same way anyone changes map.
        /// </para>
        /// </remarks>
        public UniTask<MapAssignment> EnterDungeonAsync(
            string contentId, string partyId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(partyId))
            {
                // Refusing rather than falling back to a map entry. A caller that lost its
                // party id wants to know, not to be quietly dropped into the open world with
                // its party somewhere else.
                throw new ArgumentException(
                    "a dungeon entry needs a party id; pass one or call EnterWorldAsync for a map",
                    nameof(partyId));
            }

            return EnterWorldCoreAsync(contentId, partyId, null, cancellationToken);
        }

        private async UniTask<MapAssignment> EnterWorldCoreAsync(
            string mapId, string partyId, string characterId, CancellationToken cancellationToken)
        {
            var connection = RequireHandshakeConnection();
            var clientSglId = _settings.SglId ?? string.Empty;
            var clientEngineContract = _settings.EngineContract ?? string.Empty;

            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                // EnterWorldTimeout, not ConnectTimeout: against a cold map the
                // gateway may allocate a server and wait for it to register before
                // answering (its own budget is 18 s). The old 10 s here cancelled a
                // join the gateway was about to complete — see NetworkSettings.
                timeout.CancelAfter(_settings.EnterWorldTimeout);

                await connection.SendFrameAsync(
                    MsgType.EnterWorld,
                    new EnterWorldRequest
                    {
                        MapId = mapId,
                        PartyId = partyId ?? string.Empty,
                        CharacterId = characterId ?? string.Empty,
                        // Empty is sent as nothing at all, in both encodings: the legacy
                        // request, byte for byte.
                        SglId = clientSglId,
                        EngineContract = clientEngineContract,
                    },
                    timeout.Token);

                var frame = await ReceiveAsync(connection, timeout.Token);

                // A failed precondition (expired session, rate limit) comes back as
                // auth_resp, not enter_world_resp — the gateway reuses the response
                // type of the request only for enter_world's own errors.
                if (frame.Type == MsgType.AuthResp && frame.Payload is AuthResponse authError)
                {
                    throw new NetworkException(
                        $"gateway refused enter_world: {authError.Error}", authError.Error);
                }

                if (frame.Type != MsgType.EnterWorldResp || !(frame.Payload is EnterWorldResponse response))
                {
                    throw new NetworkException($"expected enter_world_resp, got {frame.Type}");
                }

                if (SglIdCheck.IsGatewayRefusal(response.Error))
                {
                    // Named, and carrying both ends' SGL id and engine contract, so the
                    // application can say "update your client" instead of "could not join".
                    // Permanent in FailureClassifier: neither the join loop nor a reconnect
                    // asks again, and no game server is dialled.
                    throw SglIdCheck.GatewayRefusal(
                        response.Error,
                        clientSglId,
                        response.ServerSglId,
                        clientEngineContract,
                        response.ServerEngineContract);
                }

                if (!string.IsNullOrEmpty(response.Error))
                {
                    throw new NetworkException(
                        $"gateway could not assign a server: {response.Error}", response.Error);
                }

                if (string.IsNullOrEmpty(response.JoinToken))
                {
                    throw new NetworkException("gateway returned no join token");
                }

                // Fall back to the gateway host rather than a loopback literal: a
                // device talking to a LAN or remote gateway must not be sent to its
                // own loopback when the server advertises a listen-style address.
                var endpoint = NetworkEndpoint.Parse(
                    response.ServerAddr, _settings.GatewayHost, out var normalised);
                // Realtime gameplay is KCP/UDP only. Anything else -- including an empty
                // field, which used to mean TCP -- is a gateway or game server this client
                // cannot play on; refuse it by name rather than dial something else.
                if (!TransportKinds.TryParseGameplay(response.Transport, out var transport, out var transportError))
                {
                    throw new NetworkException(transportError, TransportKinds.UnsupportedGameplayTransport);
                }

                if (normalised)
                {
                    _log.Warn(
                        $"game server advertised '{response.ServerAddr}', which carries no dialable " +
                        $"host; falling back to the gateway host and dialing {endpoint}. The server " +
                        "is misconfigured — set GAMESERVER_PUBLIC_ADDR to a host:port the client can " +
                        "reach. This fallback is only correct while the game server and the gateway " +
                        "share a host.");
                }

                _log.Info($"map '{mapId}' assigned to {endpoint} over KCP/UDP");
                // The hop is authenticated exactly when it is TLS: the transport has no
                // accept-anything mode -- TlsOptions either pins a certificate or falls through
                // to platform validation -- so there is no third state where the flag would be
                // true over a connection nobody checked.
                return new MapAssignment(
                    endpoint, response.JoinToken, transport,
                    response.ServerPublicKey,
                    _settings.GatewayUseTls);
            }
        }

        /// <summary>
        /// Hands the gateway socket to the read/write/heartbeat loops, or closes it,
        /// according to <see cref="NetworkSettings.KeepGatewayConnection"/>. No
        /// further handshake calls are legal afterwards.
        /// </summary>
        public void StartMonitoring()
        {
            var connection = _connection;
            if (connection == null || _monitoring)
            {
                return;
            }

            if (!_settings.KeepGatewayConnection)
            {
                _log.Info("dropping the gateway connection; eviction notices will not be seen");
                connection.Leave();
                return;
            }

            _monitoring = true;
            connection.Start();
        }

        public void Close()
        {
            _connection?.Leave();
        }

        public void Dispose()
        {
            var connection = _connection;
            _connection = null;
            if (connection != null)
            {
                connection.Closed -= OnClosed;
                connection.Dispose();
            }
        }

        private void OnClosed(DisconnectInfo info)
        {
            _log.Info($"gateway connection closed: {info}");
            Closed?.Invoke(info);
        }

        private WireConnection RequireHandshakeConnection()
        {
            if (_connection == null)
            {
                throw new InvalidOperationException("authenticate with the gateway first");
            }

            if (_monitoring)
            {
                throw new InvalidOperationException(
                    "the gateway connection is already running its loops; enter_world must precede StartMonitoring");
            }

            return _connection;
        }

        private static async UniTask<WireFrame> ExpectAsync(WireConnection connection, MsgType expected,
            CancellationToken cancellationToken)
        {
            var frame = await ReceiveAsync(connection, cancellationToken);
            if (frame.Type != expected)
            {
                throw new NetworkException($"expected {expected}, got {frame.Type}");
            }

            return frame;
        }

        private static async UniTask<WireFrame> ReceiveAsync(WireConnection connection,
            CancellationToken cancellationToken)
        {
            while (true)
            {
                var frame = await connection.ReceiveFrameAsync(cancellationToken);
                if (frame == null)
                {
                    throw new NetworkException("gateway closed the connection during the handshake");
                }

                var value = frame.Value;

                // The gateway pings on its own initiative from the moment the socket
                // is accepted, so a heartbeat can land in the middle of a handshake.
                // Answer it and keep waiting for the frame we came for.
                if (value.Type == MsgType.Ping)
                {
                    var ping = value.Payload as PingMessage;
                    await connection.SendFrameAsync(MsgType.Pong, new PongMessage
                    {
                        Timestamp = ping?.Timestamp ?? 0L,
                        ServerTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    }, cancellationToken);
                    continue;
                }

                if (value.Type == MsgType.Pong)
                {
                    continue;
                }

                if (value.Type == MsgType.Kick || value.Type == MsgType.Disconnect)
                {
                    var reason = value.Payload is KickMessage kick
                        ? kick.Reason
                        : (value.Payload as DisconnectMessage)?.Reason ?? string.Empty;
                    throw new NetworkException($"gateway evicted the connection: {reason}", reason);
                }

                return value;
            }
        }
    }
}
