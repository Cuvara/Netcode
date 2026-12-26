# Client netcode — transport, codec, handshake

The `NDC.Scripts.Net` assembly (`Assets/Scripts/Net/`) is everything the client
puts on the wire: framing, encoding, the two-hop handshake, the heartbeat, and
entity-handle resolution. It contains **no game rules** — no movement
integration, no damage, no validation. Those are server-authoritative and live in
`Shared.GameLogic` in the backend repo (ADR-10); a client-side copy would
silently diverge from the server, which is the failure this architecture exists
to prevent.

The wire contract is `backend/shared/proto/wire.proto`, with
`backend/gameserver-dotnet/docs/API.md` and `backend/gateway/docs/API.md` as the
normative references. Where those disagree with the server source, the source
wins; see "Known doc/source disagreements" at the end.

## Two connections, not one

The gateway is a redirector and is **never** in the gameplay data path (ADR-3).

```
1. client -> gateway      auth{token}              -> auth_resp{ok, user_id}
2. client -> gateway      enter_world{map_id, sgl_id, engine_contract}      -> enter_world_resp{server_addr, join_token, transport}
3. client -> game server  join_token{token}        -> join_token_resp{ok, user_id}      (direct, not proxied)
4. client -> game server  input{...}      per tick
   game server -> client  snapshot{...}   per tick
```

| | Gateway connection | Game-server connection |
|---|---|---|
| Purpose | auth + map assignment | the session |
| Transport | TCP, optionally TLS (ADR-23) | **KCP over UDP only** — no TCP fallback |
| Lifetime | can be dropped after step 2 | held for the whole time on that map |
| Kept open by default? | yes, see below | yes |
| Class | `Client/GatewayClient` | `Client/GameSessionClient` |

`NetworkSettings.KeepGatewayConnection` defaults to **true** even though nothing
requires it after step 2. Two reasons: eviction (`duplicate_login`) is only ever
pushed on the gateway connection, and the gateway destroys its session record
when the socket closes. Set it false and the client simply never learns it was
displaced by another login.

`Client/NetworkClient` drives both hops and is the type to inject.

A third connection, Nakama's realtime socket, carries chat, notifications and the matchmaker
only (ADR-37). It is separate from both hops and optional: see `SOCIAL.md`.

## Assembly layout

| Folder | Contents | Engine-free? |
|---|---|---|
| `Protocol/` | `MsgType`, message DTOs, kick reasons | yes |
| `Json/` | minimal JSON parser and writer | yes |
| `Codec/` | encoding sniff, `IWireCodec`, the JSON codec | yes |
| `Snapshot/` | handle table, snapshot resolution | yes |
| `Transport/` | framing, `ITransport`, TCP (gateway hop) and KCP (gameplay hop) implementations | framing/endpoint/`Kcp`/`KcpClientSession` yes; `TcpTransport`/`KcpTransport` use UniTask |
| `Connection/` | `WireConnection` — loops, heartbeat, close semantics | UniTask |
| `Client/` | `GatewayClient`, `GameSessionClient`, `NetworkClient`, settings | UniTask |
| `Diagnostics/` | `INetLog` and its Unity implementation | `UnityNetLog` only |
| `DI/` | `IContainerBuilder.RegisterNetworking()` | VContainer |
| `World/` | `WorldState` — adapter onto `Shared.GameLogic`'s `SnapshotMerger` | yes |
| `Presentation/` | the presentation core: `WorldPresenter`, `ITransformSink`, input egress, session reset, overlay anchors, HUD view model, animation and projectile lifecycle (see "Presentation core") | yes |
| `Bootstrap/` | `NetworkBootstrap`, its config asset, the dev JWT minter | MonoBehaviour + ScriptableObject |

"Engine-free" is load-bearing, not tidiness: `Tools/WireConformance` compiles
those folders with `dotnet` and asserts the wire format outside Unity. Run it
after any change to the codec or to handle resolution:

```bash
cd Tools/WireConformance && dotnet run     # prints ALL CHECKS PASSED, exit 0
```

> **Compiled by the Unity Editor as of 2026-08-11** (6000.3.9f1, Editor Mono).
> As of 2026-11-30 (0.52.0) the package targets and is compiled on 6000.6.7f1.
> `NDC.Scripts.Net.dll`, `Shared.GameLogic.dll` and `NDC.Tests.EditMode.dll` all
> build clean. IL2CPP and the non-Editor platforms are still unverified — and see
> "The client and the server do not agree bit-for-bit yet" below, which is a Mono
> floating-point finding that IL2CPP may or may not share.

## Presentation core (engine-neutral)

Between the wire and the screen sits one plain-C# layer, `Runtime/Presentation/`
(namespace `Cuvara.Netcode.Presentation`). It owns what every client needs to turn a world
state into pictures, and it names no `UnityEngine` or `Unity.Entities` type, so the headless
tests run it. A GameObject game and a DOTS game are two thin adapters over it. The decision and
its reasons are in [the presentation contract](decisions/0001-presentation-contract.md). The
GameObject adapter and its setup are in [GAMEOBJECTS.md](GAMEOBJECTS.md). DOTS stays the
recommended path for large worlds. GameObject is supported.

| Type | What it does |
|---|---|
| `WorldPresenter` | The frame driver. `Frame(deltaSeconds)` runs the session gate, the input send, `WorldViewBinder.Tick` and `WorldViewBinder.AdvanceFrame` in a fixed order. An adapter owns the lifecycle and calls `Frame`. It holds no copy of the order. |
| `IPresentationSession` | The seam the presenter reads each frame: `InWorld`, `Session` (the current session object, compared by reference), the merged `World`, `UserId`, protocol version, tick rate, round trip, `SendInput` and the `Reconnected` event. `NetworkClientPresentationSession` implements it over `NetworkClient`. |
| `SessionResetGate<T>`, `SessionBoundary`, `ReconnectOutcome` | Begin a session exactly once per session object, whether the frame check or `Reconnected` sees it first. |
| `InputEgress`, `IGameplayInput`, `IInputComposer`, `IInputEgressPort` | Sample input, send it, record it on the predictor. `IInputComposer` adds fields (a cast and its aim) before the send. It must not change tick, move or jump. |
| `ITransformSink` | The one write path for an entity's transform, keyed by the server entity id. Wire space in (Z-up, facing in biased binary radians). |
| `TransformSinkView` | The `IEntityView` / `IEntityStateView` / `IEntityPoseView` the binder drives. It sends positions and facing to the sink, and spawn, health and action to an optional inner view. |
| `OverlayAnchorProvider`, `OverlayAnchor`, `OverlayAnchorSettings`, `IWorldToScreen` | Name plate and health bar anchors. It decorates the sink and the view, so it needs no second transform writer. `Refresh()` runs once per frame after the camera moved. |
| `HudViewModel` | Plain-C# `INotifyPropertyChanged` model: local health, target, connection state. |
| `IEntityAnimationReceiver`, `ActionRetriggerTracker` | The action seam and its once-per-occurrence rule (see "`action_seq` — retriggering an animation"). The tracker is per entity, not per pooled view. |
| `PredictedProjectileTracker`, `IPredictedProjectileSink`, `PredictedProjectileEndReason`, `ProjectileExtrapolation` | Predicted and replicated projectile lifecycle (see `PREDICTION.md` and `INTERPOLATION.md`). |

Outside the world, `WorldPresenter.Frame` leaves the binder and predictor idle: cached snapshots
cannot spawn or update views, prediction does not advance, and no input is polled or sent. It still
steps the input egress to restart its send schedule, preventing catch-up sends on re-entry.
Entering the world enables the feed.

On world exit, existing GameObject views stay frozen through reconnect, transfer and join until
the next `BeginSession` resets the binder. After `Ended` or `Disconnected` without another session,
the host must act to clear or hide them, for example by calling `Reset()` on the `WorldViewBinder` (`NetworkWorldPresenter.Core.Binder`, or `WorldPresenter.Binder`) in its
event handler or hiding the world root. Outside the world the client's DOTS ingress still feeds
the binder, so entities absent from its world despawn there. The two paths share the in-world
order below and differ outside the world.

**Frame order.** One in-world `WorldPresenter.Frame` does this, and the order is the same on both adapters:

1. Session gate: a new session object runs `BeginSession` before the feed. `BeginSession` resets the
   binder and the predictor, selects the server's movement model and tick rate, then raises
   `SessionBegan`.
2. Feed: `InputEgress.Step`, then the round trip, then `WorldViewBinder.Tick`, then
   `WorldViewBinder.AdvanceFrame`.
3. A `Reconnected` event goes through the same gate.

Why the order matters is in [PREDICTION.md](PREDICTION.md#how-the-presenter-consumes-local-prediction).
How a remote entity reaches its transform is in
[INTERPOLATION.md](INTERPOLATION.md#remote-entities-through-the-presenter).

**Rules the core enforces.**

- **Identity.** The server entity id (`ResolvedEntity.Id`) is the only identity of a networked
  entity. Never use `GetInstanceID()` or `GetHashCode()` as identity, never cast Unity's
  `EntityId` to `int`, and never key a dictionary by a Unity object.
- **One transform path.** Every transform write of a networked view goes through `ITransformSink`.
  `IEntityView.SetState` (no height) stays and keeps working. `IEntityStateView.SetState` adds Z.
- **No static state.** State is owned by instances and reset by the session boundary, so the
  presentation code does not depend on a domain reload.

The GameObject adapter assembly is `Cuvara.Netcode.GameObjects`. It references
`Cuvara.Netcode.Runtime` and `Shared.GameLogic`. `NetworkWorldPresenter` is a MonoBehaviour that builds the
`WorldPresenter` and calls `Frame(Time.unscaledDeltaTime)` once per Unity frame.
`GameObjectTransformSink` is the Unity-side `ITransformSink`. The pooled views, the game-event
router and animator bridge, the projectile views and the overlay and camera drivers sit beside
them.

## Registration

```csharp
// GameLifetimeScope.Configure — root scope, so the socket survives scene loads.
builder.RegisterNetworking(new NetworkSettings
{
    GatewayHost = "127.0.0.1",
    GatewayPort = 8000,
});
```

```csharp
public sealed class Connector
{
    private readonly NetworkClient _net;

    public Connector(NetworkClient net) => _net = net;

    public async UniTask GoAsync(string jwt, CancellationToken ct)
    {
        _net.SnapshotReceived += s => { /* hand to the merge layer */ };
        _net.GatewayClosed    += i => { /* i.Cause == Kicked -> evicted */ };
        _net.SessionClosed    += i => { /* session over */ };

        await _net.ConnectAsync(jwt, "map_01", ct);
        _net.Session.SendInput(tick: 1, moveX: 1f, moveY: 0f);
    }
}
```

## Where the JWT comes from

Two paths, and it matters which one is live.

| | Host app | The samples |
|---|---|---|
| Source | an `IAuthProvider` registered in the container | `DevJwt.Sign` in `NetworkBootstrap` |
| Call | `ConnectAsync(mapId, ct)` — resolves the token itself | `ConnectAsync(jwt, mapId, ct)` |
| Secret client-side? | **no** | yes, `jwtSecret` in the config asset |
| For | shipping | local development only |

A host app implements `IAuthProvider` (`Runtime/Auth/IAuthProvider.cs`) and registers
it; `NetworkClient` picks it up and `ConnectAsync(mapId, ct)` resolves the token
through it. This project's implementation is `Scripts.Nakama.Auth.NakamaAuthProvider`,
registered by `RegisterNakama()`:

```csharp
// GameLifetimeScope.Configure
builder.RegisterNetworking();
builder.RegisterNakama();   // binds NakamaAuthProvider as IAuthProvider
```

`NetworkBootstrap` prefers the provider whenever one is present
(`NetworkClient.HasAuthProvider`) and falls back to `DevJwt` only when none is, so a
host app that has wired up real auth is never quietly authenticated by the sample's
minting. Which path ran is logged at step 1/5 — check that line before debugging an
identity problem.

> **A `[SerializeField]` secret is a development affordance, not a design.** `DevJwt`
> exists so the samples run against a local backend with one process instead of two.
> Anything shipping must use a provider: with one, no signing secret is on the client
> at all, because the token is minted server-side.

> **Injection is opt-in.** VContainer only injects components it is told about, so a
> `LifetimeScope` in the scene is not by itself enough — the scope must register the
> component (e.g. `RegisterComponentInHierarchy<NetworkBootstrap>()`) for `[Inject]`
> to run. Without that, `NetworkBootstrap` reports "no container found", builds its
> own `NetworkClient`, and falls back to `DevJwt` even though a provider is
> registered.

## Transport security: three hops, three different answers

The client talks to three things, and each hop is protected by a different mechanism. They
are configured independently, and turning one on says nothing about the other two — which
is the mistake worth naming up front, because "the connection is encrypted" is usually said
about one hop and believed about all three.

| hop | mechanism | client setting |
|---|---|---|
| client ↔ **Nakama** (auth, meta) | TLS, terminated by Nakama | the URL scheme the game is built with — `http://` is plaintext no matter what else is set |
| client ↔ **gateway** | TLS, terminated by the gateway (ADR-23) | `NetworkSettings.GatewayUseTls` |
| client ↔ **game server** (KCP/UDP only) | sealed at the message layer (ADR-22); optional kcp-go AES datagram key | `NetworkSettings.RequireSealedSession`; `NetworkSettings.TransportKey` |

The gameplay hop is KCP over UDP and nothing else, so it cannot be TLS. It is sealed per
message — ChaCha20-Poly1305 over an authenticated X25519 exchange — which gives a KCP session
authenticated confidentiality that TLS could not. `NetworkSettings.TransportKey` (the server's
`TRANSPORT_KEY`, 64 hex chars) additionally encrypts every datagram with kcp-go's AES-CFB +
CRC scheme; that is confidentiality against a passive observer, not authentication, and empty
means plaintext datagrams (dev).

### Turning on gateway TLS

```csharp
var settings = new NetworkSettings
{
    GatewayHost = "gateway.example.com",
    GatewayPort = 8000,
    GatewayUseTls = true,
};
```

Off by default, matching the gateway's own default. When on, `GatewayClient` asks the
transport factory for `TransportKind.TcpTls` instead of `TransportKind.Tcp`; the factory
**throws** if it has no `TlsOptions`, rather than handing back a plaintext transport for a
TLS request.

`TransportKind.Tcp` and `TransportKind.TcpTls` are gateway-hop kinds only.
`TransportKinds.ParseGameplay` accepts `"kcp"` and nothing else, so a game server cannot ask
the client to switch a hop's transport or protection by putting a value in `enter_world_resp`.

### There is no "skip validation" switch, and there should not be

`TlsOptions` has two modes and nothing between them:

- **no pin** — the platform's own validation decides, with no callback installed at all.
  There is no code path in `TcpTransport` that returns true for a certificate the platform
  rejected. The server repo's IL2CPP probe measured that this genuinely refuses an
  untrusted certificate in a real Windows player, at both `Minimal` and `High` stripping.
- **pinned** — the leaf the gateway presents must be byte-for-byte
  `GatewayTlsPinnedCertificate`. Chain, expiry and name are then irrelevant *because a
  stricter check already passed*: an attacker must present that exact certificate, which
  they cannot without its private key.

Pinning is how you reach a dev gateway holding a self-signed certificate. It is stricter
than the public trust store, not looser — which is the whole reason "accept anything" is
absent. Validation that silently accepts everything is indistinguishable from validation
that works, if only a good certificate is ever tested.

`TlsOptions.FromPem` loads a PEM file and **throws** on anything it cannot parse, rather
than returning null: a null pin silently means "use the platform trust store", which
against a self-signed dev gateway fails with a message about the certificate and sends the
reader to look at the wrong thing.

### Mismatches never degrade to cleartext — but only one direction is loud

**Client on / gateway off** is loud: the gateway answers a ClientHello with the first
bytes of a wire frame, the handshake fails, and `ConnectAsync` throws immediately.

**Client off / gateway on is NOT loud.** It is a *stall*. The TCP connect succeeds —
TLS is above it — and then both ends wait: the client to read a frame, the gateway for a
ClientHello that a plaintext client will never send. Nothing refuses anything. Measured in
a Unity play-mode run, where it sat until the test runner's own 180-second limit.

`NetworkSettings.ConnectTimeout` (10 s by default) bounds it, because `GatewayClient`
wraps the whole exchange — connect, send, **and the reply read** — in one budget. That was
not true until 0.36.1: a read already waiting on a socket is not interrupted by cancelling
a token (`NetworkStream.ReadAsync` accepts one and ignores it once the read is pending, and
`SslStream` inherits that), so the timeout could not fire and the handshake hung
**indefinitely**, not for ten seconds. `TcpTransport` now closes the socket when the token
fires and reports the cancellation, which is what makes the budget real.

Even so, a client shipped with TLS off against a TLS gateway does not report "TLS is off".
It reports a connect timeout, and the log will send the reader looking for a network
problem.

The `Samples~/GatewayTlsProbe` scene runs both directions, plus an unpinned connection to a
self-signed certificate and a factory asked for TLS with no options, and reports what
actually happened rather than what was intended.

## Connection profile

A `ConnectionProfile` is one asset that says *where* a build connects: the gateway, its TLS
pin, and the Nakama endpoint. It replaces hand-copying the same host, port and PEM text into
code for every environment. Namespace `Cuvara.Netcode.Client`, assembly `Cuvara.Netcode.Runtime`
(no VContainer).

Create it with **Assets > Create > Cuvara > Netcode > Connection Profile**. The
`ScriptableObject` is a thin wrapper; the data is the plain `[Serializable]`
`ConnectionProfileData` in `profile.Data`, which the headless tests and non-Unity code use
directly.

```csharp
// 1. Map the profile onto the settings the client already takes.
var settings = NetworkSettings.FromProfile(profile.Data);
// or, on settings you built yourself: settings.ApplyProfile(profile.Data);

// 2. Resolve the Nakama server key by NAME, at runtime. Command line first, then environment.
var keys = new CompositeServerKeySource(
    new CommandLineServerKeySource(Environment.GetCommandLineArgs()),
    new EnvironmentServerKeySource());
string nakamaServerKey = profile.Data.ResolveNakamaServerKey(keys);
```

### Fields

| Field | Default | Meaning |
|---|---|---|
| `schemaVersion` | `CurrentSchemaVersion` (1) | Profile format version. See below. |
| `gatewayHost` | `127.0.0.1` | Gateway host. |
| `gatewayPort` | `8000` | Gateway TCP port. |
| `gatewayUseTls` | `false` | Use TLS on the gateway hop. |
| `gatewayTlsPinnedCertificatePem` | empty | **Public** certificate in PEM text, for a pinned (for example self-signed dev) gateway. Empty means the platform trust store decides. |
| `gatewayTlsTargetHost` | empty | TLS server name, when it differs from `gatewayHost`. |
| `requireSealedSession` | `false` | Maps to `NetworkSettings.RequireSealedSession`. |
| `requireServerIdentity` | `false` | Maps to `NetworkSettings.RequireServerIdentity`. |
| `nakamaScheme` | `http` | Nakama URL scheme. |
| `nakamaHost` | `127.0.0.1` | Nakama host. |
| `nakamaPort` | `7350` | Nakama port. |
| `nakamaServerKeyRef` | empty | A **name** (such as `NAKAMA_SERVER_KEY`), never the key. Must pass `ConnectionProfileData.IsValidKeyReferenceName`. |
| `tenantId`, `stackId` | empty | Display only (which stack this profile points at). Nothing reads them for a decision. |

Methods: `IsSchemaSupported`, `static IsValidKeyReferenceName(string)`, `BuildGatewayTlsOptions()`
(the pinned certificate and target host as `TlsOptions`; `null` when TLS is off; no pin means
the platform trust store decides) and `ResolveNakamaServerKey(IServerKeySource)`.

`NetworkSettings.ApplyProfile(profile)` returns the same instance and **throws on an
unsupported schema version**. `FromProfile` is the same on a new instance. They set gateway
host, port, TLS flag, pin and target host, `RequireSealedSession` and `RequireServerIdentity`.
They **never** set `TransportKey` or any timing: those are not connection *location*, and
`TransportKey` is a secret.

### The profile holds no secret

No API token, JWT secret, transport key, password or server key value goes into a profile.
The asset is committed to the repository and ends up in the build; anything in it is readable
by every player and by every clone. This is why the Nakama field is a *reference* and the
certificate field is the **public** PEM only (a pin is a public certificate, so the asset
leaks nothing).

A guard test (`ConnectionProfileTests`) enforces it: it fails if any serialized field of
`ConnectionProfileData` has a name matching `token|secret|password|key` (case-insensitive), except
`nakamaServerKeyRef`, which it asserts holds a name and not a value. Do not rename a field to
slip past it; put the value in a key source instead.

### Resolving the Nakama server key

`IServerKeySource.TryResolve(string name, out string value)` returns true only for a
non-empty value.

| Source | Reads | Notes |
|---|---|---|
| `EnvironmentServerKeySource` | environment variable `name` | Servers, CI, editor launched from a shell. |
| `CommandLineServerKeySource` | `--name=value` or `-name value` | Takes the argument array; pass `Environment.GetCommandLineArgs()`. |
| `CompositeServerKeySource` | its sources, in order | First non-empty value wins. |
| `ResourcesServerKeySource` | a `Resources` text asset (Unity only) | **Opt-in.** The text ships in the build, so use it only for development keys. |

### Schema version

`schemaVersion` is `ConnectionProfileData.CurrentSchemaVersion`. A profile with a version this
package does not support (`IsSchemaSupported` is false) is refused by `ApplyProfile` rather
than half-read, so a profile written by a newer package never silently loses a field. Adding a
field that has a safe default does not need a bump; changing the meaning of one does.

### Nakama fields are carried, not used

`nakamaScheme`, `nakamaHost`, `nakamaPort` and the key reference are for the app's own Nakama
client. Netcode does not talk to Nakama and `NetworkSettings` has no Nakama field, so
`ApplyProfile` ignores them.

## Framing

`[4-byte big-endian length][body]`, body at most 1 MiB. A length of zero, a
negative one (the high bit set) or one above the cap is a protocol error, not
something to allocate for.

## Transport throughput: the ceiling is awaits per frame

`TcpTransport` buffers. `ReadFrameAsync` parses frames out of a 16 KiB receive buffer
and only touches the socket when the bytes it needs are not already in hand, so one
`await` can yield many frames.

That is not an optimisation, it is the throughput rule. Every `await` in the transport
goes through `Task.AsUniTask()`, which schedules its continuation on Unity's
`SynchronizationContext` — drained **once per player-loop frame**, from a snapshot taken
at the start of the drain. An await therefore costs a whole player-loop frame even when
the bytes are already sitting in the socket buffer, and the read loop's ceiling is:

```
framesPerSecond = playerLoopHz / awaitsPerFrame
```

A reader that reads exactly the header and then exactly the body pays **two** awaits per
frame and caps at half the frame rate: 15.0/s at 30 fps, 13.05 at 26, 10.0 at 20, 5.0 at
10, with the socket backlog growing without bound below the knee. It is a cliff, not a
gradient — injected frame-time jitter costs nothing while the mean rate stays above it.
Harmless on a desktop; squarely in the way on Android, where 30 fps is a normal target
and 30 fps is the knee.

`WireConnection`'s read loop adds no await of its own: it is one `ReadFrameAsync` per
frame and a synchronous `HandleFrame`, so awaits-per-frame is decided entirely inside the
transport.

### Where that decision lives, and how it is tested

The decision — *can a frame be produced from bytes already held?* — is
`Runtime/Transport/FrameBuffer.cs`. It is plain C#: no `UniTask`, no `UnityEngine`, no
socket. `TcpTransport` owns one and does nothing else to the receive path.

This split exists so the ceiling is measurable. `Tests/Editor/TransportReadPumpTests.cs`
drives the real `FrameBuffer` through a model of the player loop's drain semantics — *at
most one socket read per tick, unlimited synchronous frame extraction per tick* — against
a virtual server writing at 15/s, and asserts the reader holds 15.0/s down to 5 fps. Its
control, `ExactReadStrategy`, is the two-await shape kept permanently in the fixture: it
reproduces 10.0/s at 20 fps and 5.0/s at 10 fps, which is what proves the harness can see
the ceiling at all. What is modelled is the *scheduler*; the framing under test is the
shipping code.

Both files run headlessly — see [Running the tests without Unity](#running-the-tests-without-unity).

### KCP: one await per datagram (0.48.0)

`KcpTransport`'s receive loop had the same shape for datagrams. It awaited one
`UdpClient.ReceiveAsync().AsUniTask()` per datagram, and `AsUniTask` continues on the main-thread
context, so it read at most one datagram per frame. That cost nothing at 15 snapshots a
second. After a client stall, the socket held the stall's snapshots and the server's KCP
retransmissions of them. The live client applied the 32-snapshot backlog of a 2 s stall over
315 to 353 ms (rpg-factory testlab S13). At a vsynced 60 fps that would take seconds.

After each wake the loop now reads every datagram already queued, synchronously
(`UdpDatagramDrain.Drain`, bounded at 4096). A backlog therefore arrives in the frame the main
thread wakes in. `TransportReceivePacingTests` reproduces the old pacing headlessly, with a real
loopback socket continued through a frame-pumped synchronization context, and shows the drain
reading the whole backlog in one frame. For the test lab, `KcpTransport.DatagramsRead`,
`ReceiveWakeups` and `MaxDatagramsPerWake` are surfaced as `GameSessionClient.TransportDatagramsRead`,
`TransportReceiveWakeups` and `TransportMaxDatagramsPerWake`. Sampled per frame, the difference
of the first is the number of datagrams read that frame.

## Encoding: sniffed, not negotiated (ADR-9)

The body is either Protobuf or legacy JSON, and the receiver tells them apart
from the **first body byte**: `0x08` is Protobuf (proto3 always emits field 1,
`type`, which is >= 1), `0x7B` (`{`) is JSON. No version field, no handshake.

Where the latch lives, and why there are two halves of it:

- **Outbound** — one codec per `WireConnection`, fixed at construction and never
  changed. Both servers latch *their* reply encoding from the first frame we
  send, so switching ours mid-connection would silently switch theirs.
- **Inbound** — sniffed per frame, never assumed to match. Gateway eviction
  frames are written as JSON whatever the connection latched, because the
  gateway builds them off the victim connection's goroutine and may not read its
  latched encoding from there. A per-frame sniff makes that a non-event.

### Choosing the encoding

Both codecs exist. JSON is the **default** so an existing caller does not change
behaviour on upgrade; Protobuf is the backend's default and is what production
should use.

```csharp
builder.RegisterNetworking(settings, WireEncoding.Protobuf);
```

Nothing on the server changes: both servers mirror the encoding of the first frame
they receive, per connection, so a JSON and a Protobuf client can share one server.

### Substituting a dependency

`RegisterNetworking()` registers **exactly one** `ITransportFactory`, `IWireCodec` and
`INetLog`. Substitute one by passing it in, never by registering it again:

```csharp
builder.RegisterNetworking(settings, WireEncoding.Protobuf, transports: myFactory);
```

A second `builder.Register<ITransportFactory>(…)` after this call is **not** an override.
The default factory is registered through a factory lambda (VContainer does not honour
`DefaultTransportFactory`'s `string transportKey = null` default), two lambda registrations
of one interface share the implementation type `FuncInstanceProvider`, and VContainer's
duplicate check fails the whole container build at `LifetimeScope.Awake()`:

```
VContainerException: Conflict implementation type : Registration ITransportFactory
  ContractTypes=[] Singleton VContainer.Internal.FuncInstanceProvider
```

`IAuthProvider` is the opposite case: the package registers none, so the host app must
register one itself (above).

|  | JSON | Protobuf |
|---|---|---|
| First body byte | `0x7B` (`{`) | `0x08` |
| Entity id on a delta | always sent | interned away after first mention |
| Entity kind | plain string | `type` enum, `type_name` fallback |
| Measured keyframe / delta | — | 64 B / 24 B for one entity |

Two behaviours ride along with Protobuf that JSON never exercises, and **both
present as gameplay bugs rather than codec bugs**: entity-id interning and the
entity-type enum. A green JSON certification says nothing about either. See
"Snapshots and entity-handle interning" below.

#### Regenerating the schema types

`Runtime/Protocol/Generated/Wire.cs` is generated, committed, and must never be
hand-edited. `wire.proto` in the backend repo stays the single source of truth:

```bash
# protoc nests the output under the csharp_namespace, so it lands at
# Generated/RpgMmo/Wire/V1/Wire.cs and has to be moved to the flat committed path.
# --csharp_opt=base_namespace= does NOT flatten it; the backend's generate.sh passes
# that flag and its output is nested too.
protoc --proto_path=backend/shared/proto \
       --csharp_out=Runtime/Protocol/Generated wire.proto     # libprotoc 29.3
mv Runtime/Protocol/Generated/RpgMmo/Wire/V1/Wire.cs Runtime/Protocol/Generated/Wire.cs
rm -rf Runtime/Protocol/Generated/RpgMmo
```

> **Nothing in CI diffs this file.** The backend has a `proto-generated-up-to-date` job
> over its own two copies; this third copy is regenerated by hand. A stale one decodes
> cleanly and silently ignores any field added since — no error, just a value that is
> always zero. Regenerate it in the same change that touches `wire.proto`.

Use **libprotoc 29.3** so the output is reproducible; it pairs with the vendored
`Google.Protobuf` 3.29.3, which is the version the backend's `GameServer.csproj`
pins. It is committed because Unity cannot run protoc at import time.

`Google.Protobuf.dll` is vendored at `Runtime/Plugins/` — the package's only
third-party binary. The generated code carries 322 references to that runtime and
does not stand alone, so the dependency is unavoidable rather than a preference. It
lives inside the package so the package remains importable on its own, and
`Runtime/link.xml` preserves it from IL2CPP stripping.

## Game events (0.40.0)

`ResolvedSnapshot.Events` carries the edge-triggered occurrences a tick produced. They arrive
on the existing `SnapshotReceived` callback; there is deliberately no second channel, because
two ways to reach the same events is two ways to consume them twice.

### Why they are not derivable

Every other field on a snapshot is level-triggered STATE. State is the wrong shape for an
occurrence: "took 12 damage" cannot be reconstructed from two HP values a tick apart. A heal
and a hit in the same tick net out; a delta may omit the entity entirely if it regenerated
back; an entity leaving the AOI mid-fight stops reporting altogether. A client inferring
damage numbers from HP deltas is wrong in exactly the cases a player notices, and silently.

`Death` is likewise not redundant with `EntityAction.Dead`: `Dead` persists as long as the
corpse does, so a client arriving afterwards sees it and cannot tell the death just happened.

### Consuming them

- **Once.** Events are not state and are never re-sent. A keyframe restates the world, not
  its history, so a consumer that re-reads an old snapshot would show a hit twice.
- **Ignore an unrecognised `Type`.** Dropping an unknown event costs a missing number;
  guessing costs a wrong one.
- **`SourceId` empty is normal.** It means "no such participant, or not visible to you". A
  player who sees the victim but not the attacker still gets the number — the alternative is
  a health bar that drops with no explanation. An empty `TargetId` is the case to skip:
  there is nowhere to draw it.

### Unresolved participants do NOT force a resync

`SnapshotResolver.UnresolvedEventParticipants` counts event handles with no binding. The
snapshot still resolves. That is a deliberate asymmetry with an entity, where an unresolvable
handle aborts the snapshot: a wrong entity state is a wrong world and must be repaired, while
a keyframe costs every observer bandwidth exactly when the link is already struggling.
Guessing remains forbidden — only the escalation is.

## `action_seq` — retriggering an animation (0.40.0)

`ResolvedEntity.ActionSeq` changes every time an entity ENTERS an action, including
re-entering the one it is already in. `Action` is level-triggered, so two attacks in a row are
identical bytes and an animator driven from it alone plays the swing once and holds. No
client-side edge detection recovers that: the edge is genuinely not in the data, and only the
server knows an action was re-entered.

```csharp
// Inequality, NEVER greater-than.
if (entity.ActionSeq != 0 && entity.ActionSeq != _lastSeen)
{
    _lastSeen = entity.ActionSeq;
    animator.SetTrigger("Attack");
}
```

The counter wraps at 2³² and resets when the server restarts or the entity respawns, so a
`>` test stops retriggering for four billion actions after a single wrap, with nothing
reporting an error. Zero means the sender does not send a counter at all — keep the
pre-existing behaviour rather than treating it as an edge, or an old server retriggers every
animation on every snapshot.

`Samples~/GameEventProbe` reproduces both failure modes on a button.

## Ability input (0.40.0)

`InputMessage.AbilityId` (0 = none), `AbilityTargetId`, `AimX`/`AimY`. The target is a
server-side entity id, never a handle — interning is built by the server for its own outbound
snapshots and it would not recognise one coming back. The aim is a POINT, unlike
`MoveX`/`MoveY` which are a direction, and the world origin is a legitimate aim point so
`(0,0)` does not mean "not aimed".

**Abilities are not predicted, and a UI must not pretend otherwise.** Movement is a pure
function of input the client already has; an ability outcome depends on cooldowns, content and
other entities' state. Drive a cast animation and a cooldown sweep off the `AbilityCast`
event, not off the input — a mispredicted ability is visible as a cast that plays and then
un-happens, which is worse than one that starts a round trip late.

## Wire protocol version 3 — "Core v3" (0.46.0)

`WireProtocolVersion.Current` is **3** (ADR-28..31), in step with `WireProtocol.ProtocolVersion`
(C# server) and `messages.WireProtocolVersion` (Go). **Requires `com.rpgmmo.shared-gamelogic`
`sgl-v0.7.0` or newer** (CI tests `sgl-v0.14.0`) — `CharacterMotor`, `ProjectileLogic`,
`MapGeometry`, `Vec3`, the `EntitySnapshotData` v3 constructor and `StatValueData`/`StatusEffectData`
do not exist in 0.6.0.

### Version rule

The client accepts a server echoing any version from `WireProtocolVersion.MinimumServerVersion`
(2) to `Current` (3), or none (unversioned, admitted on trust as before); a server ahead of the
client is still refused with `protocol_version_mismatch`. Features are gated on what the game
server echoed in `JoinTokenResponse.protocol_version`, via `WireProtocolVersion.Supports(version,
feature)`:

| Feature | Constant | Below it |
|---|---|---|
| Command channel (MsgType 32-34) | `CommandChannel` = 3 | `SendCommandAsync` completes at once with `client_protocol_too_old`, nothing is sent |
| 3D movement (`CharacterMotor`) | `Motor3D` = 3 | `LocalMovePredictor` stays on the planar `MovementSystem` path |

An unversioned server supports no versioned feature. A version 2 server never sends any v3
field, so every v3 property below reads as its "not sent" default against one.

### Snapshot state (fields 14-24, mask bits `0x0200`-`0x2000`)

`EntitySnapshot` gains `Z`, `VelX/VelY/VelZ`, `Owner` (handle) / `OwnerId` (JSON twin),
`SpawnSeq`, `Stats` + `StatsRemoved`, `Statuses` + `StatusesRemoved`. `SnapshotResolver`
resolves the two new entity references — a projectile's `owner` and a status's `source` —
against the same handle table **after** the snapshot's own bindings land, like event
participants. An unbound reference resolves to `null` and is counted in
`UnresolvedEntityReferences`; it never aborts the snapshot or forces a resync, because the entity
carrying it is still correctly identified. `ResolvedEntity` carries the v3 state (constructor
taking `in ResolvedEntity core` plus every v3 field, mirroring Shared.GameLogic), and
`WorldState.Apply` hands it to `EntitySnapshotData`'s v3 constructor; `SnapshotMerger` owns what a
delta means for each bit (keep-last-known, stats/statuses upserted and removed by id).
`ResolvedGameEvent.EffectId` carries the status id for `StatusApplied` (7), `StatusRemoved` (8)
and periodic damage/heal; `ProjectileHit` (9) is the impact cue.

### Input (fields 9-13)

`InputMessage` gains `AimZ`, `RenderTick` + `RenderAlpha`, `Jump`, `SpawnSeq`.
`InputMessage.SetRenderTime(binder.RenderTick)` fills the render pair from the interpolation
clock (`WorldViewBinder.RenderTick`, i.e. `InterpolationClock.RenderTick`) — the instant remote
entities were drawn at, which lag compensation rewinds hit targets to (ADR-29, capped at 200 ms).
Send it with `GameSessionClient.SendInput(InputMessage)`. Every v3 field is elided at zero in
both encodings, so an input that uses none of them is byte-identical to a version 2 input.

### Command channel (MsgType 32-34, ADR-30)

```csharp
CommandResult r = await client.SendCommandAsync(GameplayOpcodes.X, payloadBytes, ct);
if (!r.Ok) { /* r.Error: a server code, or a CommandChannelErrors name */ }
client.ServerPushReceived += push => { /* decode push.Payload for push.Opcode */ };
```

- Netcode only moves bytes; payloads are encoded with Shared.GameLogic's gameplay codec.
- `seq` is allocated per connection from 1 (0 is skipped on wrap) and results are matched by it,
  in any order. Every result is also raised on `CommandResultReceived`, including one whose
  caller cancelled — cancellation stops the wait, not the command.
- **Never throws for a channel failure.** `client_not_connected`, `client_protocol_too_old`
  (checked before anything is sent) and `client_connection_closed` (in flight when the
  connection ended — a drop, kick, transfer, reconnect or disconnect) complete the task with
  `Ok == false`. `CommandChannelErrors.IsLocal` tells them from server codes. A
  `client_connection_closed` command may or may not have executed; retry only what is
  idempotent. Opcode 0 throws `ArgumentOutOfRangeException` (a caller bug).
- JSON carries `payload` as padded standard base64, as Go marshals `[]byte`.

### Character slots (ADR-31)

`NetworkClient.CharacterId` is the roster character the next connect, dungeon entry or transfer
asks for (`EnterWorldRequest.character_id`; empty = the account's default and the pre-slot
bytes). The gateway checks it against the `cid` claim Nakama put in the gateway token, so the JWT
must be minted for the same character. A reconnect rejoins as the character the lost session
played. The server's echo (`JoinTokenResponse.character_id`) is `GameSessionClient.CharacterId` /
`NetworkClient.ActiveCharacterId` — bind the local view to that, not to the request.
`GatewayClient.EnterWorldAsync(mapId, partyId, characterId, ct)` is the low-level form.

### JSON names

Every v3 field uses its `wire.proto` snake_case name, identical to the Go struct tags in
`shared/messages`: `z`, `vel_x`, `vel_y`, `vel_z`, `owner`, `owner_id`, `spawn_seq`, `stats`
(`stat_id`, `value`), `stats_removed`, `statuses` (`effect_id`, `stacks`, `expires_tick`,
`source`), `statuses_removed`, `effect_id`, `aim_z`, `render_tick`, `render_alpha`, `jump`,
`character_id`, `seq`, `opcode`, `payload`, `ok`, `error`. The JSON reader now also reads
`changed_fields`.

## SGL content id (0.53.0)

A client and a server on the same wire protocol version can still be built against different
`Shared.GameLogic`. The join handshake now carries the content id so the server can refuse that
pairing instead of letting prediction drift. Wire details: `WIRE-PROTOCOL.md` → "SGL content id".

- **`NetworkSettings.SglId`** (string, default empty). Set it to Shared.GameLogic's `SglIdentity.Id`
  (`sgl-v0.9.0` and later) in the application, for example
  `new NetworkSettings { SglId = SglIdentity.Id }`. The package does not read `SglIdentity` itself:
  it is tested against `sgl-v0.14.0`, and the id that matters is the one the application was built
  with. **Empty means "not advertised"**: the join request is the legacy request, byte for byte. A
  game server running with `GAMESERVER_REQUIRE_SGL_ID=1` refuses such a client.
- **Refusal.** On `sgl_version_mismatch` the connect fails with a `NetworkException` whose
  `IsSglVersionMismatch` is true, `ServerError` is `sgl_version_mismatch`, and `ClientSglId` and
  `ServerSglId` hold both ids. Show "update your client". `FailureClassifier` marks it
  `FailureKind.SglVersionMismatch`, permanent for the first-connect join loop and for the reconnect
  policy: it is **never retried** and never starts a reconnect loop.
- **Success.** `NetworkClient.ServerSglId` (and `GameSessionClient.ServerSglId`,
  `NetworkClientDiagnostics.ServerSglId`) is the id the server echoed. **Empty means an old server**
  that does not advertise one, so the client's id was not checked; the client logs a warning. If a
  server that only warns admits a client whose id differs, the client logs a warning and stays
  connected: the server owns that decision.

## SGL compatibility check at the gateway (0.54.0)

From 0.54.0 the gateway checks the build at `enter_world`, **before** the game server hop, so a
mismatched client fails fast and never reaches a game server. The 0.53.0 game server check stays as
the second line. Wire details: `WIRE-PROTOCOL.md` → "SGL content id".

- **`NetworkSettings.EngineContract`** (string, default empty). The engine contract is a
  `MAJOR.MINOR` string, for example `"1.2"`. Set it to Shared.GameLogic's generated
  `SglIdentity.EngineContract`, for example
  `new NetworkSettings { SglId = SglIdentity.Id, EngineContract = SglIdentity.EngineContract }`.
  The package does not read `SglIdentity` itself. **Empty means "not advertised"**. After you bump
  Shared.GameLogic, regenerate `SglIdentity.cs` so both constants follow the new build.
- **What is sent.** `GatewayClient` puts `NetworkSettings.SglId` and `EngineContract` into the
  `enter_world` request (`EnterWorldRequest.sgl_id`, `engine_contract`). The gateway answers a
  refusal with the server's own values (`EnterWorldResponse.server_sgl_id`,
  `server_engine_contract`).
- **Rule.** The ids must be equal. The engine contracts are compatible when the MAJOR parts are equal
  and the server MINOR is greater than or equal to the client MINOR. An empty value on either side
  is admitted, unless the gateway runs with `--require-sgl-id`; then an empty client id is refused.
- **Refusals.** The connect fails with a `NetworkException`. `Refusal` is a `NetworkRefusal`
  (`None`, `SglVersionMismatch`, `EngineContractMismatch`). `ServerError` is `sgl_version_mismatch`
  or `engine_contract_mismatch` (`KickReasons.EngineContractMismatch`). `ClientSglId` and
  `ServerSglId` carry both ids; `ClientEngineContract` and `ServerEngineContract` carry both
  contracts. `IsSglVersionMismatch` and `IsEngineContractMismatch` are shortcuts. `FailureClassifier`
  marks them `FailureKind.SglVersionMismatch` and `FailureKind.EngineContractMismatch`. Both are
  permanent: the join loop and the reconnect policy **never retry** them.

```csharp
try
{
    await client.ConnectAsync("map_01", ct);
}
catch (NetworkException ex)
{
    switch (ex.Refusal)
    {
        case NetworkRefusal.SglVersionMismatch:
            ShowUpdateClient(ex.ClientSglId, ex.ServerSglId);
            break;
        case NetworkRefusal.EngineContractMismatch:
            ShowUpdateClient(ex.ClientEngineContract, ex.ServerEngineContract);
            break;
        default:
            throw;
    }
}
```

`WireProtocolVersion.Current` stays 3. A client that leaves both settings empty sends the legacy
request, byte for byte.

## Heartbeat — implemented once

Both hops ping every **10 s** and drop a peer after **30 s** without a pong, so
`WireConnection` implements it once and both use it. Ours replies to a `ping`
regardless of session state, exactly as both servers do, and the delay is
`DelayType.Realtime` (`NetworkSettings.HeartbeatScheduler`) so a paused or slowed
game is not dropped at 30 s.

**Elapsed time is monotonic.** Heartbeat age, RTT and the reconnect budget read
`NetworkSettings.MonotonicClock` — a process `Stopwatch` by default — never
`DateTime.UtcNow`. A phone that NTP-syncs mid-session, or a laptop that corrects
its clock on resume, steps the wall clock by minutes or hours; on a wall-clock
implementation that step *was* the pong age, and the link was declared dead on
the next tick (0.30.0 and earlier). The wall clock still fills the protocol's
`timestamp` fields — the server echoes ours back in `pong`, and it is matched to
the ping in flight by equality only, then the RTT is taken on the monotonic
clock. `WireConnectionClockTests` stages a ±1 h step and shows nothing happens.

The gateway pings from the moment it accepts the socket, so a heartbeat can land
in the middle of the handshake, before the loops start. `GatewayClient` answers
those inline while waiting for the frame it came for.

## Eviction: `kick` then `disconnect` is **one** event

```
gateway -> client   kick(15)        {reason}
gateway -> client   disconnect(9)   {same reason}
                    <FIN>
```

`WireConnection` reports `DisconnectCause.Kicked` on the `kick`, sets an
`_evicted` flag, and **ignores** the `disconnect` that follows. Without that flag
every eviction is reported twice. The subsequent FIN is ignored too: `Closed` is
raised exactly once per connection, guarded by an interlocked flag, and the first
cause recorded wins.

An unpaired `disconnect` — a game-server drain (`server_shutdown`), or an
eviction from a gateway build that predates `kick` — is reported as
`DisconnectCause.ServerDisconnect` with its reason. `duplicate_login` and
`server_shutdown` are the only reasons emitted today; anything else is handled
generically.

## A dropped session is detected by silence (0.48.0)

KCP's dead link (20 unacknowledged retransmissions) is not enough after a client freeze. An
acknowledgement read on waking is timed as one long round trip, the RTO grows to seconds, and the
20 retransmissions then take minutes. A client whose session the server had already dropped kept
sending for 31 s, until its heartbeat timeout (S09 soak e26z).

`KcpClientSession` therefore fails the session after `DefaultSilenceTimeoutMs` (5 s) without any
datagram from the server. The failure is a `TransportError`, and `ReconnectPolicy` reconnects as for
any transport error.
An unexpected exception from either socket loop also fails the session with a
`TransportError` reason, so the read path reports the fault instead of leaving a
silent half-open connection.

- **What counts:** only time while the client runs. A `Tick` more than 250 ms after the previous
  one is a freeze and is not counted, so the freeze itself never trips it. The backlog read on
  waking resets the count.
- **Why 5 s:**
  - A live session hears a snapshot every world tick (66.7 ms) and a ping every 10 s.
  - The server's own KCP gives up after 3.45 s at a 30 ms RTO, or 4.6 s at 40 ms.
  - 5 s is past both, and it is 75 world intervals.
- **Before any datagram has arrived:** the check is off. The join timeout and the 60 s idle
  timeout cover that phase.

## Diagnostics: one stats struct, and a supported hook for test tooling

`NetworkClient.GetDiagnostics()` returns a `NetworkClientDiagnostics` value: every counter the client
keeps about its link, read in one call on the main thread, allocating nothing (a test pins 0 B).

| Field | Meaning | 0 means |
|---|---|---|
| `State`, `Generation` | connection state; operation generation | `Disconnected` / no operation yet |
| `ServerProtocolVersion` | wire version the game server announced at join | no session |
| `ServerSglId` | Shared.GameLogic content id the game server echoed at join (a string, never null) | empty: no session, or an old server that does not advertise one |
| `RttMs` | last heartbeat round trip | no pong yet |
| `KcpRtoMs`, `KcpSilenceMs`, `KcpPendingSendSegments` | KCP retransmission timeout, server silence counted so far, unacknowledged send segments | no KCP session, or healthy link |
| `DatagramsReceived`, `DatagramsRejected` | UDP datagrams accepted; discarded (decrypt or checksum failure) | none yet |
| `FramesReceived`, `FramesSent` | frames decoded (all types, heartbeats included); frames handed to the transport | none yet |
| `BytesReceived`, `BytesSent` | frame **body** bytes, as the transport hands them up or takes them: after transport decryption, before the sealed session is opened; no length prefix, no KCP/UDP headers | none yet |
| `SendQueueDrops` | outbound frames dropped because the send queue was full | none dropped |
| `ResyncRequests` | resync (keyframe) requests actually sent, retries included | none sent |
| `StaleSnapshotsDropped` | snapshots at or below the world's tick (`WorldState`) | none dropped |
| `UnresolvedSnapshots` | snapshots refused for an unknown entity handle | none refused |
| `SnapshotsReceived`, `ServerTick`, `AckTick` | snapshots raised; highest server tick and acknowledged input tick | no session |
| `PendingCommands` | command-channel requests awaiting an answer | none pending |
| `ReconnectAttempts` | attempts started over the client's life (each raise of `ReconnectAttemptStarted`) | never retried |

Everything except `ReconnectAttempts` belongs to the **current** session and restarts from 0 after a
reconnect (`Generation` changes); stale snapshots restart with the world, which is reset on every
connect. `NetworkMetrics.Sample(in diagnostics)` turns the running totals into the windowed
`INetworkMetrics` snapshot (bytes per second, snapshot rate, smoothed RTT and jitter), so there is
one source of truth: call `GetDiagnostics()` and `Sample` every frame next to `Tick`. When
`Generation` changes, `Sample` counts the current session totals in full, including when they exceed
the previous session's last totals.
Reconciliation stays on `RecordReconciliation`.

### Hooking a test tool in without reflection

A test lab (frame tap, fault injector, byte counter) needs to put itself between the client and its
transports. The supported way:

```csharp
client.DecorateTransports(inner => new TapFactory(inner));   // before the next join

sealed class TappedTransport : ITransport, IFlushableTransport, ITransportDecorator
{
    public ITransport Inner { get; }            // lets netcode find the KcpTransport underneath
    // ... forward every member to Inner; FlushAsync forwards to Inner as IFlushableTransport
}
```

- `DecorateTransports` wraps the factory used for sessions created from then on (the next join and
  every reconnect); an open session is left alone. `client.TransportFactory` reads the current one.
- Implement `ITransportDecorator` on the wrapper. `GameSessionClient.Kcp`, the KCP fields of
  `GetDiagnostics()` and the join-timeout message then keep working through the wrapper (before,
  `_transport as KcpTransport` failed on a wrapper and read 0).
- Implement `IFlushableTransport` and forward it, or a graceful leave loses its disconnect frame.
- `KcpTransport` exposes `RtoMs`, `AwakeSilentMs`, `SilenceFailures`, `PendingSendSegments`,
  `DatagramsRejected`, `DatagramsReceived` and `FailureReason` publicly; the internal
  `KcpClientSession` no longer needs reading by reflection.

The client TestLab (`FrameReadTap`, `KcpDiagnostics`) used four private accesses; each now has a
supported replacement:

| Private access today | Replacement |
|---|---|
| `NetworkClient`'s private `ITransportFactory` field, read and overwritten | `client.TransportFactory` / `client.DecorateTransports(...)` |
| `KcpTransport`'s private `KcpClientSession` field (by type name) | `KcpTransport.RtoMs`, `AwakeSilentMs`, `SilenceFailures`, `PendingSendSegments`, `DatagramsRejected` |
| `KcpClientSession.RtoMs`, `AwakeSilentMs`, `SilenceFailures`, `PendingSendSegments` read through `PropertyInfo` | the same four on `KcpTransport` (above) |
| `_transport as KcpTransport` defeated by the wrapper (counters read 0) | `ITransportDecorator` on the wrapper; `GameSessionClient.Kcp` unwraps it |

Bytes and the time of each frame read are still seen by wrapping `ReadFrameAsync`, which is a
supported use of the decorator; the cumulative totals are also in `BytesReceived` / `FramesReceived`.

## Leaving: the disconnect frame is delivered (0.48.0)

`WireConnection.Leave` used to queue the `disconnect` frame and close in the same call.
Closing cancelled the write loop before it ran, so the frame was never written, and
`NetworkClient` disposed the socket straight after. The game server only noticed on its KCP
dead-link timeout, and held the entity until then (rpg-factory testlab S08G).

`LeaveAsync` now works in four steps:

1. It writes everything still queued, in order, then the `disconnect` frame, straight to the
   transport **on the calling thread**. It does not go through the write loop (below).
2. Only one transport write runs at a time: the write loop and the leave share a write gate.
   `TcpTransport` reuses one buffer per write and has no lock, so the TCP gateway connection
   (`GatewayClient.Close` leaves it) must not start a second write while the loop's write is
   pending. The leave takes the gate at once when no write is in flight (always so for KCP, whose
   writes complete synchronously) and otherwise waits for that write, then writes. If the
   transport cannot complete a write at once (TCP may not), the leave waits for its own write too.
   Each wait is bounded by `LeaveWriteTimeoutMs` (500 ms): one for the gate, then one per
   frame written (each queued frame and the `disconnect`). When the gate is busy (TCP only),
   the frame is not on the wire before the first suspension, so a goodbye on the gateway
   connection can be lost if the process exits during that wait; the socket close follows.
3. On a transport that implements `IFlushableTransport` (KCP), it waits until the peer has
   acknowledged the frame, for at most `KcpClientSession.CloseFlushBudget`. That budget is
   `min(max(2 x RTO, 100 ms), 500 ms)`: one lost datagram, its retransmission and the
   acknowledgement, with a floor for the frame-bound ARQ timer and a cap so leaving never
   waits on a bad link.
4. It closes.

Step 1 does not use the write loop because the loop resumes on the player loop, and
`Application.Quit` ends it: a scope disposed in the last frame queued the frame, the loop never
ran, and the game server saw a KCP dead link instead of a leave (#182). `KcpClientSession`
flushes on write, so the datagram is on the wire when `LeaveAsync` returns its task. The ack wait
of step 3 needs the player loop, so on quit it is best effort: one datagram can be lost on a
lossy link, and the server then falls back to its dead-link timeout.

`NetworkClient.Dispose` leaves politely too, like `Disconnect`, so a root scope that disposes
the client without calling `Disconnect` first still tells the server. After `Disconnect` nothing
is connected, so a second call sends nothing.

`Leave()` starts that and returns. `GameSessionClient.Leave` hands the connection over to the
leave, which disposes it when done, so disposing the session no longer cuts it off.
`LeaveAcknowledged` reports the outcome. TCP needs no flush: an orderly close sends what is
queued before its FIN.

## Join tokens are single-use

30-second TTL, one `jti` the game server consumes exactly once, and a `sid`
pinned to one server. A retry must call `enter_world` again for a **fresh**
token; replaying one is rejected with `Token already used`, which would turn a
transient failure into a permanent one. `NetworkClient` retries that way, up to
`NetworkSettings.JoinAttempts`.

## Reconnect policy

The game server holds a disconnected player's entity for **30 s** (API.md,
"Heartbeat"), so a client that comes back inside that window lands in its own
body. `ReconnectPolicy` decides, from how the gameplay socket ended, whether to
use that window. The table is the contract; `ReconnectPolicyTests` and `ReconnectDecisionTableTests` pin it. The
table itself lives in the internal `FailureClassifier`, which `ReconnectPolicy` and the first-connect
join loop both ask.

| Session close (`DisconnectCause` / reason) | Action | First try | Budget |
|---|---|---|---|
| `LocalClose` — `Disconnect()`, `Dispose()`, a transfer, a superseded operation | **Never** | — | — |
| `Kicked` with `no_sealed_session` — a `require` server refusing a client that did not seal | **Reconnect at once**: a configuration answer, not an eviction; `NetworkClient` escalates `RequireSealedSession` before it reconnects | immediately | 60 s |
| `Kicked` — `kick`+`disconnect`, any other reason (`duplicate_login` today) | **Never**: the account is playing elsewhere; coming back would evict *that* login | — | — |
| `ServerDisconnect` with `server_shutdown` | **Reconnect after a pause**: a drain hits every client at once, an immediate retry is a storm at a gateway still allocating the replacement | after 1 s + jitter | 60 s |
| `ServerDisconnect` with any other reason (`duplicate_login` from a pre-`kick` build, unknown) | **Never**: the server chose to end it | — | — |
| `PeerClosed`, `HeartbeatTimeout`, `TransportError` — NAT expiry, Wi-Fi hand-off, app suspend, dead socket | **Reconnect at once**, then back off | immediately | 60 s |
| `ProtocolError` — an undecodable frame | **Never**: the same build sends the same frame | — | — |
| **Gateway** close, `Kicked` | Session untouched (ADR-3); `_evicted` set, so the game server's kick that follows (ADR-20) is terminal | — | — |
| **Gateway** close, any other cause | Session untouched; **not retried in place** — see below | — | — |

Toggles: `ReconnectOnServerShutdown` (the `server_shutdown` row) and `ReconnectOnConnectionLoss`
(the `PeerClosed` row), both on by default. Both require an `IAuthProvider`; without one there
is no credential to come back with and the policy is never consulted.

**Schedule.** Round pause = `min(ReconnectDelay × 2^(round−1), ReconnectMaxDelay)`
+ `[0, RetryJitter)`; defaults 1 s, 8 s, 500 ms → 1, 2, 4, 8, 8 … A round whose
pause would end past `ReconnectBudget` (60 s from the close) is not started, and
`ReconnectAttempts` (12) caps the count regardless. A round in flight when the
budget expires is allowed to finish — `ConnectTimeout` and `EnterWorldTimeout`
bound it. Why 60 s and not "inside the 30 s hold": the hold is measured from when the
*server* notices the drop. On a client-side loss the server's own 30 s heartbeat timeout
runs first, so the hold can end ~60 s after the client's close; on a server freeze or
restart the hold does not start until the server is back. Measured 2026-09-07 against a
game server frozen for 45 s (two real clients): with a 25 s budget one client reconnected
and the other gave up after four rounds, seconds before the server re-registered, while its
hold was still ahead. 60 s covers both shapes; past it the hold is gone and a fresh login
is the honest path.
Note that a client-side `HeartbeatTimeout` is itself detected 30 s after the last
pong; the server times out at about the same moment and *its* hold starts then,
so the budget still applies from the client's close — but if the server saw a
RST long before the client noticed silence, the hold may already be spent and
the rejoin creates a body from persisted state.

**Every round re-authenticates.** The join token that got us in was consumed by
that join, and the gateway destroyed its session record when our socket died, so
each round runs the full two-hop flow through `IAuthProvider.GetJwtAsync` — a
provider with a cached, still-valid JWT answers without traffic; a cold re-auth
is the provider's business. `NakamaAuthProvider` mints a fresh gateway token per
call.

**Initial gateway authentication also retries transient failures.** Before the
first world entry (including a map transfer), a failed gateway dial or
authentication classified as transient by `ReconnectPolicy.IsPermanentFailure`
gets a fresh gateway connection and the same bounded exponential backoff, jitter,
attempt cap and budget above. With defaults, a fast refusal can keep login in
`Authenticating` for about one minute before failure. `ReconnectProgress` and
`ReconnectAttemptStarted` report these retries, and a warning log records each
failed attempt; exhaustion is logged once with the final attempt count and elapsed
time. Permanent auth refusals, protocol-version mismatches and pinned TLS
certificate mismatches fail immediately; cancellation stops the delay or
connection attempt promptly. `ReconnectOnConnectionLoss = false` only disables
session-loss reconnects and does not disable these first-connect retries. The
client remains in `Authenticating` while it waits, so consumers can display retry
progress during the initial login.

**Stopping early.** A round that fails with one of the servers' *permanent*
answers ends the loop at once, so the real error surfaces instead of 60 s of
identical refusals (`ReconnectPolicy.IsPermanentFailure`):

| Server error string | Source | Meaning |
|---|---|---|
| `invalid token` | gateway `auth_resp` | the provider's JWT is refused; a new round gets the same answer — re-login |
| `invalid auth request` | gateway `auth_resp` | malformed auth frame: a client bug |
| `map is not available` | gateway `enter_world_resp` | no fleet hosts the map |
| any `InvalidOperationException` from the provider | `IAuthProvider` | no credential could be produced (Nakama refused, RPC returned no token) |
| `TlsPinMismatchException` | `TcpTransport` TLS handshake | the gateway presented a certificate that does not match the configured pin; retrying cannot change it |

Everything else — `session expired`, `rate limited`, `not authenticated`,
`server is starting, retry shortly`, `no server available for map`,
`Server is full`, `Token already used`, unknown strings — is retried until the
budget ends. The server's error set is the server's to extend; wrongly retrying
a terminal error costs the budget, wrongly aborting a transient one costs the
player their body.

**After the budget.** `State` is `Ended`, `ReconnectFailed` fires with a
`ReconnectExhaustedException` (`Attempts`, `Elapsed`, `Permanent`, the last
failure as `InnerException`), and nothing more happens. The caller shows a
"connection lost" screen with a retry; a later `ConnectAsync` is a fresh login
and, if the hold has expired, joins a body rebuilt from persisted state.

**Progress.** `ReconnectProgress(ReconnectionProgress)` fires when a round is
scheduled (attempt, cap, pause in seconds), `ReconnectAttemptStarted(int)` when
its pause ends, `Reconnected` on landing. These first two events also fire for
first-connect retries (including direct-JWT connects without an auth provider);
the client remains `Authenticating` during those pauses. During session recovery,
`State` is `Reconnecting` during pauses and walks `Authenticating → Assigning →
Joining` during each round; `IsReconnecting` is true for the whole loop.

Reconnect lifecycle callbacks are isolated per subscriber: a faulty progress,
attempt-start or reconnected handler is logged and cannot turn a successful join
into another attempt. Before a retry, the previous gateway and gameplay
connections are torn down. The same per-subscriber guard applies to snapshot,
push, command-result, state and close notifications; these application callbacks
do not close the transport. Failures include the exception type and stack trace,
including when a subscriber throws `OperationCanceledException`; cancellation of
the network operation itself remains governed by its own token.

**Why the gateway link is not retried in place.** Losing the gateway socket
while the game session is up costs only eviction notices. Re-authenticating
would create a *new* gateway session for the same user — and if the gateway has
not yet noticed our old socket die (client-side heartbeat timeout, asymmetric
partition), `handleAuth` finds the old session, publishes `session_superseded`
for its join-token `jti` (ADR-20), and the game server kicks **our own live
session**. So a gateway drop raises `GatewayClosed` and nothing else; the link
comes back with the next connect, reconnect or transfer, all of which redo both
hops anyway.

### One operation at a time

Every `ConnectAsync`, `TransferToMapAsync`, `Disconnect()`, `Dispose()` and
reconnect round starts a new *operation generation*. Each async flow captures
its generation and re-checks it (and its `CancellationToken`) after every await;
a flow that resumes superseded — the user cancelled and logged in again, a
reconnect round was overtaken by a transfer — throws `OperationCanceledException`
and touches no shared state. Connections are owned by the flow that dialed them
until the join lands: the gateway and session objects are locals, committed to
the client only at `InWorld`, and a `finally` disposes both on any exit before
that point. So a cancel during auth, a refused assignment, a timed-out join and a
provider that throws all leave `State == Disconnected` with both sockets closed,
and a stale completion can never flip state or leak a socket
(`NetworkClientRecoveryTests`).

## Snapshots and entity-handle interning

Snapshots are delta-encoded. `full = true` is a keyframe: the complete AOI set,
and everything not listed is discarded. `full = false` carries only changed
entities plus a `removed` list of ids.

On the Protobuf wire, entity ids are **interned**: `id` appears only on the
message introducing a `handle`, and later mentions carry the handle alone.
Handles are allocated from 1, reset at every keyframe, and never reused within an
interval. The JSON encoding never interns, so on today's JSON path every entity
carries its id — the resolver is still in the path so that turning Protobuf on
changes nothing above it.

`SnapshotResolver` implements the rules, and one of them decides the design:

> **If a handle does not resolve, do not guess.** Apply nothing from that
> snapshot and send `resync`.

Not "skip the entity", not "use the last one seen". A wrong resolution renders a
real entity in the wrong place and nothing detects it; absent state is loud and
self-repairing. A resolve failure therefore rejects the **whole** snapshot,
records no new bindings, and triggers one `resync` — repeated requests are
suppressed until a keyframe arrives, because a resync costs a full AOI snapshot.
If the requested keyframe does not resolve, another request is sent after the
configurable `NetworkSettings.KeyframeRetryInterval` (2 seconds by default),
after processing a later snapshot. The interval must be positive; assigning zero or a negative
value throws `ArgumentOutOfRangeException`. A full keyframe arriving at the timeout
clears the latch before the retry check, so it does not trigger a redundant
request.

On a keyframe the handle table is cleared **before** resolving, so a handle-only
entity on a keyframe is unresolvable rather than resolved against the previous
interval's bindings. (The Go reference implementation clears it *after*; see
below.)

`ack_tick` is surfaced on `GameSessionClient.AckTick` and on every
`ResolvedSnapshot`, monotonically — a snapshot that omits it carries zero and
must never lower it. Nothing here consumes it: it is the reconciliation anchor
for the prediction workstream.

**The merge is deliberately not implemented here.** `ResolvedSnapshot` is handed
out with ids resolved, and reconstructing world state from keyframes and deltas
is `Shared.GameLogic.Systems.SnapshotMerger`'s job — the same code the server was
diffed against. A second copy in the client is the divergence ADR-10 exists to
prevent.

### Buffer reuse on the receive path

Decoding one snapshot used to build four copies of the entity list: the Protobuf
objects the parser produces, the hand-written `Msg.EntitySnapshot` objects the
codec converts them into, the resolver's `List<ResolvedEntity>`, and
`WorldState`'s `EntitySnapshotData[]`. Two of those four are now reused
(Cuvara/IndieRPGMMOAdventure#61), which is worth knowing about because both come
with a contract.

**`ProtobufWireCodec` can pool the decoded snapshot, and does not by default.**
`ProtobufWireCodec.CreatePooled()` makes every snapshot decode return the *same*
`SnapshotMessage` instance, refilled — so the previous decode's result is
invalidated by the next one. `WireConnection` builds its inbound decoder that way,
because its read loop raises `FrameReceived` synchronously and the only snapshot
consumer, `GameSessionClient.OnFrame`, resolves the message and retains nothing
from it. `new ProtobufWireCodec()` keeps the old behaviour, and that is the one to
use anywhere two decoded snapshots are held at once — a test comparing a keyframe
against a delta, for instance.

It is a static factory that sets a field, rather than a constructor overload, and
that is load-bearing. `RegisterNetworking` registers the type as
`builder.Register<ProtobufWireCodec>(Lifetime.Singleton)`, and VContainer's
`TypeAnalyzer` picks a constructor by reflection, takes the **greediest** one, and
resolves its parameters out of the container. A `ProtobufWireCodec(bool)` overload
therefore breaks `RegisterNetworking` at resolve time with

```
VContainerException : Failed to resolve Cuvara.Netcode.Codec.ProtobufWireCodec
  : No such registration of type: System.Boolean
```

**Making that constructor `private` does not help** — VContainer reflects with
`BindingFlags.NonPublic` included, so a private overload is still selected, and the
identical failure comes back. So: **`ProtobufWireCodec` must have exactly one
constructor, of any accessibility, and it must be parameterless.**
`SnapshotPipelineReuseTests` asserts that by reflection, with `NonPublic` in the
mask. Marking the constructor `[Inject]` would also fix it and is the wrong fix: it
would make the Codec assembly depend on VContainer, which is optional here — the
`no-vcontainer` install probe exists to keep it that way.

Note that `WireConnection` builds its own inbound Protobuf codec even when the
outbound codec is already Protobuf, rather than aliasing it. The outbound codec is
registered as a DI **singleton** and is shared by the gateway and game-session
connections, so a decode buffer living on it would be shared between two read
loops.

**`WorldState` reuses its conversion buffers only on an exact length match.**
`SnapshotData` carries an array and no count, and `SnapshotMerger` iterates every
element, so a buffer longer than the snapshot would replay its tail — real
entities, at last tick's positions, resurrected after a despawn. Clearing the tail
is no better, because a zeroed `EntitySnapshotData` has a null id and the merger
would key its dictionary on it. So the reuse hits when the entity count repeats
and not otherwise, which on a settled AOI is most ticks and on a churning one is
few. The buffers never escape the class.

Neither the resolver's entity list nor the transport's frame buffer is pooled.
`ResolvedSnapshot` is published to `SnapshotReceived` subscribers this package
does not control, and recycling a list handed to an unknown consumer is not a
change that can be made from inside the package. The transport's per-frame
`byte[]` (now `FrameBuffer.TryTakeFrame`) is poolable in principle — neither codec
retains it — but `ITransport.ReadFrameAsync` returns a `byte[]` and no length, so
pooling it means changing that signature and every implementation and caller.

Measured on the decode→resolve→apply path, 50 entities per delta, allocations per
snapshot: **18,208 B → 10,512 B** when the entity count is steady, and
**10,025 B → 7,353 B** when it varies. `SnapshotPipelineReuseTests` guards the
content, not the byte counts.

`SnapshotPipelineReuseTests` now also runs in `Tests~/Headless`. The headless
project compiles the codec and generated protocol sources and references the
vendored `Runtime/Plugins/Google.Protobuf.dll`. As with the prediction tests,
`Shared.GameLogic` must be available through `SglDir`; the default points at the
sibling server checkout, while CI checks out the package-pinned tag and passes
`-p:SglDir=...` explicitly. For a local run, pass `-p:SglDir=<path-to-Shared.GameLogic>`
when that sibling checkout is not present.

## Remote entity interpolation

Remote entities are not drawn where the newest snapshot put them. They are drawn where
the world was a fixed moment ago, and that moment advances with a clock of the client's
own rather than with packet arrivals. The code is
`Runtime/Interpolation/`; `WorldViewBinder` calls it, and the DOTS path will call the
same `SnapshotInterpolation.Evaluate` from a Burst job rather than reimplement it.

| Type | What it is |
|---|---|
| `InterpolationSample` | one received state: `Tick`, `ReceiveTime`, `X`, `Y`, `Z` (height of the feet; the XY overloads of `SnapshotInterpolation` discard it) |
| `InterpolationConfig` | every tunable, blittable so a Burst job can read it |
| `InterpolationClock` | the render moment, in fractional server ticks — **one per connection** |
| `ISampleBuffer` | read-only view of one entity's samples, oldest first |
| `SnapshotInterpolation` | the math: bracket by tick, lerp, extrapolate to a cap |
| `InterpolationRing` | ring index arithmetic and the strictly-increasing-tick admission rule |

**Ticks place a sample; receive time does not.** The tick is the server's statement of
when a state was true. The receive time is a statement about the network and carries
every millisecond of queueing, batching and scheduling jitter between the two machines.
`ReceiveTime` is kept only so the clock can measure how long a tick takes in real
seconds — `arrivalGap / tickGap`, per tick and not per snapshot, which is why a dropped
snapshot does not move the estimate: the gap doubled and so did the tick delta.

**The clock is steered, never snapped.** `RenderTick` advances with real frame time and
is pulled toward `NewestTick - TargetDelay / SecondsPerTick` by running slightly fast or
slightly slow, capped at `MaxClockRateAdjust`. The rate is `1 + adjust` and is floored
above zero, so `RenderTick` is strictly increasing for any positive frame delta. That
single invariant is what makes "a remote entity never steps backwards between frames"
a property of the design rather than a hope: the rendered position is a monotonic
function of a monotonic clock along a fixed path.

Because the target moves only when the server advances a tick — an exact integer off the
wire — arrival jitter cannot move it. The effective delay settles about half a tick
beyond `TargetDelay`, because the target steps on arrivals while the clock runs
continuously; that is 33 ms at 15 Hz and is the price of a target nothing can jitter.

### The numbers, and why

| Field | Default | Why |
|---|---|---|
| `TargetDelay` | 100 ms | ~1.5 snapshot intervals at 15 Hz. One interval is the *minimum* that can work — below it there is often no newer sample to interpolate toward. The extra half-interval is the jitter margin, sized against the measured 8-13 ms RTT spread plus ±16 ms of scheduling jitter on a 60 Hz client. |
| `MaxExtrapolation` | 50 ms | Under one interval. Reaching the newest sample at all means the stream has been quiet for longer than the jitter buffer was built for, so this is a real interruption, not jitter. A small carry-over stops one dropped packet reading as a freeze; more would be inventing motion. |
| `ExtrapolationHold` | 150 ms | How long the cap is held before the entity eases back onto its newest sample. An entity that stops gets no newer sample (none is pushed for an unchanged position), so without it a stopped entity was drawn past where it stopped forever. Longer than a withheld snapshot leaves the clock past the newest sample, so slow replication bands still move smoothly. `double.PositiveInfinity` = old behaviour. |
| `ExtrapolationSettle` | 100 ms | Duration of the ease back (smoothstep). Zero snaps back in one frame. |
| `MaxExtrapolationSpan` | 250 ms | A last segment longer than this is not a velocity: the entity stood still in between, then moved or was teleported. Not carried. Zero disables the check. |
| `MaxExtrapolationSpeed` | 0 (off) | World units per second; a faster last segment is a teleport (respawn, portal) and is not carried. Opt-in: set it a few times above the game's fastest legitimate speed. |
| `ClockCatchUpRate` | 1.0 /s | 100 ms of clock error asks for a 10 % rate change. |
| `MaxClockRateAdjust` | 0.10 | 10 % time dilation is below what a player sees on another avatar, and capping it is what keeps catch-up from being a snap under another name. |
| `RingCapacity` | 8 | ~0.53 s at 15 Hz, far above the 1.5 intervals `TargetDelay` needs, so a batched TCP read is buffered rather than dropped. Also the size that keeps a DOTS `DynamicBuffer` in chunk memory (8 × 24 B). |

Configure with the `WorldViewBinder(IEntityView, LocalMovePredictor, IViewClock,
InterpolationConfig)` overload; every other overload uses `InterpolationConfig.Default`.
Any non-positive field is replaced by its default, because `default(InterpolationConfig)`
is all zeroes and a zero interval divides by zero. `MaxExtrapolation` is exempt — zero
there is a deliberate "never extrapolate". It is a struct and not a `ScriptableObject`
on purpose: a `[BurstCompile]` job cannot follow a managed asset reference.

**The local player is not interpolated and pays none of this delay.** It renders at the
newest received position, or at the predicted one when a `LocalMovePredictor` is
supplied. The jitter buffer is for entities whose smoothness is worth a delay; the one
the player is holding a key to move is not one of them.

### What this replaced, and what a player used to see

The interpolation factor used to be `(now - arrivalTime) / measuredArrivalInterval`, with
the arrival stamped and the factor read in the same pass — so the phase restarted at zero
on every snapshot, whatever the previous frame had drawn. Three visible consequences,
each now covered by a test in `Tests/Editor/RemoteInterpolationContinuityTests.cs`:

- **An early snapshot lurched the avatar forward.** The unrendered remainder of the
  current segment was discarded. Measured at 4.3× a normal frame's travel in a single
  frame, on ordinary jitter with no packet loss. Note the direction: *forward*, not
  backward — a test asserting only "never moves backwards" passes on the old code here.
- **A late snapshot stalled and then stepped back.** The factor ran to a `t <= 1.2` clamp,
  the entity froze, and the arriving snapshot reset the phase to zero — undoing the
  extrapolated fifth of a segment instead of absorbing it. That is rubber-banding.
- **One dropped snapshot rendered at over 1.5× speed and then froze.** The doubled
  position delta was divided by an EMA of arrival intervals that had moved only 30 % of
  the way toward the doubled gap.

None of the three can recur by construction: the clock is not reset by an arrival, an
early sample waits in the ring instead of displacing the one being rendered, and
bracketing by tick means a two-tick segment is given two ticks' worth of time.

### Watching it, rather than reading it — `Samples~/InterpolationProbe`

The numbers above are the tests' numbers, and numbers are not what the change was about.
The **Interpolation Probe** sample drives a synthetic 15 Hz stream into this core — no
server, no network — and renders it beside the pre-0.19 algorithm, so the lurch, the
rubber-band and the sprint are visible as a difference between two dots. Buttons inject
each of the three perturbations, a jitter slider runs to ±150 ms, and the readout reports
the frame step, the largest step, whether anything went backwards, and the current render
delay against the newest sample.

Two things it makes visible that no assertion in this section does. **Where the buffer
runs out**: at ±100 ms of arrival jitter against a 100 ms `TargetDelay`, the largest
single-frame step goes from 1.25× the median to 4.52×. And **what survives past that**:
at ±150 ms the motion is visibly uneven and has still not stepped backwards, because the
clock rate is floored above zero whatever the config says.

The old algorithm is duplicated inside that sample so the comparison can exist at all. It
lives in `Samples~/InterpolationProbe/Scripts/ObsoleteResetOnArrivalInterpolator.cs` under
a banner saying so, is referenced from nothing under `Runtime/`, and must never be reused.

## Remote entity interpolation

Remote entities are not drawn where the newest snapshot put them. They are drawn where
the world was a fixed moment ago, and that moment advances with a clock of the client's
own rather than with packet arrivals. The code is
`Runtime/Interpolation/`; `WorldViewBinder` calls it, and the DOTS path will call the
same `SnapshotInterpolation.Evaluate` from a Burst job rather than reimplement it.

| Type | What it is |
|---|---|
| `InterpolationSample` | one received state: `Tick`, `ReceiveTime`, `X`, `Y`, `Z` (height of the feet; the XY overloads of `SnapshotInterpolation` discard it) |
| `InterpolationConfig` | every tunable, blittable so a Burst job can read it |
| `InterpolationClock` | the render moment, in fractional server ticks — **one per connection** |
| `ISampleBuffer` | read-only view of one entity's samples, oldest first |
| `SnapshotInterpolation` | the math: bracket by tick, lerp, extrapolate to a cap |
| `InterpolationRing` | ring index arithmetic and the strictly-increasing-tick admission rule |

**Ticks place a sample; receive time does not.** The tick is the server's statement of
when a state was true. The receive time is a statement about the network and carries
every millisecond of queueing, batching and scheduling jitter between the two machines.
`ReceiveTime` is kept only so the clock can measure how long a tick takes in real
seconds — `arrivalGap / tickGap`, per tick and not per snapshot, which is why a dropped
snapshot does not move the estimate: the gap doubled and so did the tick delta.

**The clock is steered, never snapped.** `RenderTick` advances with real frame time and
is pulled toward `NewestTick - TargetDelay / SecondsPerTick` by running slightly fast or
slightly slow, capped at `MaxClockRateAdjust`. The rate is `1 + adjust` and is floored
above zero, so `RenderTick` is strictly increasing for any positive frame delta. That
single invariant is what makes "a remote entity never steps backwards between frames"
a property of the design rather than a hope: the rendered position is a monotonic
function of a monotonic clock along a fixed path.

Because the target moves only when the server advances a tick — an exact integer off the
wire — arrival jitter cannot move it. The effective delay settles about half a tick
beyond `TargetDelay`, because the target steps on arrivals while the clock runs
continuously; that is 33 ms at 15 Hz and is the price of a target nothing can jitter.

### The numbers, and why

| Field | Default | Why |
|---|---|---|
| `TargetDelay` | 100 ms | ~1.5 snapshot intervals at 15 Hz. One interval is the *minimum* that can work — below it there is often no newer sample to interpolate toward. The extra half-interval is the jitter margin, sized against the measured 8-13 ms RTT spread plus ±16 ms of scheduling jitter on a 60 Hz client. |
| `MaxExtrapolation` | 50 ms | Under one interval. Reaching the newest sample at all means the stream has been quiet for longer than the jitter buffer was built for, so this is a real interruption, not jitter. A small carry-over stops one dropped packet reading as a freeze; more would be inventing motion. |
| `ExtrapolationHold` | 150 ms | How long the cap is held before the entity eases back onto its newest sample. An entity that stops gets no newer sample (none is pushed for an unchanged position), so without it a stopped entity was drawn past where it stopped forever. Longer than a withheld snapshot leaves the clock past the newest sample, so slow replication bands still move smoothly. `double.PositiveInfinity` = old behaviour. |
| `ExtrapolationSettle` | 100 ms | Duration of the ease back (smoothstep). Zero snaps back in one frame. |
| `MaxExtrapolationSpan` | 250 ms | A last segment longer than this is not a velocity: the entity stood still in between, then moved or was teleported. Not carried. Zero disables the check. |
| `MaxExtrapolationSpeed` | 0 (off) | World units per second; a faster last segment is a teleport (respawn, portal) and is not carried. Opt-in: set it a few times above the game's fastest legitimate speed. |
| `ClockCatchUpRate` | 1.0 /s | 100 ms of clock error asks for a 10 % rate change. |
| `MaxClockRateAdjust` | 0.10 | 10 % time dilation is below what a player sees on another avatar, and capping it is what keeps catch-up from being a snap under another name. |
| `RingCapacity` | 8 | ~0.53 s at 15 Hz, far above the 1.5 intervals `TargetDelay` needs, so a batched TCP read is buffered rather than dropped. Also the size that keeps a DOTS `DynamicBuffer` in chunk memory (8 × 24 B). |

Configure with the `WorldViewBinder(IEntityView, LocalMovePredictor, IViewClock,
InterpolationConfig)` overload; every other overload uses `InterpolationConfig.Default`.
Any non-positive field is replaced by its default, because `default(InterpolationConfig)`
is all zeroes and a zero interval divides by zero. `MaxExtrapolation` is exempt — zero
there is a deliberate "never extrapolate". It is a struct and not a `ScriptableObject`
on purpose: a `[BurstCompile]` job cannot follow a managed asset reference.

**The local player is not interpolated and pays none of this delay.** It renders at the
newest received position, or at the predicted one when a `LocalMovePredictor` is
supplied. The jitter buffer is for entities whose smoothness is worth a delay; the one
the player is holding a key to move is not one of them.

### What this replaced, and what a player used to see

The interpolation factor used to be `(now - arrivalTime) / measuredArrivalInterval`, with
the arrival stamped and the factor read in the same pass — so the phase restarted at zero
on every snapshot, whatever the previous frame had drawn. Three visible consequences,
each now covered by a test in `Tests/Editor/RemoteInterpolationContinuityTests.cs`:

- **An early snapshot lurched the avatar forward.** The unrendered remainder of the
  current segment was discarded. Measured at 4.3× a normal frame's travel in a single
  frame, on ordinary jitter with no packet loss. Note the direction: *forward*, not
  backward — a test asserting only "never moves backwards" passes on the old code here.
- **A late snapshot stalled and then stepped back.** The factor ran to a `t <= 1.2` clamp,
  the entity froze, and the arriving snapshot reset the phase to zero — undoing the
  extrapolated fifth of a segment instead of absorbing it. That is rubber-banding.
- **One dropped snapshot rendered at over 1.5× speed and then froze.** The doubled
  position delta was divided by an EMA of arrival intervals that had moved only 30 % of
  the way toward the doubled gap.

None of the three can recur by construction: the clock is not reset by an arrival, an
early sample waits in the ring instead of displacing the one being rendered, and
bracketing by tick means a two-tick segment is given two ticks' worth of time.

## Prediction and reconciliation (0.5.0)

Local player **movement** is predicted. Nothing else is.

### The loop

```
on input:     tick it, send it, buffer it, apply it to the predicted position NOW
on snapshot:  drop inputs with tick <= AckTick
              rewind to the server's authoritative local position
              replay every buffered input that remains
```

`AckTick` is "the newest input tick the server accepted for this player". It has been
on the wire and surfaced on `WorldState` since 0.3.0; **the server needed no change for
any of this.**

### Wiring it up

```csharp
// The tick rate is the server's BASE tick rate (60 Hz by default), not its 15 Hz
// world/snapshot rate. Registered before the join, so a placeholder here...
var predictor = new LocalMovePredictor(
    new PredictionSettings(tickRate: 60, speed: 5f, MapBounds.Default));

// ...replaced by the server's advertised rate after EVERY join, next to the model:
predictor.UseServerProtocol(client.ServerProtocolVersion);
predictor.UseServerTickRate(client.TickRate);

var binder = new WorldViewBinder(view, predictor);

// per input, immediately after sending it, same tick and same vector
session.SendInput(tick, moveX, moveY, attackTarget);
predictor.RecordInput(tick, moveX, moveY);

// per FRAME, from Update or equivalent — required, see below
binder.Tick(client.World, client.UserId);
binder.AdvanceFrame(Time.deltaTime);
```

The binder calls `Reconcile` itself when a snapshot arrives, and since 0.16.0 it also
calls `SeedBaseTick` — **if you bind views yourself rather than through the binder, that
call is yours to make**; see "The prediction contract you must not 'fix'" below. **You must
call `AdvanceFrame` once per rendered frame.** Pass no predictor and the local entity
renders at the newest received position, which is 0.4.0's behaviour.

### The predictor's tick rate is the server's, adopted after the join

`LocalMovePredictor` steps once per **base** tick and labels its history with base ticks in
the server's tick space (snapshot `tick`, `ack_applied_tick`, `SeedBaseTick`). Its rate must be
the rate the server simulates at — `GameSessionClient.TickRate` / `NetworkClient.TickRate`
from the join reply — and a composition root that registers the predictor before any join
cannot know it. **Call `UseServerTickRate(client.TickRate)` after every join, before the first
reconcile**, next to `UseServerProtocol`. Same rate: nothing changes, so it is safe on every
join. Different rate: the timestep, `MaxBankedTicks` and `MaxCatchUpTicks` are re-derived and the
predictor is `Reset`. Zero ("not sent") keeps the constructed rate.

**What skipping it costs, measured** (rpg-factory testlab run `20261022T042952Z-S09-h87z`): a
game built its predictor with `GameConstants.DefaultTickRate` — **15**, the world rate —
against a 60 Hz server. The 15 Hz clock, steered onto a 60 Hz tick line, fell 45 ticks a
second behind and hard-resynchronised about once a second (dropping pending inputs and the
hold); nearly every reconcile missed the history; corrections came in whole 15 Hz steps
(`LastCorrection` **0.333** = four 60 Hz steps, on about half of all snapshots,
`SmoothedCorrections` climbing at the snapshot rate); and a burst of late snapshots drew the
local player **1.64 units in one frame**. No counter names that as a rate problem;
`PredictionClockSteering.PredictorRateDisagrees` now does (the measured tick stream against
`TickRateHz`, 15% tolerance). Pinned by `PredictorTickRateTests`.

### Why `AdvanceFrame` is not optional

Snapshot processing advances prediction once per arriving snapshot — the **world**
rate, 15 Hz at the default configuration. A client that renders only from it shows
the avatar perfectly still between snapshots and moving the whole interval at once on
the frame one lands, however fast it is drawing.

Nothing reports this as an error. Positions are correct, corrections are zero, and
latency to first visible movement is unaffected; the only symptom is that motion is
not smooth. It appears in frame-delta burstiness as roughly *frames per snapshot
interval* — about 20 at 300 fps — and it is indistinguishable from having no
prediction at all, because spreading a step across an interval achieves nothing when
nothing samples the position during that interval.

`AdvanceFrame` no-ops safely before a local entity exists and when there is no
predictor, so it can be called unconditionally.

**That wiring is for views that render whatever `SetState` hands them** —
`GameObjectEntityView`, the WorldView sample, and this package's own DOTS sample, which
uses its own view rather than the adapter.

### Do NOT pass a predictor to the binder when using the `com.cuvara.dots` adapter

That adapter treats the position from `SetState` as **authoritative** and stores it in a
`ReconciliationAnchor` component — "what the server said", the value a predictor rewinds
to. Hand it a predicted position and the anchor holds a predicted value under a name that
promises authority. **Nothing detects this.** The entity renders correctly; the damage
appears only when something reads the anchor and rewinds to a position its own prediction
produced, which reads as float divergence and gets debugged as one, in the wrong package.

There, the predictor is driven from the DOTS side instead:

```csharp
// one-argument constructor — the binder must not touch the local position
var binder = new WorldViewBinder(view);

// in a DOTS system, per snapshot, for the local entity:
var anchor = em.GetComponentData<ReconciliationAnchor>(entity);

predictor.Reconcile(anchor.ServerPosition.ToVec2(), world.AckTick);  // position + tick, paired here
predictor.Advance(SystemAPI.Time.DeltaTime);

localTransform.Position = mapping.ToWorld(predictor.Position.X, predictor.Position.Y);
```

`ServerPosition` is the raw `(x, y)` the server sent, stored verbatim by the adapter before
any arithmetic. `Position` on the same component is the world-space projection, which is
what `LocalTransform` wants and **not** what the predictor wants — see below.
`ToVec2()` is `SimConversions` in `Cuvara.DOTS.GameLogic`, the one place `float2` and
`Vec2` meet.

The system claims `LocalTransform` with a `PredictedTransform` marker so the adapter stops
writing it, and **removes the marker when it stops predicting** — spectate, death, or
`IsEnabled == false` — otherwise the transform has no writer at all and the entity freezes.
That is the marker's own failure mode reached from the opposite direction, and it shows up
in a build rather than in CI.

**Why the anchor carries the server-space position at all, rather than the system
projecting the world one back.** `LocalMovePredictor` works in the server's 2D space:
`MovementSystem.TryMove` clamps to `MapBounds`, which the server expresses in its own
coordinates, and that clamp is part of the arithmetic the golden vectors pin. A float round
trip through `SnapshotSpaceMapping` is **not bit-exact**, so recovering the anchor by
inverse projection would integrate from a position the server never held — a sub-ULP error
in the one system whose entire justification is bit-exactness, and one that presents as FMA
contraction and gets debugged as such, in the wrong package. `SnapshotSpaceMapping`
deliberately has no inverse, so the round trip is out of reach rather than merely
discouraged, and there is a test on the dots side with a `1e7` origin offset asserting
`ServerPosition` survives the mapping that would visibly lose precision.

### One predictor instance, owned at the composition root

`RecordInput` is called by whatever sends input; `Reconcile` by whatever consumes snapshots.
**They must be the same object.** Two instances is silent: the recording one is never
reconciled and drifts, the reconciling one has an empty buffer, replays nothing, and returns
the authoritative position every time. Nothing throws and no counter looks wrong — prediction
simply appears to do nothing, and the search starts in the replay arithmetic, which is fine.
Register it in the DI scope and inject it into both.

### Replay runs the server's code, not a copy of it

`MovementSystem.TryMove` — the exact entry point the server's `InputHandler` calls.
It runs `ResolveDirection` then `Integrate` internally, and **skipping either is a
silent bug**:

- `Integrate` splits its multiply-add into separate float locals to deny the JIT an FMA
  contraction, which rounds once instead of twice. A hand-written
  `pos += dir * speed * dt` re-introduces exactly the divergence that split prevents,
  in the last place — it drifts rather than fails.
- `ResolveDirection` normalizes magnitudes above 1, so raw diagonal `(1,1)` moves at
  unit speed. Calling `Integrate` directly with it predicts **41% too fast**.

`LocalMovePredictorTests` asserts **exact** float equality against a reference walk
built from the same `TryMove`. A tolerance would hide the bug being guarded against.

### Refusing is a feature

`PredictionSettings` defaults nothing. Tick rate, speed and bounds must all be stated,
and unusable values produce a predictor whose `IsEnabled` is false — it predicts
nothing and the binder falls back to rendering server positions.

Prediction against a wrong speed does not fail. It produces a position wrong by a
little every tick, corrected by every snapshot, which a player reads as rubber-banding
and a developer reads as a network problem. An absence is diagnosable; an approximation
is not.

**Speed was the weak joint, and the wire now carries it.** Tick rate and bounds are
per-map constants a caller can know; speed is a per-entity server stat
(`Locomotion.Speed`), and until `wire.proto` field 9 nothing on the wire carried it, so
the client kept a hand-maintained copy of the spawn default. Anything changing a
player's speed at runtime — a buff, a mount, a slow — desynced prediction with no error
on either side (rpg-mmo-server#91).

`EntitySnapshot.Speed` and `ResolvedEntity.Speed` carry it as the server's *effective*
speed (slows and roots applied).

> **`NaN` means "not sent"; `0` means immobile; `> 0` is the speed.** Field 9 has explicit
> presence, and the decoder maps an absent value to `float.NaN` (check with
> `float.IsNaN`, never `==`). The decode path deliberately does **not** substitute a
> default; the fallback decision belongs to the prediction layer, where the configured
> default actually lives. `SetServerSpeed` adopts any finite value `>= 0` and ignores NaN,
> negative and infinite values.
>
> **On a field-delta partial, `changed_fields` bit `0x0020` governs speed in both
> encodings.** The JSON encoding writes `"speed"` on every entity, so `"speed":0` with the
> bit clear means "unchanged", not "immobile"; the decoder turns it into NaN and the merge
> keeps the previous value. A server that predates explicit presence sends a JSON `"speed":0` for
> "no value"; against it a present zero now reads as immobile, so deploy the server
> change first.

**Consumed since 0.8.0.** `WorldState` carries speed into
`Shared.GameLogic.EntitySnapshotData` (needs `sgl-v0.1.7` or newer), the binder calls
`LocalMovePredictor.SetServerSpeed` for the local entity on every snapshot, and replay
integrates at the server's value. `PredictionSettings.Speed` is now the **fallback**: it
governs before the first snapshot and against a server predating field 9, and is
superseded as soon as a finite speed (zero included) arrives. `LocalMovePredictor.EffectiveSpeed`
reports which is live.

### Rendering: the step is spread across the interval

`_predicted` only advances inside `RecordInput`, at the input rate. At 15 Hz input and a
high frame rate that is ~23 identical frames then a jump of a whole step — the avatar
arrives correctly and stutters getting there. Prediction fixed *where*, not *how often*.

`Position` walks back the unshown fraction of the latest step, so motion is continuous
between inputs. `SimulatedPosition` is the unsmoothed value and is what replay and the
server agree on bit-for-bit; rendering never perturbs it.

**Interpolation within the step, never past it.** The rendered position is bounded by a
step actually taken from an input actually submitted. When input stops the avatar arrives
at the predicted position and stops — carrying motion forward on the last direction would
move it somewhere the player never asked for, and the snap back would land exactly as they
released the key.

It costs a frame of onset, not an interval: motion begins on the frame after the input
instead of teleporting on it, so `input -> visible` is ~1 frame rather than ~0.1 ms. That
is not the round trip 0.4.0 removed.

### Corrections: smoothed small, snapped large

Threshold is **0.5 world units**, derived from the movement model rather than taste:
one tick at 5 u/s and 15 Hz is 0.33 units, so this is 1.5 ticks' worth. Below it the
error becomes a render offset decaying as `pow(base, dt)` (frame-rate independent, and
settling at exactly zero); above it the offset is dropped and the avatar snaps —
gliding in from a place the server has already ruled out is worse than one honest jump.

`LocalMovePredictor.Snaps` climbing steadily is the signal that client and server
disagree about speed, tick rate or bounds.

### Movement only, and why

Combat is **not** predicted, including in the sample, which has an HP-prediction path
that this does not touch. Cooldowns are counted in server ticks, range is checked
against positions the client only has a stale copy of, and validation can reject
outright. A predicted hit the server refuses shows damage that never happened and then
takes it back — worse than showing it late. Movement is predictable because it is a
pure function of `(position, direction, speed, dt)` computed by the same code on both
sides.

### Known divergence: superseded inputs

When two inputs reach the server inside one simulation tick, **only the newest moves
the entity** — the server refuses to let packet rate buy speed (`applyMovement: false`
for the rest). The client predicted both, so it runs one step ahead until the next
snapshot pulls it back. Bounded, self-correcting, and the reason a client's input rate
should **match** the server tick rate rather than exceed it.

### The prediction contract you must not "fix" (0.16.0)

Three rules below look like bugs and are not. Each one mirrors a specific piece of
`rpg-mmo-server` `GameServer/Input/InputHandler.cs`. Reverting any of them compiles,
keeps every test green, and desyncs the local player against the live server.

#### 1. A restart after an idle steps **once**, never repays the pause

`LocalMovePredictor.StepDeltaTime(baseTick, lastMoveTick, heldFrom)` returns one plain
timestep when `heldFrom == 0`, *before* the banked-time arithmetic runs. That is the first
guard in `InputHandler.StepDeltaTime` (`InputHandler.cs:78-93`), transcribed line for line,
and the rule behind it is stated in `gameserver-dotnet/docs/API.md`:

> **Only a moving entity accrues that time.** A deadzone input clears the hold, and an
> entity with no held direction is *stopped*, not stalled — so a player who releases the
> stick, waits, and presses again is owed nothing for the pause.

It used to read like a contradiction of rule 3, which said "a step covers the time since
that entity last moved" — the *banked* rule, on both sides of the wire. **That rule is
gone.** Every step is one tick now, so no step can repay a pause whatever `heldFrom` says,
and this guard is what decides whether the pause is *coasted through* instead: a held
direction is stepped for up to 250 ms of silence, and a cleared one is not stepped at all.

**If you remove the guard**, a player who releases the stick keeps walking for the silence
timeout — 15 timesteps at 60 Hz, from the 250 ms `MaxBankedMovementMs` bound — while the
server, which was told about the release, stops. That is the same defect the banked reading
produced, arriving as a quarter-second of drift rather than as one lurching frame, and the
snapshot that follows rubber-bands it back. **It reproduces on no test that does not
deliberately contain an idle**, which is why it survived three releases.

Paired with it: an input the movement model resolves to `MoveResult.None` clears the hold
**and** stamps `_lastMoveTick`, live path and replay path alike — that is what
`InputHandler.ProcessInput` does, in its pre-check and again in its `MoveResult.None`
branch. Leaving `_lastMoveTick` stale is what lets an idle bank time in the first place. A
`Rejected` vector still leaves both alone, matching the server, which logs and drops it
without disturbing state.

#### 2. The golden vectors cannot catch any of this

**Green golden vectors do not mean the client and the server agree.** They cover
`Shared.GameLogic`, which is genuinely shared code compiled into both sides — so they prove
the movement *arithmetic* matches, to the bit. Everything in this section lives in
`LocalMovePredictor`, the client-side mirror of `InputHandler`, which the shared library
does not contain and the vectors therefore never execute.

What diverges in prediction is almost never the arithmetic. It is *when* each side decides
to run it: which tick a step is attributed to, whether a tick steps at all, how much
simulated time one step covers. A developer who reads "golden vectors green" as
"client and server agree" will be wrong in exactly that direction, and the symptom will be
rubber-banding with a clean test suite. The only things that cover the seam are
`LocalMovePredictorTests`' transcription of `ProcessInput` and the PlayMode rig below.

#### 3. `SeedBaseTick`, and its one caller

`WorldViewBinder.Tick()` calls `_predictor.SeedBaseTick(world.Tick)` immediately before
`Reconcile`. **That is the only call site, and without it the feature is inert.** If you
write your own view binding — a DOTS system reading `Position` into `LocalTransform`, or
anything that does not go through the binder — you must make the call yourself:

```csharp
predictor.SeedBaseTick(world.Tick);   // before Reconcile; one-shot internally
predictor.SetServerSpeed(e.Speed);
predictor.Reconcile(new Vec2(e.X, e.Y), world.AckTick);
```

Without it `_baseTick` starts at 1 and free-runs on wall-clock accumulation while the
server's `current_tick` sits in the hundreds of thousands. The absolute values do not matter
— `StepDeltaTime` and `ApplyHeld` use differences — but the **phase** does: the hold window
is `HoldTicks` base ticks wide, and where each clock's boundary falls relative to an input
changes how many held steps get applied between inputs. On localhost with matched rates and
no loss that measured as 17 of 20 samples needing a correction of exactly 2 steps.

Seeding takes effect once; the accumulator clock in `Advance` owns the counter afterwards,
and re-seeding on every snapshot would fight it. Zero and negative values are ignored, on
the same "zero means not sent" rule the speed and tick-rate fields follow. `Reset()` clears
the flag so a new session re-seeds. Read `LocalMovePredictor.BaseTick` to confirm the seed
took — a binder that never seeds is otherwise indistinguishable from one that did.

### A correction is a comparison at one tick, not an extrapolation

`LocalMovePredictor` keeps a 256-tick ring of its own position. On a snapshot it looks up
where it believed it was **at that snapshot's tick**, and the difference against the server's
answer is the whole error; applying the same offset to the current position keeps everything
the client did since, by construction.

**What this replaced, and why.** The reconcile used to compare the snapshot against the
client's position *now* — two different moments — and bridge the gap by replaying held motion
forward from the server's answer. That is right only when the tick lead is travel the server
has not seen. It usually is not: ticks advanced before the first input, or ticks an input had
already stepped, carry a tick of clock and no motion. Measured live at an 8-tick lead it
**added six steps the client had never taken, on every snapshot** — a forward shove fifteen
times a second, with the clock in step and every counter clean.

Two details are load-bearing:

- **`_tickStart` moves with the correction.** `RecordInput`'s replacement path re-takes the
  tick's step from that marker; captured before the correction, it rolls the correction
  straight back out on the next input. This was worth 6 of the 6.9 steps — without it the
  comparison is right and the answer is discarded.
- **`ShiftHistory` moves the ring with it too.** Otherwise the same error is measured again
  on the next snapshot and corrected again, forever.

`HistoryHits` / `HistoryMisses` say which path answered. The replay remains as the fallback
for a snapshot older than the ring.

**A miss is not always a replay.** With the pending buffer empty and the snapshot's tick not
behind the client's clock, the fallback finds nothing to rebuild and the prediction is
*replaced* by the authoritative position — the whole lead discarded. `Adoptions` counts
that outcome; it is the largest correction the predictor can make, and it moves no other
counter. Nonzero means the client's clock has not reached the ticks the snapshots describe.
See `PREDICTION.md`, "`replayed steps 0` — what this section used to say, and why it was
wrong".

### The two clocks are steered together, and the target lead is zero

`SeedBaseTick` aligns the clocks at join and never speaks again. `SteerToServerTick`, called
per snapshot, keeps them together: a bounded nudge to the tick accumulator (10 % of the
error, at most half a tick per call), so the clock runs a few percent fast or slow rather
than jumping. A jump would move `BaseTick` out from under the pending inputs, the held-from
tick and the last-moved tick, all of which are compared against it. Past two seconds of error
it is set outright and the pending buffer goes with it — those inputs name ticks that no
longer exist.

**Without it**, measured live: the client's tick sat **456 ticks — 7.6 seconds —** past the
newest snapshot and climbing, with `Snaps=0` and `LastCorrection=0.0000` throughout, because
the reconcile replayed the whole span as prediction lead. A runaway clock raised nothing. The
local player looked perfect while the server, and every other player, had it seconds behind
its own screen.

**The target lead is the snapshot's staleness** — one snapshot interval plus the measured
half round trip — because the tick the clock is steered onto is already old when it is read.
Steering to it with no allowance drags the client's clock behind the server's real one by
exactly that staleness, and a tick number then stops naming the same moment on both sides:
the client's tick N carries inputs the server will not apply until its own tick N +
staleness. Measured live that was a correction of exactly one input interval, 0.3333 units,
every snapshot.

An earlier attempt at this allowance oscillated between 2.7 and 7.3 steps and was backed out;
that was the tick-start marker not moving with the correction, not the number being wrong.

**Known limitation.** The allowance is quantised to whole ticks while the true staleness is
fractional and depends on where a client's frame loop picks a snapshot up. An unlucky join
phase leaves a residual of up to one interval — measured at a constant 0.3333 units on one of
two clients launched 6 s apart, and absent on both when launched 2 s apart. It is smoothed
rather than snapped, so it reads as a small steady drag.

### The snapshot's age is measured by fitting the two clocks

`SnapshotStalenessEstimator` supplies the allowance above. A snapshot stamped with base tick
`T` was produced at server time `T / hz` and observed at local time `t`:

```
t = offset + skew * (T / hz) + delay,   delay >= 0
```

`offset` absorbs the arbitrary difference between the two clocks' origins *and* the minimum
one-way delay — inseparable, and neither needs separating. `skew` is the ratio of the clocks'
rates. `delay` is queueing, jitter and the wait for a frame, and is what gets reported.

Because the delay is never negative the samples lie **above** a line and touch it at their
best moments, so the fit is the **lower envelope**, not a regression: least squares fits the
middle of a distribution whose upper side is unbounded delay, and every bad frame would drag
it. Two anchors, each the lowest sample of its own epoch, kept far apart — the long baseline
is what makes a small rate difference measurable at all. Sampled at the moment of **use**, so
the wait for a client frame is inside the measurement.

`WorldViewBinder` steers on it, falls back to the derived figure for the first seconds of a
session, and clamps the result to two snapshot intervals plus a round trip. The clamp matters:
this number steers a clock, and a measurement that can run away takes the simulation with it.

**The rate term is the whole point, and it was learned the hard way.** A first version fitted
the offset alone:

| Rate it was fed | What happened |
|---|---|
| `TickRateEstimator.EstimatedHz` (57.7 for a 60 Hz server) | 4 %/s drift; reading past **613 ticks**, lead following it, **71 snaps** per 5 s window |
| the server's advertised rate | settled at **205 ticks** where 2–3 was right; same runaway, slower |

A minimum-filtered offset cannot see a rate difference, and one it cannot see appears as an
offset that grows. With the rate fitted, the same 4 % case reads flat and shows up as
40 000 ppm — which is the point: that is a wrong tick rate, and it should be legible as one
rather than arriving as a client that drifts.

**Live, on the join stagger that used to be the bad case:** staleness 0.00–3.44 ticks,
correction 0.0000–0.0151 on both clients, `Snaps` 0. The fit settles at **~81 400 ppm, 8.1 %**
— the snapshot-tick stream a client observes advances that much slower than its own clock,
which is the "server writes 15/s, client counts 14.2" gap quantified. The server's
`snapshots_frames_written_total` says 15/s per client reached a socket, so the loss is in the
client's read path and is not yet explained. It is absorbed rather than accumulating; the
10 % clamp is what stands between a worse figure and a refused fit.

### Rule 1 is "one step per tick", not "first step wins"

The server drains a tick's inputs and then applies holds. The client cannot order those two:
`Advance` runs on the frame loop, `RecordInput` on the send loop, and either can reach a
given base tick first. When the hold gets there first, `RecordInput` **re-takes** the tick's
single step — from the position the tick began at (`_tickStart`), with this input's
direction. One step, same origin, newest direction: exactly what the server has.

Discarding the input instead — the obvious reading of "at most one step per tick" — applies
the *previous* direction to a tick the server turned on. A direction change then lands one
base tick late for a client sending at the base rate, and the live path disagrees with
`Reconcile`'s replay, which has always run inputs before holds. It cost nothing while the
hold expired on exactly the tick the next input arrived on; the 250 ms window is what made
the two paths meet.

Three details are load-bearing:

- **A stop rolls the tick back.** A deadzone input means the server moved that tick not at
  all, so neither may the client. It is not a visible jump: the rollback is folded into
  `_renderOffset` and decays over the next few frames.
- **`PendingInput.LastMoveTickBefore` carries the pre-hold value** for a replaced tick, which
  is how replay knows the hold got there first. Without it replay coalesces the input away,
  applies the hold in the old direction, and the correction *accumulates* rather than
  converging — measured at 120 steps over 30 snapshots.
- **The renderer is told the step from `_tickStart`, not from the pre-replacement position.**
  The difference between two directions is near zero, and a zero step reads as "this tick
  produced no motion" — the rendered position then stalls for the rest of every send
  interval.

**The rejected alternative** is reordering `Advance` to apply the hold to the tick that is
*ending*. It is the same fix by simulation and it puts the hold's step a tick late for the
renderer: frame-delta burstiness measured 1.00 → 3.23.

### The hold window is a shared constant, and the snapshot cadence is only a cadence

The predictor's hold window is `MaxBankedTicks`, from `GameConstants.MaxBankedMovementMs`
— 250 ms, 15 base ticks at 60 Hz — the same constant `InputHandler` compiles against. It is
not measured, not advertised, and not inferrable from the wire. Both sides therefore expire
a held direction on the same tick as long as they are built against the same
`Shared.GameLogic`; if they are not, the netcode harness prints the disagreement on its
`HOLD WINDOW IN USE` line.

**It used to be measured**, and the paragraphs below record why that was fragile — they
still apply to `TickRateEstimator.SnapshotTickGap` itself, which the interpolation clock
uses. What no longer follows from a wrong reading there is a mis-predicted position:
`SetHoldTicks` is a diagnostic now and gates nothing.

`TickRateEstimator.SnapshotTickGap` is a **running minimum** of the base-tick
gap between consecutive snapshots — on the premise that only drops move a gap, and only
widen it — **and a narrower gap is adopted only after being observed twice.**

The second half is not defensive coding. Every session passes through one moment where the
premise is false: the first snapshot after joining is a keyframe emitted when the join is
handled, not on a world-tick boundary, so the gap from it to the next scheduled snapshot is
whatever the phase happens to be — 1 to 3 base ticks against a true cadence of 4. Two
snapshots batched into one socket read do the same.

**What you would have observed without the rule, while the window was measured:** that one
off-cadence gap pinned the hold window for the whole session, and the minimum never
recovered. At a keyframe gap of 1 against a real cadence of 4, `HoldTicks` sat at 1 — which
switched the hold off entirely. The predictor then stepped only on inputs and reproduced
about a quarter of the server's motion at a 15 Hz send rate against a 60 Hz base tick, so
every snapshot arrived as a correction. It was set once, at join, never recovered, and
whether a reconnect cleared it was a coin flip on phase. Reading the window from the shared
constant is what removed that failure mode at the source; what remains below is the
interpolation clock's stake in the same measurement.

A true cadence repeats on every snapshot and therefore confirms immediately; a one-off never
does. Drops still only widen a gap and are still ignored, so "minimum, not mean" is intact.

> **Known limitation.** The rule tracks a single candidate, so gaps alternating between two
> values reset the candidate on every sighting and leave `_minGap` at 0 — and
> `SetHoldTicks(0)` is ignored, so `HoldTicks` would sit at its fallback of 1 with the hold
> off. A steady cadence cannot produce that. Counting per gap value is the durable form and
> is follow-up work.

### Diagnosing rubber-banding: which counter answers which question

`Snaps`, `Reconciles`, `ReplayedSteps` and `LastCorrection` describe the **simulated**
position. All three defects fixed in 0.16.0 left every one of them clean, because in all
three the simulated position was correct and only the *rendered* one was wrong. If your game
looks wrong and those counters look fine, you are reading the wrong instrument.

Start here instead, in this order:

1. **`EffectiveSmoothingSpan` against `ObservedStepInterval`.** The span is how long one step
   is spread over; the interval is how often steps actually arrive. Span **shorter** than
   interval: the avatar finishes its step and then holds — `RenderStepProgress` pins at 1 and
   `Position` goes exactly constant — for the remainder of every gap. Span **longer**: the
   avatar permanently lags its own simulation. This comparison is the line that named the
   0.16.0 freeze.
2. **`HeldStepsApplied` against `BaseTicksAdvanced`.** The server integrates the held
   direction on every base tick inside the window, so under sustained movement these track
   each other. A large shortfall means the rendered position is refreshed far less often than
   the hold window claims.
3. **The six `Skip*` counters** say *why* that shortfall exists, and they need opposite
   responses, which is why they are counted apart rather than summed:
   `SkipInputAlreadyStepped` is rule 1 and is **not** a fault; `SkipExpired` means the
   client has heard nothing for 250 ms — a genuine stall, not a narrow window, now that the
   window is a constant; `SkipNothingHeld` means an explicit stop or no input yet;
   `SkipNoHoldWindow` is **retired and always 0** — nothing can switch the hold off any
   more; `SkipRefusedByMovementModel` and `SkipNoDisplacement` mean the shared movement
   model declined the vector, usually a bounds clamp.
   They are recorded **only on the live path** — `Reconcile` replays the same guards over
   the unacknowledged timeline, and folding those in would measure how much replay ran
   rather than how the rendered position behaved.
4. **`HoldIsActive`** classifies a still frame at the moment it happens: still while the hold
   is running is a fault, still after it expired is the avatar correctly at rest. Do not
   separate those two by wall-clock reasoning after the fact — a live run split 437 still
   frames into 417 legitimate and 20 genuine, and only the in-the-moment classification got
   that right.
5. **`IntegrationTimestep`**, **`BaseTick`**, **`StepIntervalSamples` / `StepIntervalResets`**
   confirm the predictor is on the clock you think it is: the timestep it integrates on, the
   tick it believes it is at (comparable directly against a server log line once seeded), and
   whether the interval measurement is converging or being torn down by the pause guard.

These are public contract, pinned by `PredictionSurfaceContractTests`, not debug leftovers —
they exist for a consumer diagnosing its own game, and the package will not remove one
without saying so. The reason code behind the `Skip*` counters is deliberately **private**:
this package expects to add reasons, and a consumer switching on them would be broken by
that.

### The `sgl-*` pin names a server build, not client behaviour

The manual `com.rpgmmo.shared-gamelogic` pin is easy to over-read. `sgl-v0.1.8 → sgl-v0.1.9`
changes exactly **one line** inside `Shared.GameLogic/` — the version string. The change that
matters in that range is in `GameServer/Input/InputHandler.cs`, which is *outside* the UPM
package and never ships to the client.

So bumping the pin moves no client code. What it records is which server build this
predictor was transcribed against — which is the only thing that makes the transcription
verifiable later. Do not infer behaviour from a pin diff in either direction: a pin that
moved may change nothing, and a pin that did not move does not mean the server's input
handling stood still.

## Running the tests without Unity

Part of this is now committed and runs in CI, and part of it is still scratch. They are
different things and it matters which one you are looking at.

### Committed: `Tests~/Headless` (runs on every PR)

`Tests~/Headless/Cuvara.Netcode.Tests.Headless.csproj` is a `net10.0` test project that
compiles a named list of package sources and **the same `Tests/Editor/` files the Editor
suite runs** — listed, not copied, so there is one source of truth. `Tests~` ends in a
tilde, so Unity never imports it and it needs no `.meta` files.

```bash
cd 'Tests~/Headless' && dotnet test
```

352 tests (2026-10-08), a few seconds. The CI job `Headless tests (dotnet)` runs it on every PR and
fails on a run that executed zero tests, because `dotnet test` exits 0 when it matched
nothing.

It currently covers the transport's framing and read-loop throughput: `FrameBuffer`,
`WireFraming`, `TransportException`, exercised by `FrameBufferTests` and
`TransportReadPumpTests`; the KCP gameplay transport's Unity-free core (`Kcp`, `KcpCrypto`,
`KcpClientSession`, `TransportKinds`, `NetworkEndpoint`), exercised by `KcpCoreTests`,
`KcpCryptoTests`, `NetworkEndpointTests` and `KcpGameplayTransportTests` (which includes a
real loopback UDP echo with and without a transport key); and the prediction suites. Adding a file to it is a deliberate act — `EnableDefaultCompileItems`
is off — and a source that gains a `using UnityEngine` breaks the build here first.

**What still needs Unity, and why.** `TcpTransport`, `KcpTransport` and `WireConnection` await through
`UniTask`, and `UniTask` needs `UnityEngine`; so the awaiting itself, the TLS handshake,
cancellation-by-socket-close, the player-loop scheduling and everything above it stay in
the EditMode suite (`SealedTransportTests`, `GatewayTlsTests`, `WireConnectionDispatchTests`,
`NetworkClientRecoveryTests`, `GameplayTransportPolicyTests`). That line is deliberate: the headless project does not stub
`UniTask`, because a test against a stub measures the stub. What moved out is the one
thing that governs throughput and never needed a scheduler to decide.

### Scratch: a throwaway project over the whole suite

Most of the rest of `Tests/Editor/` is pure C# — the predictor, the estimators, the codec, the
interning — and runs under a throwaway `dotnet` project in a few seconds, which is worth
having when the Editor is busy or unavailable. The project lives outside the package (it is
scratch, not an artefact): a `net10.0` csproj with `EnableDefaultCompileItems` off, globbing
`Runtime/**` and `Tests/Editor/**` from the package, referencing `Shared.GameLogic` out of
the Unity `PackageCache`, `UniTask.dll` and `UnityEngine.CoreModule.dll` out of the Editor
install, and stubbing the handful of Unity types the pure paths still name. `Runtime/DI`,
`Runtime/Bootstrap` and the golden-vector fixtures are excluded — they need the real Editor.

> ### `dotnet test` can pass against code you already changed
>
> **The sources are outside the project directory, and an incremental build can miss an edit
> to them and silently re-run the previous assembly.** The symptom is the worst one
> available: a before-run that PASSES when it must FAIL. It cost a false negative while
> verifying that `ReconcileAdoptionTests` actually discriminates — the counter increment had
> been commented out, the test reported green, and the only reason the technique was not
> reported as sound is that the result was too good to believe.
>
> **`rm -rf bin obj` before any run whose answer you intend to trust**, and always before a
> deliberate before-run. A green result from a stale assembly is a true statement about the
> wrong artefact, which is the failure mode this whole release is about.

## Measuring what prediction removes

`Tests/Runtime/PredictionLatencyMeasurement.cs` is a **PlayMode** test that connects to a
live backend and measures the interval prediction removes, running the same scenario with
the predictor enabled and disabled and reporting both.

```bash
# backend up first: gateway :8000, game server :9000, Nakama :7350
# then run PlayMode tests, category LiveBackend
```

Every endpoint is overridable by environment variable (`CUVARA_GATEWAY_HOST`,
`CUVARA_TICK_RATE`, `CUVARA_PLAYER_SPEED`, …) so a run can be pointed elsewhere without
editing code. Defaults match the local compose stack.

### What it measures, and what it does not

It measures **input-submitted → local avatar moves on screen**: from the frame the client
hands an input to the network layer, to the frame the view is told a changed position for
the local entity.

**It is not keypress-to-visible.** That figure includes the keyboard, the OS input stack
and the display pipeline; measuring it honestly needs external capture — a high-speed
camera or a hardware probe — and nothing inside the engine can see those legs. A number
that quietly folded them in would be a guess wearing a measurement's clothes. Those legs
are constant between the two configurations, so the **difference** the test reports is
unaffected by their absence; the absolute figures are not a player-felt latency and
should not be quoted as one.

### Why the guards matter more than the timings

A predictor that never reconciles is **indistinguishable by position alone** from one
that is perfectly accurate — both simply look right. So the test fails unless:

| Guard | What its absence would mean |
|---|---|
| `PendingCount > 0` | inputs never reached the buffer; nothing ran ahead of the server |
| `HistoryHits + ReplayedSteps > 0` | prediction ran open-loop, never compared against an authoritative position. Not `ReplayedSteps` alone — a client in step hits the history every time and replays nothing. `Adoptions` is excluded on purpose: an adoption compares nothing. |
| a forced-divergence run corrects | corrections are stuck at zero regardless of disagreement |
| `EffectiveSpeed == server speed` | replay integrated at the wrong speed, so every step is wrong by the ratio |

Without those, a green result would prove only that the numbers were collected.

**A correction of `0.000` on the healthy run is not a fault.** On localhost, with no loss
and `Shared.GameLogic` bit-exact on both sides, zero divergence is the designed outcome —
it is what ADR-10, the FMA-denying split in `Integrate` and the golden vectors are for.
`HistoryHits + ReplayedSteps` answers "is reconciliation alive?" — `ReplayedSteps` alone
does not, and neither does adding `Adoptions` to it; `LastCorrection` answers "do the two
sides disagree?", and the healthy answer to the second is *no*. An earlier version of this
harness conflated them and failed a correct run.

That is why a **third configuration deliberately diverges** — it predicts a sample input
and never sends it, so the server cannot have applied it — and asserts a correction
appears. Note a wrong *speed* would not work: the wire carries speed and the binder feeds
it to `SetServerSpeed` every snapshot, so the error is corrected away within one snapshot.
`ReconciliationDivergenceTests` pins the same four readings in EditMode, without a
backend.

### It cannot run in CI, and it does not skip

The CI job runs `testMode: EditMode` and never executes PlayMode tests, so this assembly
is **compiled** there — worth having, it catches breakage — but nothing in it runs. That
is a deliberate gap, stated rather than hidden.

**With no backend the test is IGNORED with a reason, not failed and not silently passed.**
A cheap bounded TCP probe checks the gateway and Nakama first; if either is unreachable it
calls `Assert.Ignore` naming which one and where it looked.

The distinction matters in both directions. Failing would break any consumer who runs the
whole PlayMode suite — which is what happened, because `[Category]` only helps a runner
that filters by it, and a package cannot assume that. Passing silently would be worse
still: a suite reporting success while executing nothing is the failure mode this
repository has paid for repeatedly. **An Ignore with a reason is visible in the report and
says what is missing**, which is the only honest option of the three.

## KCP transport (the only gameplay transport)

Realtime gameplay is **KCP over UDP only**. There is no TCP gameplay transport, no fallback and
no setting that selects one; TCP (optionally TLS) is the gateway hop's transport and nothing
else.

`KcpTransport` implements `ITransport` over UDP using the same ARQ state machine the game
server runs (ported from `GameServer.Net.Transport.Kcp`, itself a port of kcp-go v5). The
session state — ARQ, crypto, reassembly, idle timeout, dead link — lives in the Unity-free
`KcpClientSession`, which is what the headless suite tests; `KcpTransport` is the
socket + UniTask shell around it.

**Stream mode** is on (`Kcp.Stream = 1`), so KCP delivers a byte stream. The same
`[4-byte BE length][body]` framing as the gateway hop sits on top (`WireFraming`), and nothing
above `ITransport` knows which transport it is on.

**The transport string is checked, never defaulted.** `enter_world_resp.transport` must be
`"kcp"` (case-insensitive). `GatewayClient` parses it with `TransportKinds.TryParseGameplay`; an
empty value, `"tcp"` or anything else fails the assignment with a `NetworkException` whose
message names the value and whose `ServerError` is `unsupported_gameplay_transport` —
permanent: not retried by the join loop, and it ends a reconnect at once. Empty no longer
means TCP. `GameSessionClient.JoinAsync` refuses any `MapAssignment.Transport` but
`TransportKind.Kcp` **before** it asks a factory for anything, so no factory can be talked into
building a TCP gameplay link. `DefaultTransportFactory.CreateGateway(useTls)` builds only
TCP/TLS; `CreateGameplay()` builds only `KcpTransport`.

**No handshake, so a dead port is a timeout — reported as one.** KCP has no connect: the
server creates the session when the first datagram from an unknown endpoint arrives, and
adopts its conversation id. `ConnectAsync` sends nothing; the first datagram is the one
carrying `join_token`. When no reply arrives inside `NetworkSettings.ConnectTimeout` and the
transport received not one datagram, `JoinAsync` throws

```
KCP/UDP connect timeout to <host>:<port> after 10 s: no UDP datagram came back from the game
server. Check the firewall and the UDP port mapping for udp/<port> (Docker '<port>:<port>/udp',
Agones/k8s 'protocol: UDP'), and that -cuvara-transport-key matches the server's TRANSPORT_KEY
```

(a retryable `NetworkException`, not a bare cancellation).

**Session hygiene.**

| | Behaviour |
|---|---|
| Conversation id | cryptographically random and non-zero, per session (`KcpClientSession.NewConversationId`). It used to be a process-wide counter starting at 1. |
| Address | the first IPv4 address the host resolves to, when there is one — the game server binds IPv4 Any, and `localhost` often resolves to `::1` first. |
| Idle timeout | no inbound datagram for 60 s fails the session (`KCP idle timeout: no UDP datagram from <host:port> ...`); the read throws, so the connection closes with `TransportError` and the reason, and the reconnect policy treats it like any connection loss. The heartbeat (30 s pong timeout) usually ends a dead link first. |
| Dead link | a segment retransmitted the maximum number of times fails the session the same way (it used to close silently, as if the peer had hung up). |
| Receive bound | reassembled bytes are drained from the ARQ only while no complete frame is buffered, so the buffer holds at most one partial frame plus one segment; the rest waits in KCP's receive queue, whose window throttles the sender. The hard bound is `KcpClientSession.MaxStreamBytes` (4 + 1 MiB + one MTU); reaching it fails the session — bytes are never dropped. |
| Send | `Kcp.Send` < 0 throws `TransportException` with the code; every write is flushed immediately (the server's `SetWriteDelay(false)`). |

**Encryption** is optional. `KcpCrypto` implements kcp-go's AES-256-CFB per-packet encryption
(nonce + CRC32 + payload, fixed IV). The key is `NetworkSettings.TransportKey`, which
`RegisterNetworking()` hands to `DefaultTransportFactory` (so do `NetworkBootstrap` and the DOTS
Sample); empty means plaintext (the dev default). Key derivation matches Go's
`backend/shared/transport/crypto.go` — 64 hex chars decoded verbatim, anything else stretched
with HKDF-SHA256. A wrong key fails the CRC on both ends and every datagram is dropped, which
is why the connect-timeout message names the key.
Each encrypted session owns and reuses its RNG, AES transform and block scratch
under the session lock. Disposal takes that same lock, so an in-flight packet
cannot observe a disposed transform. KCP keeps flushed datagram buffers; the warmed headless
Seal+Open probe is below 32 B per pair after initialization. KCP output buffers
are borrowed only for the duration of the output callback.
Each encrypted session owns and reuses its RNG, AES transform and block scratch
under the session lock; synchronous KCP output reuses a per-session packet buffer.
The warmed headless Seal+Open probe is below 32 B per pair after initialization.

**Tuning** matches `KcpTuning` in the server and `backend/shared/transport/transport.go`
exactly: `NoDelay=1, Interval=10ms, FastResend=2, NoCongestion=1, Wnd=128, MTU=1350`.

**WebGL.** Browsers have no UDP sockets. `new KcpTransport(...)` throws
`NotSupportedException("KCP/UDP gameplay transport is not available on WebGL ...")` in a WebGL
player; there is no fallback, so a WebGL build cannot play realtime gameplay.

## Map transfer

`NetworkClient.TransferToMapAsync(mapId, ct)` transfers the player to a different map. The
gateway is already a redirector (ADR-3) and `enter_world` accepts any map id on an
authenticated connection, so a map transfer needs no new wire message.

The flow:
1. A new operation generation: any in-progress connect or automatic reconnect is superseded
2. `session.Leave()` + `gateway.Close()` — polite disconnects, so the old server releases the entity now
3. `State = Transferring` (for UI loading screens)
4. The full two-hop flow: new gateway auth + `enter_world` + game server join
5. `State = InWorld`, `CurrentMapId = mapId`

The `IAuthProvider` supplies a cached JWT in the common case, so a transfer costs zero auth
traffic. The entity on the old server is released when the socket closes; the new server
creates one from persistent state.

## Not implemented

| | Status |
|---|---|
| WebGL | not supported for realtime play: gameplay is KCP/UDP only and browsers have no UDP (`KcpTransport` throws `NotSupportedException`); `System.Net.Sockets` is unavailable for the TCP gateway hop too |
| Prediction of anything but movement | deliberate — see below |
| Ability cast protocol | tracked as Cuvara/Netcode#85 |
| Status effects in snapshot | tracked as Cuvara/Netcode#86 |

Three rows were removed from this table because they had stopped being true and nothing
failed when they stopped: **"Protobuf codec — interface and sniff in place, no
implementation"** (`Runtime/Codec/ProtobufWireCodec.cs` has existed since 0.2.0 and the
DOTS sample constructs it), **"Protobuf-side world merge — only what the JSON codec
decodes"** (`WorldState.Apply` takes a `ResolvedSnapshot`, codec-agnostic by
construction), and **"Prediction, reconciliation — out of scope by design"** (0.5.0).
A "not implemented" row describing a shipped feature is the row a reader trusts, and it
costs them the feature.

## `Shared.GameLogic` — wired up

The simulation logic the client shares with the server arrives as a UPM package,
pinned to a **tag, never a branch**:

```json
"com.rpgmmo.shared-gamelogic": "https://github.com/Cuvara/rpg-mmo-server.git?path=/backend/gameserver-dotnet/Shared.GameLogic#sgl-v0.1.9"
```

`sgl-v0.1.0` resolved but produced **no assembly**. Unity treats a git package as
immutable and will not generate `.meta` files inside one, so an asmdef that ships
without its own `.meta` is never registered and its sources are silently ignored
— no error, no assembly, and a `references` entry naming it fails to resolve.
`sgl-v0.1.1` ships the 19 `.meta` files and `Shared.GameLogic.dll` now appears in
`Library/ScriptAssemblies`. **If you ever bump this package, check for the DLL,
not for a green compile** — the netcode compiled green throughout the period the
package was producing nothing.

`sgl-v0.1.3` gave `package.json` and `Shared.GameLogic.csproj` their own `.meta`
files, so the package now imports with **zero** console errors. Unity logs one for
every meta-less asset in an immutable package regardless of whether it would
import the file, so "Unity ignores it anyway" is not a reason to leave one out.

`NDC.Scripts.Net.asmdef` references `Shared.GameLogic`. The dependency is
one-way: the shared asmdef sets `noEngineReferences`, so it cannot see
`UnityEngine` and could not reference back even by accident.

### What the client uses it for

`World/WorldState` merges the snapshot stream by delegating to
`Shared.GameLogic.Systems.SnapshotMerger` — the same type the server was diffed
against. `WorldState` itself holds no merge rule; it is only the adapter from the
wire-facing `ResolvedSnapshot` to the simulation type `SnapshotData`, because the
two sit on opposite sides of the interning boundary (the shared merger keys by
real entity id and knows nothing about handles, so `SnapshotResolver` has to run
first — see disagreement 1 below).

`NetworkClient.World` is merged **before** `SnapshotReceived` fires, so a
subscriber can read either the delta it was handed or the whole reconstructed
world.

```csharp
_net.SnapshotReceived += s =>
{
    var world = _net.World;               // already merged
    if (world.TryGet(_net.UserId, out var me))
        Debug.Log($"tick {world.Tick} ack {world.AckTick} at ({me.X}, {me.Y})");
};
```

`GameConstants` and `MovementSystem.DeltaTimeForTickRate` supply the tick rate
and timestep, so no number in this repo can drift from the server's.

Still not written client-side, deliberately: movement integration, damage,
validation, cooldowns. All of it exists in the package already.

## Golden vectors — the conformance gate

`Assets/Tests/EditMode/` replays the `GoldenVectors/*.json` fixtures that ship
inside the package through `Shared.GameLogic`, and compares every float
**bit-for-bit** with `BitConverter.SingleToInt32Bits`. The server's
`GameServer.Tests/Golden/GoldenVectorTests.cs` replays the same files.

Compiling the same source is a claim about the build, not about the result. Only
these vectors show that Unity's compilation of the shared logic computes the same
numbers the server's does. A tolerance comparison would defeat the point exactly:
`0f` and `-0f`, and `NaN` and `NaN`, compare equal under any epsilon, and a
one-ULP drift per tick is invisible per frame and obvious after a minute.

The fixtures are read with the built-in `JsonUtility` — no extra package — which
is why the schema is one top-level object, one `cases` array, flat public fields.
One wrapper class per fixture, not a generic one: Unity's serializer does not
bind open generic types and returns a null array instead of failing.

Run them from the Test Runner (EditMode, assembly `NDC.Tests.EditMode`).

### Which vector files the client replays

`GoldenVectorTests` replays the planar four (`vec2`, `movement`, `combat`,
`validation`). `ClientExecutedGoldenVectorTests` replays the three more files the
client executes, through the entry points the runtime calls:

| File | Replayed through | Runtime caller |
|---|---|---|
| `motor3d.json` | `CharacterMotor.Step` | `LocalMovePredictor` under protocol 3 |
| `projectile.json` | `ProjectileLogic.Spawn`, `Step`, `SweepSphere`, `SegmentCapsuleHit` | `ProjectilePredictor` |
| `snapshot_merger.json` | `SnapshotMerger.Apply`, `Reset` | `WorldState` |

`command_opcodes.json` is replayed for its range cases: each case is checked
against `CustomCommandRange`, so the opcode range the client may send matches
the server's.

Not replayed, because only the server executes them:

- `aoi.json` (interest management)
- `hitbox_rewind.json` (lag-compensated hit tests)
- the `push` kind of `command_opcodes.json` (server-to-client pushes)

Not replayed yet, because the client reader is not shipped: `custom_fields.json`
(custom entity fields). It is one fixture for the server loader and the Netcode
client reader (ADR-36). Netcode replays its item and schema-only cases once
`x3-netcode-reader` ships. The inventory test lists it as pending, not as
server-only.

Comparison rules match the server's replays: floats bit-for-bit, no tolerance,
and an expectation the fixture does not state is not asserted.

A golden vector inventory test lists the `GoldenVectors/*.json` files of the
pinned Shared.GameLogic tag (`sgl-v0.14.0`). It fails when a file is neither
replayed, nor on the server-only list, nor on the pending list above. A new
vector file in a later `sgl-v` tag therefore needs a replay or an explicit
server-only or pending entry before the pin moves.

This file is Unity-free, so the headless project compiles it as well: the same
cases run in EditMode and in `dotnet test`. It reads the fixtures with the
package's own `JsonParser` instead of `JsonUtility`, because the merger fixture
treats an absent field and an empty one differently (`"ownerId": ""` means
"expected absent"). The headless project takes the fixture folder from its
`SglDir` (`$(SglDir)/GoldenVectors`, passed as assembly metadata).

### The client and the server agree bit-for-bit (since `sgl-v0.1.2`)

**95 of 95 EditMode tests pass.** (The Test Runner reports `TotalTests: 96`; 95
are real tests and the extra one is a container node, which is why the pre-fix
run read 92 passed + 3 failed against the same 96.)

They did not at first. On the gate's first real run, `sgl-v0.1.1` produced three
failures:

| Test | Server fixture | Unity |
|---|---|---|
| `sqrt_irrational_small.sqrMagnitude` | `0x3DCCCCCD` | `0x3DCCCCCE` |
| `sqrt_negative_components.sqrMagnitude` | `0x4203EB84` | `0x4203EB85` |
| `clamped_asymmetric.x` | `0x3EA1E89C` | `0x3EA1E89B` |

All three traced to one expression, `x * x + y * y` — `Vec2.SqrMagnitude` and the
identical `magSq` in `MovementSystem.ResolveDirection`. C# permits a float
expression to be evaluated at higher precision (ECMA-334 §11.3.7) and the two
runtimes take different options: .NET 10's RyuJIT evaluates strictly in float32,
Unity's Editor Mono JIT keeps double-precision intermediates and rounds once at
the end. Both conform; they disagreed by one ULP. `clamped_asymmetric` was that
same ULP propagating through `MathF.Sqrt` and the divide into a position.

Fixed in `Shared.GameLogic` at `sgl-v0.1.2` by casting every intermediate back to
`float` — an explicit cast is the one construct the spec requires to round.
`MovementSystem.Integrate` got the same treatment for a related hazard the vectors
had not yet reached: `position + direction * step` is a multiply-add, and a JIT may
contract it into a single FMA that rounds once instead of twice, a third possible
answer. The server's results were unchanged by the fix, so Unity moved onto the
server's numbers rather than the reverse — the right direction, since the server
is authoritative.

### Does Unity's Mono JIT contract multiply-add into FMA? No — it widens instead

`sgl-v0.1.4` added `fma_multiply_add_discriminator`, a movement vector built to
fail if `position + direction * step` is evaluated as anything other than strict
float32. **It passes** (`0x401B4740`), and running the *unfixed* expression shape
directly under the Editor's Mono JIT settles what would happen without the fix:

| Expression, same inputs | Result |
|---|---|
| `_posX + _dirX * step` (the pre-`v0.1.2` shape) | `0x401B473F` |
| `dx = (float)(_dirX * step); (float)(_posX + dx)` (what `Integrate` does now) | `0x401B4740` |
| `(double)_posX + (double)_dirX * (double)step` | `0x401B473F` |

So the split-multiply fix is **load-bearing, not precautionary**: without it Unity
computes a different position from the server on those inputs, and the vector
would fail.

**But the mechanism is not FMA contraction — it is the same double-precision
widening that caused the original `SqrMagnitude` bug.** The two hypotheses
predict identical bits on this vector, so it cannot tell them apart. The case that
can is `sqrt_negative_components` from the original finding, where they diverge:

| | `x * x + y * y` for `(-3.3, -4.7)` |
|---|---|
| strict float32 | `0x4203EB84` |
| FMA-contracted | `0x4203EB84` |
| double intermediates | `0x4203EB85` |
| **Unity observed** | **`0x4203EB85`** |

Only the double-intermediate hypothesis predicts what Unity produced. **FMA
contraction remains unobserved in Unity's Mono JIT.** That does not weaken the
fix — splitting the multiply denies both widening and contraction, and IL2CPP or
a future runtime may well contract where Mono does not. It does mean the vector's
name oversells it: it discriminates *strict from wide*, not *fused from wide*.

Do not "simplify" those expressions back. The casts are load-bearing, and ADR-10
rule 5 was amended to cover intermediate rounding and FMA contraction explicitly
because choosing IEEE-exact *operations* turned out to be necessary but not
sufficient.

Still unverified: this was measured under **Editor Mono**. Whether IL2CPP/ARM64
agrees is untested, and IL2CPP is what ships to devices.

## Pointing a build at a backend — `BackendCommandLine` (DOTS sample)

`Samples~/DOTSSample/BackendCommandLine.cs` lets one built player be aimed at any
backend without a rebuild, and lets several players on one machine be several
*players* rather than one player logging in repeatedly. It is a sample file, not
part of any runtime assembly — importing the DOTS sample is what brings it in.

**Nothing is baked in, and that is the design.** The sample's field initializers
still say `127.0.0.1:8000` and Nakama on `127.0.0.1:7350`, because that is where a
dev stack sits. They are *defaults handed to the resolver*, not an address the
package believes in: a game server here runs as an Agones pod and is told its port
at scheduling time, so any address compiled into a build is wrong the moment the
pod is rescheduled. `Resolve` returns the caller's values untouched when nothing
overrides them, so a player launched with no arguments behaves exactly as before.

### Flags and environment fallbacks

Resolution is read **once, in `Start`, before the first connection**. Nothing here
runs per frame and nothing here changes netcode behaviour.

Precedence, highest first:

1. a command-line flag,
2. the matching `CUVARA_*` environment variable,
3. the default the caller passed in (the bridge's own field values).

| Flag | Environment variable | Meaning |
|---|---|---|
| `-cuvara-gateway-host <host>` | `CUVARA_GATEWAY_HOST` | Gateway host to authenticate against. |
| `-cuvara-gateway-port <port>` | `CUVARA_GATEWAY_PORT` | Gateway port. |
| `-cuvara-nakama-scheme <http\|https>` | `CUVARA_NAKAMA_SCHEME` | Nakama URL scheme (default `http`). |
| `-cuvara-nakama-host <host>` | `CUVARA_NAKAMA_HOST` | Nakama host (default `127.0.0.1`). |
| `-cuvara-nakama-port <port>` | `CUVARA_NAKAMA_PORT` | Nakama port (default `7350`). |
| `-cuvara-nakama-key <key>` | `CUVARA_NAKAMA_SERVER_KEY` | Nakama server key (default `defaultkey`). |
| `-cuvara-status-url <url>` | `CUVARA_STATUS_URL` | Game-server status endpoint the HUD polls. |
| `-cuvara-map <id>` | `CUVARA_MAP_ID` | Map to join; also skips the map selector. |
| `-cuvara-device <id>` | `CUVARA_DEVICE_ID` | Explicit Nakama device id — see below. |
| `-cuvara-instance <label>` | `CUVARA_INSTANCE` | Label shown in the HUD and folded into the device id. |

Two details worth knowing before you debug something:

- **The three Nakama address flags move together.** Setting any one of scheme,
  host or port marks the Nakama configuration explicit, and the bridge then takes
  the whole base URL *and* the health-check URL from the resolver. Setting none
  leaves both the bridge's own inspector values alone. There is no way to override
  the host but keep an unrelated hand-written base URL — that combination was
  never coherent.
- **A port that does not parse, or falls outside 1–65535, is refused rather than
  used.** The resolver logs `[backend-args] <flag>='<value>' is not a usable port`
  and keeps the default. A typo therefore connects to the dev stack instead of
  failing to connect at all, so read the log before concluding the flag was
  ignored.

The variable names are the ones `Tests/Runtime/LiveBackend.cs` already reads, so a
single exported environment drives the Editor live-backend tests and a built
player identically. Reading the command line is wrapped in a `try`: WebGL denies
`Environment.GetCommandLineArgs()` outright, and there the environment fallback
must still work rather than throwing at startup.

Running two clients against a local stack:

```bash
# Window 1
./DOTSSample -cuvara-gateway-host 10.0.0.7 -cuvara-nakama-host 10.0.0.7 \
             -cuvara-map map_01 -cuvara-instance a

# Window 2 — same backend, a different player
./DOTSSample -cuvara-gateway-host 10.0.0.7 -cuvara-nakama-host 10.0.0.7 \
             -cuvara-map map_01 -cuvara-instance b
```

### `ResolveDeviceId` is what makes N processes N players

**Read this before reporting an area-of-interest bug.** Nakama device
authentication keys the account by device id. Two processes that compute the same
device id are the *same user*: the second login evicts the first, and what is left
on screen is one client alone in an empty world. That is pixel-for-pixel the
symptom of replication or area-of-interest being broken, and it is neither — it is
an identity collision, and no netcode counter will show it. The evicted client
sees a `disconnect{duplicate_login}`, which is the tell.

`BackendCommandLine.ResolveDeviceId(in Settings, string fallbackPrefix)` exists to
make that collision impossible:

- an explicit `-cuvara-device` / `CUVARA_DEVICE_ID` wins, so a launcher can give
  each window a stable name that greps out of the server logs;
- otherwise the id is `<prefix>-<instance label>-<pid>-<UTC ticks>`. The process id
  separates co-located processes; the ticks separate successive runs; the label is
  what you actually read in a log.

If you write your own bootstrap rather than using the DOTS sample, this is the one
piece to copy: any per-machine or per-build constant used as a device id — a
product name, a `SystemInfo.deviceUniqueIdentifier`, a hard-coded `"player1"` —
collapses every co-located client onto one account.

## Press Play: `Assets/Scenes/NetcodeBootstrap.unity`

A development harness that runs the whole core flow against a local backend and
narrates it: mint a dev JWT, gateway auth, `enter_world`, dial the assigned game
server, join, then input up and snapshots down. It draws nothing and implements
no rules.

Settings live in `Assets/Settings/NetworkBootstrapConfig.asset` — gateway host
and port, user id, HS256 secret, map id, input rate. Defaults are the backend's
own: `127.0.0.1:8000`, `dev-secret-change-me`, `map_01`, 15 Hz. **The game server
address is deliberately not configurable**: the gateway hands it back from
`enter_world`, and hardcoding it would bypass the assignment step the harness
exists to exercise (ADR-3).

`Bootstrap/DevJwt` mints the HS256 token, matching `backend/shared/jwt`'s claim
set exactly (`sub`, `iat`, `exp`; `sid`/`jti` omitted). **This is a development
shortcut and not the architecture** — in the shipped design Nakama issues the
token over HTTPS and the client never holds a signing secret. It exists so the
netcode can be exercised before any meta service is wired up.

The component prefers a `NetworkClient` injected by VContainer; with no scope in
the scene it constructs one itself and logs that it did.

### What running it actually proved

Observed end to end against the local Docker stack on 2026-08-11, gateway on
`127.0.0.1:8000`:

```
[bootstrap] step 1/5 — minting a development JWT for 'dev-player'
[bootstrap] step 2/5 — connecting to gateway 127.0.0.1:8000, map 'map_01'
[bootstrap]   → auth: sending the JWT to the gateway
[Net] authenticated with the gateway as 'dev-player'
[bootstrap] step 3/5 — enter_world 'map_01': asking the gateway which game server to dial
[Net] map 'map_01' assigned to 127.0.0.1:9200 over KCP/UDP
[bootstrap]   → dialing the game server directly and spending the join token
[Net] joined 127.0.0.1:9200 as 'dev-player'
[bootstrap]   → join accepted
[bootstrap] step 4/5 — in world as 'dev-player'
[bootstrap] step 5/5 — streaming input at 15 Hz (dt 0.0667s)
[bootstrap] snapshot #15  tick 15391 delta    sent 15  ack 15  rtt 0ms — 1 entities (1 keyframes, 14 deltas), me=(5.81, 1.14)
[bootstrap] snapshot #60  tick 15436 delta    sent 62  ack 62  rtt 0ms — 1 entities (3 keyframes, 57 deltas), me=(9.84, 14.10)
[bootstrap] snapshot #150 tick 15526 keyframe sent 154 ack 154 rtt 8ms — 1 entities (6 keyframes, 144 deltas), me=(-7.68, 6.06)
```

Every hop works: auth, assignment, the direct dial, the join token, input up,
keyframes and deltas down, `ack_tick` tracking the input tick exactly, and the
position walking the synthetic circle.

Two client bugs had to be fixed to get here, both found by running it.

**1. A host-less `server_addr` was rejected.** The stack advertised
`GAMESERVER_PUBLIC_ADDR=":9200"` and the gateway returned it verbatim;
`NetworkEndpoint.Parse` required a host and threw
`server address ':9200' is not host:port`, one step after `enter_world`. Go's
`net.Dial` resolves such an address natively, which is why no Go-side test ever
covered it.

Where the contract actually lives was settled afterwards, and it is **not** in
the client: `GameServer/Program.cs` requires the address advertised through
`GAMESERVER_PUBLIC_ADDR` to be dialable *by the client*, and the wire protocol
specifies no format for `server_addr` at all. A server advertising a
listen-style address is therefore misconfigured, and the deploy was fixed to
advertise `127.0.0.1:9200`.

The client still normalises, as **hardening** rather than as the fix — it keeps
a misconfigured local stack usable. `NetworkEndpoint.IsListenStyleHost` covers
`""`, `"0.0.0.0"` and `"::"` (`"[::]"` arrives as `"::"` once the brackets are
stripped), matching `NormalizeDialAddr` in
`backend/smoketest/smoke/helpers.go` so both ends agree on the set. The
substitute is **the gateway host the client already reached**, not a loopback
literal: a device talking to a LAN or remote gateway must not be redirected to
its own loopback. Every rewrite logs a warning naming the misconfiguration, so
the fallback cannot hide the server-side problem it is compensating for.

**2. Input and heartbeat stalled after exactly one frame when unfocused.** The
symptom was `sent 1 ack 1 rtt 0ms` forever while snapshots kept arriving, which
reads like a broken send path. It was not: `Application.runInBackground` is off
project-wide, so an unfocused player loop stops ticking — `frameCount` stayed at
**1** across six seconds of wall clock while `Time.realtimeSinceStartup`
advanced normally. Snapshots kept coming because socket reads are on background
threads, so the session looks healthy from the outside while no input and no pong
leaves the client, and the server drops it 30 s later for no visible reason. The
bootstrap now sets `Application.runInBackground = true`.

That second one is worth generalising: **any diagnostic that only prints the
server's `ack_tick` cannot distinguish "our input is not landing" from "we are not
sending".** The snapshot log prints `sent N ack M` side by side for exactly that
reason.

**Whether the shipping player should set `runInBackground` is not decided here.**
It is off in `ProjectSettings`, which is a fine default for a single-player game
and the wrong one for a server-authoritative client with a 30 s pong timeout.
That belongs to whoever owns the player settings; the bootstrap only sets it on
itself.

## Known doc/source disagreements

Found while implementing, against `develop` of the backend repo. None of them are
worked around silently; the code follows the source.

1. **`Shared.GameLogic.Systems.SnapshotMerger` does not implement interning.**
   `gameserver-dotnet/docs/API.md` calls it the normative C#/Unity reference for
   the merge, and in the same section says a client MUST implement interning to
   read Protobuf snapshots. It keys entities by `EntitySnapshotData.Id`, and that
   type has no `handle` field at all — so a Unity client that used it against a
   Protobuf connection would key every non-introducing mention under the empty
   string. That is why resolution lives in this assembly, ahead of any merge.
2. **The keyframe clear happens in the other order in the Go reference.**
   `messages.SnapshotState.Apply` resolves handles *before* clearing the table on
   a keyframe, so a handle-only entity on a keyframe resolves against the
   previous interval's bindings — the one path by which a handle can resolve to
   the wrong entity. The C# doc's rule 4 ("clear before applying") is the safe
   one and is what this client does.
3. **`MsgKick` is not on `develop`.** The kick/disconnect pair is implemented
   only on the unmerged branch `docs/wire-protocol-accuracy-and-kick`; on
   `develop` and `main`, `kickLocalUser` sends `disconnect{duplicate_login}`
   alone, and `main`'s `shared/messages` has no type 15 at all. The client
   handles both shapes.
4. **The game-server API doc omits the heartbeat.** Its message table stops at
   type 10, but the server implements ping/pong (11/12) and its
   `HeartbeatLoopAsync` closes a connection after 30 s without a pong. A client
   built strictly from that table is dropped every 30 s with no explanation.
5. **The game server does send a reason on shutdown.** The same doc lists
   `disconnect` as `{}`, and the gateway doc says shutdown "closes sockets
   without a frame" — true of the gateway, but the game server's
   `DrainClientsAsync` sends `disconnect{reason:"server_shutdown"}` to every
   connection before tearing them down.
6. **`boss` is not an entity type.** The doc gives `entities[].type` as
   `player | npc | mob | boss`. `GameServer/Net/EntityTypes.cs` and the schema
   enum know `player`, `mob`, `npc`, `item`, `projectile` — no `boss`. (The
   string survives in a `Shared.GameLogic` comment.) A `boss` would arrive in
   `type_name`, not `type`.
