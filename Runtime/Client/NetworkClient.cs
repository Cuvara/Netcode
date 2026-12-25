using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Auth;
using Cuvara.Netcode.Codec;
using Cuvara.Netcode.Connection;
using Cuvara.Netcode.Diagnostics;
using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.Transport;
using Cuvara.Netcode.World;

namespace Cuvara.Netcode.Client
{
    /// <summary>
    /// Drives the two-hop connection: gateway for auth and map assignment, then the
    /// game server directly for gameplay.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The two connections have different lifetimes on purpose. The gateway one is
    /// only needed to get a join token, and is kept afterwards solely so an eviction
    /// can be delivered; the game-server one is the session. Losing the gateway
    /// connection does not end the session, and losing the session does not
    /// invalidate the gateway one.
    /// </para>
    /// <para>
    /// A join retry re-runs <c>enter_world</c> rather than re-sending the token.
    /// Join tokens are single-use with a 30 s TTL and are pinned to one server, so a
    /// replay is rejected as already used — which would turn a transient failure
    /// into a permanent one.
    /// </para>
    /// <para>
    /// <b>One operation at a time.</b> Every connect, reconnect round, transfer and
    /// disconnect starts a new <i>operation generation</i>. An async step that
    /// resumes after its generation was superseded — the user cancelled and logged
    /// in again, a reconnect round was overtaken by a transfer — discards its
    /// result and throws <see cref="OperationCanceledException"/> instead of
    /// touching state. Connections are owned by the operation that dials them until
    /// the join lands; a failure or cancel at any step disposes both hops before
    /// the exception leaves, so <see cref="State"/> always matches what is
    /// actually connected.
    /// </para>
    /// <para>
    /// <b>Recovery.</b> When the gameplay socket ends, <see cref="ReconnectPolicy"/>
    /// decides whether to come back (a plain drop, a heartbeat timeout, a server
    /// drain) or stay down (the user left, an eviction, a protocol fault). A
    /// reconnect re-authenticates through the <see cref="IAuthProvider"/> every
    /// round — the old join token was consumed by the original join — with
    /// exponential backoff and jitter inside <see cref="NetworkSettings.ReconnectBudget"/>,
    /// sized to the server's 30 s entity hold.
    /// </para>
    /// </remarks>
    public sealed class NetworkClient : IDisposable
    {
        private readonly NetworkSettings _settings;
        private ITransportFactory _transports;
        private int _reconnectAttempts;
        private readonly IWireCodec _codec;
        private readonly INetLog _log;
        private readonly IAuthProvider _auth;

        private GatewayClient _gateway;
        private GameSessionClient _session;

        // Operation generation. Incremented by every public entry point that
        // changes what the client is connected to; captured by each async flow
        // and checked after every await. A stale flow may only dispose what it
        // created itself.
        private int _generation;

        // The reconnect loop's own cancellation, chained to the generation: a new
        // operation cancels it, and it cancels itself when it gives up.
        private CancellationTokenSource _reconnectCts;

        // _lastMapId is what a reconnect rejoins; _userClosed distinguishes "the
        // user left" from "the server left"; _evicted records a gateway
        // duplicate_login so the session close that follows is never retried.
        private string _lastMapId;

        // _lastPartyId is what makes a reconnect land back in the INSTANCE rather than in a
        // map. Without it a dropped dungeon player reconnects with an empty party id, and the
        // gateway reads that as "a map server for content id dungeon_01" -- a map that does
        // not exist, so the rejoin fails; and if such a map ever did exist, the player would
        // silently reappear in the open world while their party carried on without them.
        private string _lastPartyId;

        // The character the committed session joined as, so a reconnect rejoins as the SAME
        // character even if CharacterId has been changed since for the next connect.
        private string _lastCharacterId;
        private volatile bool _userClosed;
        private volatile bool _evicted;
        private readonly Random _jitter = new Random();

        public NetworkClient(NetworkSettings settings, ITransportFactory transports, IWireCodec codec, INetLog log,
            IAuthProvider auth = null)
        {
            _settings = settings;
            _transports = transports;
            _codec = codec;
            _log = log;
            _auth = auth;
        }

        /// <summary>Every snapshot that resolved, in arrival order.</summary>
        public event Action<ResolvedSnapshot> SnapshotReceived;

        /// <summary>Raised once when the gameplay connection ends.</summary>
        public event Action<DisconnectInfo> SessionClosed;

        /// <summary>
        /// Every <see cref="Protocol.Messages.CommandResult"/> from the current session, after
        /// the awaiting <see cref="SendCommandAsync"/> was completed with it. See
        /// <see cref="GameSessionClient.CommandResultReceived"/>.
        /// </summary>
        public event Action<Protocol.Messages.CommandResult> CommandResultReceived;

        /// <summary>
        /// Every unsolicited <see cref="Protocol.Messages.ServerPush"/> from the current session
        /// (protocol version 3). Survives reconnects and transfers: it is re-wired to each new
        /// session.
        /// </summary>
        public event Action<Protocol.Messages.ServerPush> ServerPushReceived;

        /// <summary>
        /// Raised before each retry round (1-based attempt number), after its
        /// backoff pause. Fires for automatic reconnects and transient first-connect
        /// retries, including connects supplied with a JWT directly.
        /// </summary>
        public event Action<int> ReconnectAttemptStarted;

        /// <summary>
        /// Raised when a retry round is scheduled, before its pause, with the
        /// attempt number, the round cap and the pause length. Fires for automatic
        /// reconnects and transient first-connect retries while the client is
        /// Authenticating, so an overlay can show retry progress.
        /// </summary>
        public event Action<ReconnectionProgress> ReconnectProgress;

        /// <summary>Raised once when an automatic reconnect lands back in world.</summary>
        public event Action Reconnected;

        /// <summary>
        /// Raised once when the automatic reconnect gave up: the budget or round
        /// cap ran out (<see cref="ReconnectExhaustedException"/>), a round hit a
        /// permanent refusal, or the account was evicted meanwhile. The session
        /// stays <see cref="NetworkClientState.Ended"/>; the caller decides what a
        /// player sees next.
        /// </summary>
        public event Action<Exception> ReconnectFailed;

        /// <summary>
        /// Raised once when the gateway connection ends. A
        /// <see cref="DisconnectCause.Kicked"/> here is the eviction signal
        /// (<c>duplicate_login</c> today) and means this account is now playing
        /// elsewhere. Any other cause leaves the session untouched — the gateway
        /// is not in the gameplay path (ADR-3) — and is <i>not</i> retried in
        /// place: re-authenticating while the game session is alive would
        /// supersede our own login and get that session kicked. The gateway link
        /// is re-established by the next connect, reconnect or transfer.
        /// </summary>
        public event Action<DisconnectInfo> GatewayClosed;

        /// <summary>Fired on state change. Carries only the new state (legacy).</summary>
        public event Action<NetworkClientState> StateChanged;

        /// <summary>
        /// Fired on state change with full context: previous state, new state, and reason.
        /// Prefer this over <see cref="StateChanged"/> for new code.
        /// </summary>
        public event Action<ConnectionStateChangedEvent> ConnectionStateChanged;

        private NetworkClientState _state = NetworkClientState.Disconnected;
        private string _lastTransitionReason = "";

        public NetworkClientState State
        {
            get => _state;
            private set
            {
                if (_state == value)
                {
                    _lastTransitionReason = "";
                    return;
                }

                var previous = _state;
                _state = value;
                var reason = _lastTransitionReason;
                _lastTransitionReason = "";
                InvokeSafely(StateChanged, value, nameof(StateChanged));
                InvokeSafely(ConnectionStateChanged, new ConnectionStateChangedEvent(previous, value, reason), nameof(ConnectionStateChanged));
            }
        }

        private void SetState(NetworkClientState value, string reason)
        {
            _lastTransitionReason = reason ?? "";
            State = value;
        }

        /// <summary>The gameplay connection, or null before a successful join.</summary>
        public GameSessionClient Session => _session;

        /// <summary>True while the automatic reconnect loop is running.</summary>
        public bool IsReconnecting => _reconnectCts != null;

        /// <summary>
        /// Authoritative world state, rebuilt from the snapshot stream by
        /// <c>Shared.GameLogic.Systems.SnapshotMerger</c>. Already merged by the time
        /// <see cref="SnapshotReceived"/> fires, so a subscriber can read either the
        /// delta it was handed or the whole world.
        /// </summary>
        public WorldState World { get; } = new WorldState();

        public string UserId => _session?.UserId ?? _gateway?.UserId ?? string.Empty;

        /// <summary>
        /// The game server's simulation tick rate in Hz, from its join response. Zero
        /// until joined, and zero from a server that does not advertise one — in both
        /// cases the caller must fall back to a configured default rather than treating
        /// zero as a rate.
        /// </summary>
        public uint TickRate => _session?.TickRate ?? 0u;

        /// <summary>
        /// True when an <see cref="IAuthProvider"/> was supplied, so
        /// <see cref="ConnectAsync(string, CancellationToken)"/> can be used.
        /// </summary>
        /// <remarks>
        /// Lets a caller choose the real auth path when one is wired up and fall back to
        /// a development credential when it is not, without provoking an exception to
        /// find out which it is.
        /// </remarks>
        public bool HasAuthProvider => _auth != null;

        /// <summary>The map id the client is currently on, or was last on.</summary>
        public string CurrentMapId => _lastMapId;

        /// <summary>
        /// The roster character the NEXT connect, dungeon entry or map transfer asks for
        /// (ADR-31, protocol version 3). Null or empty means the account's default character --
        /// the behaviour of every client predating character slots.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The gateway does not trust this: it must equal the <c>cid</c> claim of the gateway
        /// token, which Nakama mints after checking the account owns the character. So whatever
        /// supplies the JWT -- the <see cref="IAuthProvider"/>, or the caller of the JWT
        /// overloads -- must request its token for the same character, or entry is refused.
        /// </para>
        /// <para>
        /// An automatic reconnect ignores later changes to this and rejoins as the character
        /// the lost session was playing.
        /// </para>
        /// </remarks>
        public string CharacterId { get; set; }

        /// <summary>
        /// The character the current session plays, as the game server echoed it
        /// (<see cref="GameSessionClient.CharacterId"/>). Empty before a join and from a server
        /// predating character slots.
        /// </summary>
        public string ActiveCharacterId => _session?.CharacterId ?? string.Empty;

        /// <summary>
        /// The wire protocol version the current game server echoed on join; 0 before a join or
        /// from an unversioned server. 3 enables the command channel and 3D prediction.
        /// </summary>
        public uint ServerProtocolVersion => _session?.ServerProtocolVersion ?? 0u;

        /// <summary>
        /// The Shared.GameLogic content id the current game server echoed on join
        /// (<see cref="GameSessionClient.ServerSglId"/>). Empty before a join and from a server
        /// that does not advertise one, in which case <see cref="NetworkSettings.SglId"/> was
        /// never checked.
        /// </summary>
        public string ServerSglId => _session?.ServerSglId ?? string.Empty;

        /// <summary>
        /// Sends one gameplay command on the current session's command channel (ADR-30). See
        /// <see cref="GameSessionClient.SendCommandAsync"/>: completes with the server's result,
        /// or with a <see cref="CommandChannelErrors"/> name when there is no session
        /// (<see cref="CommandChannelErrors.NotConnected"/>), the server is older than protocol 3,
        /// or the session ends -- including a reconnect -- while the command is in flight.
        /// </summary>
        public UniTask<Protocol.Messages.CommandResult> SendCommandAsync(
            uint opcode, byte[] payload, CancellationToken cancellationToken = default)
        {
            var session = _session;
            if (session == null)
            {
                if (opcode == 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(opcode), "opcode 0 means \"not sent\" on the wire and the server refuses it");
                }

                return UniTask.FromResult(
                    CommandCorrelator.LocalFailure(0, CommandChannelErrors.NotConnected));
            }

            return session.SendCommandAsync(opcode, payload, cancellationToken);
        }

        /// <summary>
        /// The operation generation: incremented by every public entry point that changes what
        /// the client is connected to (<see cref="ConnectAsync(string, CancellationToken)"/>,
        /// <see cref="TransferToMapAsync"/>, <see cref="Disconnect"/>, <see cref="Dispose"/>).
        /// An in-flight flow whose captured generation no longer matches this value is stale and
        /// may only dispose what it created. Read-only diagnostics — a reconnect overlay shows it
        /// so a "state went back to InWorld" can be told apart from "a new session started".
        /// </summary>
        public int Generation => _generation;

        /// <summary>
        /// Snapshot of every link counter the client keeps. Allocates nothing; call it from the
        /// main thread as often as needed. Session-scoped fields are 0 without a session; see
        /// <see cref="NetworkClientDiagnostics"/> for what each field counts.
        /// </summary>
        public NetworkClientDiagnostics GetDiagnostics()
        {
            var session = _session;
            if (session == null)
            {
                return new NetworkClientDiagnostics(
                    State, _generation, 0u, 0L, 0u, 0L, 0, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L,
                    World.StaleSnapshotsDropped, 0L, 0L, 0L, 0L, 0, _reconnectAttempts);
            }

            var kcp = session.Kcp;
            return new NetworkClientDiagnostics(
                State, _generation, session.ServerProtocolVersion, session.RoundTripMs,
                kcp?.RtoMs ?? 0u, kcp?.AwakeSilentMs ?? 0L, kcp?.PendingSendSegments ?? 0,
                kcp?.DatagramsReceived ?? 0L, kcp?.DatagramsRejected ?? 0L,
                session.FramesReceived, session.FramesSent, session.BytesReceived, session.BytesSent,
                session.SendQueueDrops, session.ResyncRequests, World.StaleSnapshotsDropped,
                session.UnresolvedSnapshots, session.SnapshotsReceived, session.ServerTick, session.AckTick,
                session.PendingCommandCount, _reconnectAttempts, session.ServerSglId);
        }

        /// <summary>
        /// The transport factory new connections are built from. Read-only view for tools that
        /// want to wrap it; see <see cref="DecorateTransports"/>.
        /// </summary>
        public ITransportFactory TransportFactory => _transports;

        /// <summary>
        /// Replaces the transport factory with <c>decorator(current)</c>. Sessions created from
        /// now on (the next join and every reconnect after it) use the result; an open session
        /// is not touched. This is the supported hook for a test tap, a fault injector or a
        /// byte counter: wrap the transports it creates and implement
        /// <see cref="ITransportDecorator"/> (and <see cref="IFlushableTransport"/> if the inner
        /// transport has it) so netcode's own diagnostics still see the transport underneath.
        /// </summary>
        /// <exception cref="ArgumentNullException">The decorator is null or returns null.</exception>
        public void DecorateTransports(Func<ITransportFactory, ITransportFactory> decorator)
        {
            if (decorator == null)
            {
                throw new ArgumentNullException(nameof(decorator));
            }

            _transports = decorator(_transports)
                ?? throw new ArgumentNullException(nameof(decorator), "the decorator returned null");
        }

        // ─────────────────────────── public operations ───────────────────────────

        /// <summary>
        /// Connects using the <see cref="IAuthProvider"/> registered via DI.
        /// Throws <see cref="InvalidOperationException"/> if no provider was injected.
        /// </summary>
        /// <remarks>
        /// Supersedes any operation in flight — an earlier connect still dialing, a
        /// reconnect loop — which then completes with
        /// <see cref="OperationCanceledException"/> without touching state.
        /// </remarks>
        public UniTask ConnectAsync(string mapId, CancellationToken cancellationToken)
        {
            RequireAuthProvider("the ConnectAsync(jwt, mapId, ct) overload");
            var generation = BeginOperation(userClosed: false);
            return RunConnectAsync(generation, null, mapId, null, CharacterId, cancellationToken, inReconnect: false);
        }

        /// <summary>
        /// Runs both hops into a DUNGEON INSTANCE of <paramref name="contentId"/> for
        /// <paramref name="partyId"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Every member of the party calls this with the same two arguments and lands on the
        /// same server: the instance is keyed by the party, not by the content (ADR-26).
        /// </para>
        /// <para>
        /// The party id is remembered, so an automatic reconnect re-enters the SAME instance.
        /// A reconnect that forgot it would ask for a map named after the dungeon content --
        /// which does not exist, so the rejoin fails, and if it ever did exist the player
        /// would reappear in the open world while their party carried on without them.
        /// </para>
        /// <para>
        /// Leaving is <see cref="TransferToMapAsync"/> to the origin map, the path that
        /// already exists; there is no LeaveDungeon call to forget to make.
        /// </para>
        /// </remarks>
        public UniTask ConnectToDungeonAsync(string contentId, string partyId, CancellationToken cancellationToken)
        {
            RequireAuthProvider("dungeon entry");
            if (string.IsNullOrEmpty(partyId))
            {
                throw new ArgumentException(
                    "a dungeon entry needs a party id; pass one or call ConnectAsync for a map",
                    nameof(partyId));
            }

            var generation = BeginOperation(userClosed: false);
            return RunConnectAsync(generation, null, contentId, partyId, CharacterId, cancellationToken, inReconnect: false);
        }

        /// <summary>
        /// Enters a dungeon instance with a caller-supplied JWT, the dungeon counterpart of
        /// <see cref="ConnectAsync(string,string,CancellationToken)"/>.
        /// </summary>
        /// <remarks>
        /// Present for the same reason the map overload is: a caller that already holds a token
        /// should not be forced to install an auth provider. Without it, every harness and probe
        /// that drives a dungeon entry has to fake a provider, which is machinery in the way of
        /// the thing being tested.
        /// </remarks>
        public UniTask ConnectToDungeonAsync(
            string jwt, string contentId, string partyId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(jwt))
            {
                throw new ArgumentException("jwt must not be empty", nameof(jwt));
            }
            if (string.IsNullOrEmpty(partyId))
            {
                throw new ArgumentException(
                    "a dungeon entry needs a party id; pass one or call ConnectAsync for a map",
                    nameof(partyId));
            }

            var generation = BeginOperation(userClosed: false);
            return RunConnectAsync(generation, jwt, contentId, partyId, CharacterId, cancellationToken, inReconnect: false);
        }

        /// <summary>
        /// Runs both hops with a caller-supplied JWT. Throws <see cref="NetworkException"/>
        /// if either server refuses, after exhausting <see cref="NetworkSettings.JoinAttempts"/>.
        /// On any failure or cancel both hops are closed before the exception leaves.
        /// </summary>
        public UniTask ConnectAsync(string jwt, string mapId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(jwt))
            {
                throw new ArgumentException("jwt must not be empty", nameof(jwt));
            }

            var generation = BeginOperation(userClosed: false);
            return RunConnectAsync(generation, jwt, mapId, null, CharacterId, cancellationToken, inReconnect: false);
        }

        /// <summary>
        /// Transfers to a different map. Leaves the current game server cleanly,
        /// re-authenticates through the gateway, and joins the new map's server.
        /// </summary>
        public UniTask TransferToMapAsync(string mapId, CancellationToken cancellationToken)
        {
            RequireAuthProvider("map transfer");
            if (string.IsNullOrEmpty(mapId))
            {
                throw new ArgumentException("mapId must not be empty", nameof(mapId));
            }

            _log.Info($"transferring to map '{mapId}'");
            var generation = BeginOperation(userClosed: false, leavePolitely: true);
            SetState(NetworkClientState.Transferring, "transfer");
            // null party id on purpose: a transfer is how a party LEAVES its instance, so it
            // must also clear what a later reconnect would rejoin. Passing the current party
            // here would send a disconnected player back into the dungeon they just left.
            return RunConnectAsync(generation, null, mapId, null, CharacterId, cancellationToken, inReconnect: false);
        }

        /// <summary>Leaves the world and drops both connections. Never reconnects.</summary>
        public void Disconnect()
        {
            // The user chose to leave: no close that follows from this is the
            // server's doing, so the automatic reconnect must not fire.
            BeginOperation(userClosed: true, leavePolitely: true);
            SetState(NetworkClientState.Ended, "user");
        }

        /// <summary>
        /// Drops both connections. Leaves politely when connected, like <see cref="Disconnect"/>:
        /// a scope disposed on <c>Application.Quit</c> reaches here without a prior
        /// <c>Disconnect</c>, and the disconnect frame is written before this returns because the
        /// player loop does not run again to send it (Netcode #182). Safe after
        /// <see cref="Disconnect"/>: nothing is connected by then, so no second frame is sent.
        /// </summary>
        public void Dispose()
        {
            BeginOperation(userClosed: true, leavePolitely: true);
            SetState(NetworkClientState.Disconnected, "disposed");
        }

        // ─────────────────────────── the connect flow ───────────────────────────

        /// <summary>
        /// Starts a new operation generation: cancels the reconnect loop, drops
        /// whatever is connected, and returns the generation the caller runs under.
        /// Everything that used to be connected is gone when this returns.
        /// </summary>
        private int BeginOperation(bool userClosed, bool leavePolitely = false)
        {
            var generation = ++_generation;
            _userClosed = userClosed;
            CancelReconnect();

            if (leavePolitely)
            {
                // A polite disconnect frame first, so the server saves and releases
                // the entity now rather than at the end of its 30 s hold.
                _session?.Leave();
                _gateway?.Close();
            }

            TeardownConnections();
            return generation;
        }

        private async UniTask RunConnectAsync(int generation, string jwt, string mapId, string partyId,
            string characterId, CancellationToken ct, bool inReconnect)
        {
            // Nothing from a previous session survives a new join: entity ids are
            // only meaningful within one game server's world.
            World.Reset();
            _evicted = false;

            GatewayClient gateway = null;
            GameSessionClient session = null;
            var committed = false;

            try
            {
                SetState(NetworkClientState.Authenticating, "");

                if (jwt == null)
                {
                    // Inside the try: a provider that throws or is cancelled must
                    // leave the same canonical state as a refused auth does.
                    jwt = await _auth.GetJwtAsync(ct);
                    Guard(generation, ct);
                }

                gateway = await AuthenticateGatewayWithRetryAsync(jwt, generation, ct, inReconnect);

                NetworkException lastFailure = null;
                var attempts = Math.Max(1, _settings.JoinAttempts);

                for (var attempt = 1; attempt <= attempts; attempt++)
                {
                    try
                    {
                        // Inside the try, so a refused assignment consumes an attempt
                        // like a refused join does: the gateway types "server is
                        // starting, retry shortly" as retryable and its single-flight
                        // allocation ASSUMES the client retries (#54).
                        SetState(NetworkClientState.Assigning, "");
                        // One call, two meanings, decided by the party id -- the same shape
                        // the wire has (ADR-26 decision 1). A null party id is a map entry and
                        // produces exactly the bytes a pre-party client produced.
                        // The character rides along on either kind of entry (ADR-31); empty is the
                        // account's default and produces the pre-slot bytes.
                        var assignment = await gateway.EnterWorldAsync(
                            mapId, string.IsNullOrEmpty(partyId) ? null : partyId, characterId, ct);
                        Guard(generation, ct);

                        session = new GameSessionClient(_settings, _transports, _codec, _log);
                        session.SnapshotReceived += OnSnapshot;
                        session.CommandResultReceived += OnCommandResult;
                        session.ServerPushReceived += OnServerPush;

                        SetState(NetworkClientState.Joining, "");
                        await session.JoinAsync(assignment, ct);
                        Guard(generation, ct);

                        if (!session.IsConnected)
                        {
                            // The loops started inside JoinAsync and the server ended
                            // the link before we got here. Not a join that succeeded:
                            // one more attempt, through a fresh enter_world.
                            throw new NetworkException(
                                $"game server closed the connection right after the join: {session.CloseInfo}");
                        }

                        // Commit: from here the connections belong to the client, and
                        // only now does a close on this session reach the policy.
                        _gateway = gateway;
                        _session = session;
                        _lastMapId = mapId;
                        // Recorded together, so a reconnect cannot rejoin one without the
                        // other. TransferToMapAsync passes null and therefore clears it --
                        // which is exactly right, because a transfer is how a party LEAVES
                        // its instance.
                        _lastPartyId = partyId;
                        _lastCharacterId = characterId;
                        committed = true;
                        session.Closed += OnSessionClosed;
                        SetState(NetworkClientState.InWorld, "");
                        gateway.StartMonitoring();
                        return;
                    }
                    catch (NetworkException ex)
                    {
                        DropFailedSession(session);
                        session = null;
                        lastFailure = ex;

                        // A precondition refusal (expired session, rate limit, bad
                        // token) cannot be fixed by asking again on this connection:
                        // retrying it burns the remaining attempts against a terminal
                        // answer and hides the real error under "could not join".
                        if (!IsRetryable(ex))
                        {
                            throw;
                        }

                        _log.Warn($"join attempt {attempt}/{attempts} failed: {ex.Message}");
                    }

                    if (attempt < attempts)
                    {
                        await _settings.DelayScheduler(WithJitter(_settings.JoinRetryDelay), ct);
                        Guard(generation, ct);
                    }
                }

                throw lastFailure ?? new NetworkException("could not join a game server");
            }
            finally
            {
                if (!committed)
                {
                    // Ownership never transferred: whatever this operation dialed is
                    // its own to close, whether it failed, was cancelled, or was
                    // superseded by a newer generation. A superseded flow must not
                    // touch shared state — the newer operation owns that now.
                    DropFailedSession(session);
                    if (gateway != null)
                    {
                        gateway.Closed -= OnGatewayClosed;
                        gateway.Dispose();
                    }

                    if (generation == _generation && !inReconnect)
                    {
                        // A reconnect round leaves the state to its loop, which goes
                        // back to Reconnecting or on to Ended without a flicker.
                        SetState(NetworkClientState.Disconnected, ct.IsCancellationRequested ? "cancelled" : "failed");
                    }
                }
            }
        }

        private async UniTask<GatewayClient> AuthenticateGatewayWithRetryAsync(
            string jwt, int generation, CancellationToken ct, bool inReconnect)
        {
            var maxAttempts = inReconnect ? 1 : Math.Max(1, _settings.ReconnectAttempts);
            var startedMs = _settings.MonotonicClock();
            Exception lastFailure = null;

            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                Guard(generation, ct);
                var gateway = new GatewayClient(_settings, _transports, _codec, _log);
                gateway.Closed += OnGatewayClosed;
                try
                {
                    await gateway.AuthenticateAsync(jwt, ct);
                    Guard(generation, ct);
                    return gateway;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested || generation != _generation)
                {
                    gateway.Closed -= OnGatewayClosed;
                    gateway.Dispose();
                    throw;
                }
                catch (Exception ex)
                {
                    gateway.Closed -= OnGatewayClosed;
                    gateway.Dispose();
                    lastFailure = ex;

                    if (inReconnect || !ReconnectPolicy.ShouldRetryInitialConnect(ex))
                    {
                        throw;
                    }

                    if (attempt >= maxAttempts)
                    {
                        LogInitialConnectExhausted(attempt, startedMs, ex, "attempt cap");
                        throw;
                    }

                    var pause = WithJitter(ReconnectPolicy.Backoff(
                        attempt, _settings.ReconnectDelay, _settings.ReconnectMaxDelay));
                    var elapsedMs = _settings.MonotonicClock() - startedMs;
                    if (elapsedMs + (long)pause.TotalMilliseconds > _settings.ReconnectBudget.TotalMilliseconds)
                    {
                        LogInitialConnectExhausted(attempt, startedMs, ex, "budget");
                        throw;
                    }

                    _log.Warn($"initial gateway attempt {attempt}/{maxAttempts} failed: {ex.Message}");
                    InvokeSafely(ReconnectProgress,
                        new ReconnectionProgress(attempt + 1, maxAttempts, (float)pause.TotalSeconds),
                        nameof(ReconnectProgress));
                    if (pause > TimeSpan.Zero)
                    {
                        await _settings.DelayScheduler(pause, ct);
                    }

                    Guard(generation, ct);
                    _reconnectAttempts++;
                    InvokeSafely(ReconnectAttemptStarted, attempt + 1, nameof(ReconnectAttemptStarted));
                }
            }

            throw lastFailure ?? new TransportException("initial gateway authentication failed");
        }

        private void LogInitialConnectExhausted(int attempts, long startedMs, Exception failure, string reason)
        {
            var elapsed = TimeSpan.FromMilliseconds(_settings.MonotonicClock() - startedMs);
            _log.Warn($"initial gateway retries exhausted after {attempts} attempt(s) and {elapsed.TotalMilliseconds:F0} ms ({reason}): {failure.Message}");
        }

        /// <summary>
        /// After every await: the caller's token first, then the generation. A
        /// stale completion — cancel-then-reconnect, or a newer operation — must
        /// not flip state, so it leaves through the same exception a cancel does.
        /// </summary>
        private void Guard(int generation, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (generation != _generation)
            {
                throw new OperationCanceledException("superseded by a newer connect, transfer or disconnect");
            }
        }

        private void RequireAuthProvider(string alternative)
        {
            if (_auth == null)
            {
                throw new InvalidOperationException(
                    $"No IAuthProvider registered. Either register one in the container or use {alternative}.");
            }
        }

        /// <summary>
        /// Whether asking again can change the answer. The retryable set is the
        /// gateway's, not ours: it types transient assignment refusals with these
        /// exact strings and its allocation flow assumes the client comes back.
        /// Anything unrecognised is treated as retryable too — the server's error
        /// set is the server's to extend, and wrongly retrying a terminal error
        /// costs a few seconds where wrongly aborting a transient one costs the
        /// connect.
        /// </summary>
        internal static bool IsRetryable(NetworkException ex)
        {
            return FailureClassifier.IsRetryableByJoinLoop(FailureClassifier.Classify(ex));
        }

        private void DropFailedSession(GameSessionClient session)
        {
            if (session == null)
            {
                return;
            }

            session.SnapshotReceived -= OnSnapshot;
            session.CommandResultReceived -= OnCommandResult;
            session.ServerPushReceived -= OnServerPush;
            session.Closed -= OnSessionClosed;
            session.Dispose();
        }

        private TimeSpan WithJitter(TimeSpan baseDelay)
        {
            var jitterMs = _settings.RetryJitter.TotalMilliseconds;
            if (jitterMs <= 0)
            {
                return baseDelay;
            }

            return baseDelay + TimeSpan.FromMilliseconds(_jitter.NextDouble() * jitterMs);
        }

        private void CancelReconnect()
        {
            var cts = _reconnectCts;
            _reconnectCts = null;
            if (cts != null)
            {
                cts.Cancel();
                cts.Dispose();
            }
        }

        private void TeardownConnections()
        {
            var session = _session;
            _session = null;
            if (session != null)
            {
                session.SnapshotReceived -= OnSnapshot;
                session.CommandResultReceived -= OnCommandResult;
                session.ServerPushReceived -= OnServerPush;
                session.Closed -= OnSessionClosed;
                // Fails every command still in flight with ConnectionClosed.
                session.Dispose();
            }

            var gateway = _gateway;
            _gateway = null;
            if (gateway != null)
            {
                gateway.Closed -= OnGatewayClosed;
                gateway.Dispose();
            }
        }

        // ─────────────────────────── session events ───────────────────────────

        private void OnSnapshot(ResolvedSnapshot snapshot)
        {
            // Merge before publishing: the shared merger is the single definition of
            // how a keyframe/delta stream becomes world state (ADR-10), and a
            // subscriber that reads World during the callback must see this snapshot
            // already applied.
            World.Apply(snapshot);
            InvokeSafely(SnapshotReceived, snapshot, nameof(SnapshotReceived));
        }

        private void OnCommandResult(Protocol.Messages.CommandResult result) =>
            InvokeSafely(CommandResultReceived, result, nameof(CommandResultReceived));

        private void OnServerPush(Protocol.Messages.ServerPush push) =>
            InvokeSafely(ServerPushReceived, push, nameof(ServerPushReceived));

        private void OnSessionClosed(DisconnectInfo info)
        {
            SetState(NetworkClientState.Ended, info.ToString());
            InvokeSafely(SessionClosed, info, nameof(SessionClosed));

            var decision = DecideRecovery(info);
            if (decision == ReconnectDecision.Never)
            {
                return;
            }

            StartReconnect(decision, info);
        }

        /// <summary>
        /// The policy, plus the things the policy is not told: whether the user
        /// left, whether the gateway already reported an eviction, whether a
        /// provider exists to refresh the credential, and the settings toggles.
        /// </summary>
        private ReconnectDecision DecideRecovery(DisconnectInfo info)
        {
            if (_auth == null || _userClosed || _evicted || string.IsNullOrEmpty(_lastMapId))
            {
                return ReconnectDecision.Never;
            }

            var decision = ReconnectPolicy.ForSessionClose(info);

            // ESCALATE, never downgrade. A `require` server refuses a client that did not
            // seal and names the reason; the same client sealing is accepted. Turning our
            // own requirement ON here is safe in the only direction that matters -- there
            // is no path in this class that turns it OFF, so a hostile peer can ask us for
            // more protection and never for less, which is what keeps this from being the
            // negotiated downgrade ADR-22 exists to forbid.
            //
            // Without it, a client whose sealing flag is off simply cannot play on a
            // `require` server, and every operator has to know to pass a flag.
            if (info.Cause == DisconnectCause.Kicked
                && info.Reason == SealedRefusalReason.NoSealedSession
                && !_settings.RequireSealedSession)
            {
                _settings.RequireSealedSession = true;
                _log.Warn(
                    "the game server requires a sealed session and refused this one (" +
                    info.Reason + "); reconnecting WITH sealing. Set " +
                    "NetworkSettings.RequireSealedSession to skip this first refused join.");
            }

            switch (decision)
            {
                case ReconnectDecision.ReconnectAfterDelay:
                    return _settings.ReconnectOnServerShutdown ? decision : ReconnectDecision.Never;
                case ReconnectDecision.Reconnect:
                    return _settings.ReconnectOnConnectionLoss ? decision : ReconnectDecision.Never;
                default:
                    return ReconnectDecision.Never;
            }
        }

        private void StartReconnect(ReconnectDecision decision, DisconnectInfo cause)
        {
            _log.Info($"session ended with {cause}; automatic reconnect armed for '{_lastMapId}'");

            // A reconnect is an operation like any other — it supersedes the dead
            // session's generation — but it is the server's doing, not the user's.
            var generation = BeginOperation(userClosed: false);
            _reconnectCts = new CancellationTokenSource();
            ReconnectLoopAsync(generation, _lastMapId, _lastPartyId, _lastCharacterId,
                decision == ReconnectDecision.ReconnectAfterDelay, cause, _reconnectCts.Token).Forget();
        }

        private async UniTaskVoid ReconnectLoopAsync(int generation, string mapId, string partyId,
            string characterId, bool delayFirst, DisconnectInfo cause, CancellationToken ct)
        {
            var startedMs = _settings.MonotonicClock();
            var budgetMs = (long)_settings.ReconnectBudget.TotalMilliseconds;
            var maxAttempts = Math.Max(1, _settings.ReconnectAttempts);
            var attempts = 0;
            Exception lastFailure = null;

            SetState(NetworkClientState.Reconnecting, cause.ToString());

            try
            {
                for (var attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    // Round 1 is immediate after a plain drop — the link is most
                    // likely back already — and delayed after a drain, where every
                    // client saw the same close in the same instant.
                    var backoffRound = delayFirst ? attempt : attempt - 1;
                    var pause = WithJitter(ReconnectPolicy.Backoff(backoffRound, _settings.ReconnectDelay,
                        _settings.ReconnectMaxDelay));

                    var elapsedMs = _settings.MonotonicClock() - startedMs;
                    if (elapsedMs + (long)pause.TotalMilliseconds > budgetMs)
                    {
                        break;
                    }

                    InvokeSafely(ReconnectProgress, new ReconnectionProgress(attempt, maxAttempts, (float)pause.TotalSeconds), nameof(ReconnectProgress));
                    if (pause > TimeSpan.Zero)
                    {
                        await _settings.DelayScheduler(pause, ct);
                    }

                    Guard(generation, ct);
                    attempts = attempt;
                    _reconnectAttempts++;
                    InvokeSafely(ReconnectAttemptStarted, attempt, nameof(ReconnectAttemptStarted));
                    _log.Info($"reconnect attempt {attempt}/{maxAttempts} to '{mapId}'");

                    TeardownConnections();
                    bool connected = false;
                    try
                    {
                        // Always through the provider: the join token that got us in
                        // was consumed by that join, and the gateway destroyed its
                        // session record when our socket died. A cached-and-valid
                        // JWT costs the provider nothing; a cold re-auth is its
                        // business, not this loop's.
                        await RunConnectAsync(generation, null, mapId, partyId, characterId, ct, inReconnect: true);
                        connected = true;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        lastFailure = ex;
                        _log.Warn($"reconnect attempt {attempt}/{maxAttempts} failed: {ex.Message}");

                        if (ReconnectPolicy.IsPermanentFailure(ex))
                        {
                            // The server said no in a way another round cannot
                            // change. Surface the real error now rather than the
                            // budget's worth of identical refusals later.
                            break;
                        }

                        if (_evicted)
                        {
                            break;
                        }

                        SetState(NetworkClientState.Reconnecting, ex.Message);
                    }

                    if (connected)
                    {
                        _reconnectCts?.Dispose();
                        _reconnectCts = null;
                        InvokeSafely(Reconnected, nameof(Reconnected));
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The user left, or a newer operation superseded this loop. That
                // operation owns the state now.
                return;
            }

            if (generation != _generation)
            {
                return;
            }

            var elapsed = TimeSpan.FromMilliseconds(_settings.MonotonicClock() - startedMs);
            var why = lastFailure != null && ReconnectPolicy.IsPermanentFailure(lastFailure)
                ? $"reconnect refused permanently after {attempts} attempt(s): {lastFailure.Message}"
                : $"reconnect budget of {_settings.ReconnectBudget.TotalSeconds:F0} s exhausted after {attempts} attempt(s)";
            var failure = new ReconnectExhaustedException(why, attempts, elapsed, lastFailure);

            _log.Warn(why);
            _reconnectCts?.Dispose();
            _reconnectCts = null;
            SetState(NetworkClientState.Ended, "reconnect exhausted");
            InvokeSafely(ReconnectFailed, failure, nameof(ReconnectFailed));
        }

        private void InvokeSafely<T>(Action<T> handlers, T value, string eventName)
        {
            SubscriberInvoker.InvokeSafely(handlers, value, eventName, _log);
        }

        private void InvokeSafely(Action handlers, string eventName)
        {
            SubscriberInvoker.InvokeSafely(handlers, eventName, _log);
        }

        private void OnGatewayClosed(DisconnectInfo info)
        {
            // The gateway is not in the gameplay path, so this does not end the
            // session by itself — an eviction is delivered here, but so is an idle
            // socket simply dying, and the two must not look the same to a caller.
            if (info.Cause == DisconnectCause.Kicked)
            {
                // This account logged in elsewhere. The game server kicks the
                // session next (ADR-20), and that close must never be retried —
                // coming back would evict the newer login in turn.
                _evicted = true;
                _log.Warn($"evicted by the gateway: {info.Reason}; the session that follows will not be retried");
            }

            InvokeSafely(GatewayClosed, info, nameof(GatewayClosed));
        }
    }
}
