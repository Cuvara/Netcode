# Cuvara Netcode

Client-side networking module for the RPG MMO. Handles wire transport, codec, two-hop handshake (gateway → game server), snapshot resolution and world state management.

**Getting started:** follow [Start your game](Documentation~/QUICKSTART.md) — an empty Unity project to a game running on a hosted stack in under 1 hour.


## Features

- **Wire transport** — gateway hop over TCP (optionally TLS); realtime gameplay over **KCP/UDP only** (reliable UDP, kcp-go v5 compatible, no TCP fallback), 4-byte BE length-prefix framing on both, optional AES-256-CFB datagram encryption for KCP via `NetworkSettings.TransportKey`. KCP/UDP is not available on WebGL, so WebGL builds cannot play realtime gameplay
- **Codec** — JSON and Protobuf wire codecs, distinguished inbound by a one-byte sniff
- **Two-hop handshake** — Gateway auth → JoinToken → Game server connect. Retryable assignment refusals ("server is starting…") consume a join attempt with a jittered pause; the gateway's terminal precondition answers abort with the real error
- **Automatic reconnect** — an explicit policy by disconnect cause (`ReconnectPolicy`, table in `Documentation~/NETCODE.md`): plain drops, heartbeat timeouts and transport errors retry at once, a `server_shutdown` retries after a pause, evictions / user close / protocol faults never. Exponential backoff + jitter inside a 60 s budget (the server's 30 s entity hold starts when the server notices the drop, not when the client does); every round re-authenticates through the registered `IAuthProvider`; permanent server refusals stop the loop early. Observable via `ReconnectProgress`/`ReconnectAttemptStarted`/`Reconnected`/`ReconnectFailed` and the `Reconnecting` state
- **One operation at a time** — connect, transfer, disconnect and reconnect rounds run under an operation generation; a cancelled or superseded flow closes what it dialed and never flips state. Elapsed time (heartbeat age, RTT, budget) runs on a monotonic clock
- **Protocol messages** — Auth, JoinToken, EnterWorld, Ping/Pong, Kick, Disconnect, Snapshot, Input, Resync, and from wire protocol **3** the command channel (Command / CommandResult / ServerPush)
- **Wire protocol 3 ("Core v3", 0.46.0)** — 3D state (`z`, velocity), projectile entities with `owner`/`spawn_seq`, the content stat block and status effects, `effect_id` on game events, and the version 3 input fields (`jump`, `aim_z`, `render_tick`/`render_alpha`, `spawn_seq`). A version 2 server is still supported; every v3 feature is gated on the version the game server echoes
- **Prediction aligned to the server tick that applied each input (0.46.1)** — `ack_applied_tick` lets `LocalMovePredictor` compare a snapshot with the history entry it actually describes; the clock steering has an integral term and is reusable outside the binder as `PredictionClockSteering`. See `Documentation~/PREDICTION.md`
- **Command channel** — `SendCommandAsync(opcode, payload)` returns the server's `CommandResult`, correlated by a per-connection seq; `ServerPushReceived` for unsolicited messages. Payloads are opaque here and encoded with Shared.GameLogic's gameplay codec. Channel failures (not connected, server older than protocol 3, connection closed while in flight) complete with a named `CommandChannelErrors` code instead of hanging
- **Character slots** — `NetworkClient.CharacterId` selects the roster character on enter-world; the server's echo is `ActiveCharacterId`
- **Snapshot resolution** — Entity handle table, delta resolution
- **World state** — Adapter between wire snapshots and `Shared.GameLogic` simulation types
- **Prediction** — Local player movement predicted on input and reconciled against the server's `AckTick`, replaying through `Shared.GameLogic` so client and server agree bit-for-bit. Against a protocol 3 server it steps the 3D `CharacterMotor` over the map's `MapGeometry` (gravity, jump, step-up, walls); against protocol 2 the planar `MovementSystem`. `ProjectilePredictor` predicts the player's own skillshots until the authoritative projectile with the same `spawn_seq` arrives. Refuses to run rather than approximate when it cannot match the server. Hits and damage stay server-authoritative
- **Map transfer** — `NetworkClient.TransferToMapAsync` for seamless map transitions, reusing the gateway redirect flow with no new wire message
- **Network metrics** — `INetworkMetrics` / `NetworkMetrics` with observable RTT, jitter, snapshot rate, bandwidth, reconciliation tracking; event-driven publishing over a configurable window
- **VContainer DI** — One-line registration via `NetworkingRegistration.RegisterNetworking()`
- **Two wire encodings** — Protobuf (the backend default, with entity-id interning and the entity-type enum) and legacy JSON. JSON is the registration default so upgrades do not change behaviour; pass `WireEncoding.Protobuf` to opt in. Ships one vendored third-party binary, `Google.Protobuf` — see `Documentation~/NETCODE.md` for why it is unavoidable.

## Installation

**Requirements:** Unity 6000.6 or later (CI: 6000.6.7f1), UniTask 2.5.11, and VContainer 1.18.0 for the optional DI/Bootstrap assemblies. The DOTS Sample needs Entities, Collections and Entities Graphics 6.6.0 and Burst 2.0.0.

### Git URL

Add the package, the UniTask/`System.Runtime.CompilerServices.Unsafe`/VContainer scoped registry
and `com.rpgmmo.shared-gamelogic` to your project's `Packages/manifest.json`:

```json
{
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
        "com.cysharp",
        "org.nuget",
        "jp.hadashikick.vcontainer"
      ]
    }
  ],
  "dependencies": {
    "com.cuvara.netcode": "https://github.com/Cuvara/Netcode.git#v0.58.0"
  }
}
```

Or **Window › Package Manager › + › Add package from git URL**:
`https://github.com/Cuvara/Netcode.git#v0.58.0`.

The dependencies of this package still come from the OpenUPM scoped registry, so keep the
`scopedRegistries` block in your manifest. The scopes cover UniTask (`com.cysharp`) and
`System.Runtime.CompilerServices.Unsafe` (`org.nuget`), and VContainer
(`jp.hadashikick.vcontainer`), which only the optional DI/Bootstrap assemblies need.

`com.rpgmmo.shared-gamelogic` is **not** on OpenUPM. Add it as a git URL in every case (the value
is in `package.json` under `x-manualDependencies`; see [Dependencies](#dependencies)):

```json
"com.rpgmmo.shared-gamelogic": "https://github.com/Cuvara/rpg-mmo-server.git?path=/backend/gameserver-dotnet/Shared.GameLogic#sgl-v0.14.0"
```

### OpenUPM

**Not yet listed.** The OpenUPM listing is pending approval, so Unity cannot find
`com.cuvara.netcode` on the registry today; use the Git URL route above. The submission steps are
in [Documentation~/OPENUPM.md](Documentation~/OPENUPM.md).

Once the listing is approved, add the `com.cuvara` scope to the same OpenUPM scoped registry and
the package version to your manifest:

```json
{
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
        "com.cuvara",
        "com.cysharp",
        "org.nuget",
        "jp.hadashikick.vcontainer"
      ]
    }
  ],
  "dependencies": {
    "com.cuvara.netcode": "0.58.0"
  }
}
```

Add `com.rpgmmo.shared-gamelogic` as a git URL as shown above.

### Embedded (recommended for development)

Already embedded in `Packages/com.cuvara.netcode/`.

## Dependencies

`Cuvara.Netcode.Runtime` references three assemblies — `UniTask`, `VContainer` and
`Shared.GameLogic` — and all three are required. There is no configuration in which the
package compiles without them.

**Resolved automatically via `package.json`**, provided your project has the OpenUPM
scoped registry (it lives there, not on Unity's registry):

- **UniTask** (`com.cysharp.unitask`) — required; used throughout the transport
- **System.Runtime.CompilerServices.Unsafe**
  (`org.nuget.system.runtime.compilerservices.unsafe`) — required. It is
  `Google.Protobuf`'s own dependency, and this package vendors `Google.Protobuf.dll` in
  `Runtime/Plugins/` without it. Protobuf reaches it the first time it writes a string
  field, which on a Protobuf connection is the very first frame the client sends
  (`auth.token`), so a project missing it throws
  `FileNotFoundException: System.Runtime.CompilerServices.Unsafe` at the handshake rather
  than at import. Until it was declared, the package only worked in projects that happened
  to pull it in transitively through something else — which is why it went unnoticed: the
  consuming client gets it at depth 2 through an unrelated NuGet chain.

**Optional**, and not declared, as of 0.6.0:

- **VContainer** (`jp.hadashikick.vcontainer`) — enables `Cuvara.Netcode.DI`
  (`NetworkingRegistration`) and `Cuvara.Netcode.Bootstrap` (`NetworkBootstrap`). Without
  it those two assemblies are excluded by a `versionDefines` constraint and the rest of the
  package compiles and works unchanged. DI registration is a convenience; the transport is
  the product. Add it to your manifest if you want them.

```json
"scopedRegistries": [
  { "name": "OpenUPM", "url": "https://package.openupm.com",
    "scopes": ["com.cysharp", "jp.hadashikick", "org.nuget"] }
]
```

Without that registry these fail to *resolve*, which at least names the missing package.
Before 0.4.1 VContainer was undeclared, so the same project instead failed to *compile*
with `CS0246: The type or namespace name 'VContainer' could not be found`.

**Must be added manually to your project's `Packages/manifest.json`:**

- **Shared.GameLogic** (`com.rpgmmo.shared-gamelogic`) — deterministic game logic shared
  with the server. **This version is tested against `sgl-v0.14.0`** (the pin in `package.json`).
  Since 0.46.0 it needs the character motor, projectiles, map geometry and snapshot v3 types,
  so it does not compile against `sgl-v0.6.0`.

```json
"com.rpgmmo.shared-gamelogic": "https://github.com/Cuvara/rpg-mmo-server.git?path=/backend/gameserver-dotnet/Shared.GameLogic#sgl-v0.14.0"
```

This one cannot be declared by the package. A UPM package's `dependencies` accepts
registry version ranges only — a git URL is valid in a *project* manifest and nowhere
else — and this is a git subpath, not a published package. `package.json` records it
under **`x-manualDependencies`**, which is informational: the `x-` prefix marks it as not
a UPM key, because nothing resolves it. It was previously called `gitDependencies`, which
read like a declaration Unity would honour and is not.

## Samples

All four are imported from the Package Manager and all four need a running backend.

| Sample | What it is |
|---|---|
| **Demo Bootstrap** | Minimal dev harness scene: press Play and the full connection flow runs against a local backend, logging every step. Mints its own development JWT from a shared secret in the config asset. |
| **World View** | Renders replicated entities as primitive GameObjects so the world can be looked at rather than read from logs. Run one in a player build and one in the Editor to see two clients move around each other. |
| **DOTS Sample** | The full client presented with DOTS/ECS: auth, both handshake hops, replicated entities, combat, economy, a map selector and a HUD. **WASD moves the local player**, with prediction on by default — this is the one to press Play on to judge how movement feels. A built player can be aimed at any backend with `-cuvara-gateway-host` / `-cuvara-nakama-host` (or `CUVARA_*` environment variables), and several instances authenticate as several distinct Nakama users — see "Pointing a build at a backend" in `Documentation~/NETCODE.md`. |
| **E2E Certification** | Certification rig that drives the whole flow from the client with **no signing secret**: Nakama device auth, the `gateway_token` RPC, both handshake hops, the input/snapshot loop, resync, and a reconnect inside the server's 30 s entity hold. Exposes its results as static fields so they can be asserted on rather than read off the console. |

The package has more samples than this table lists. To present the world with plain GameObjects instead of DOTS, import **GameObject Starter** and read `Documentation~/GAMEOBJECTS.md`, which also explains how to choose between the GameObject path and DOTS.

## Documentation

- `Documentation~/QUICKSTART.md` — "Start your game": empty project to a hosted stack in under 1 hour.
- `Documentation~/NETCODE.md` — architecture details, wire protocol spec, and handshake sequence.
- `Documentation~/GAMEOBJECTS.md` — GameObjects: the supported non-DOTS path. Choose GameObject or DOTS, set up the presenter, pools, prediction, projectiles, overlay and DI. Shipped in v0.58.0; see its support status.
- `Documentation~/decisions/` — decision records, starting with 0001 presentation contract (GameObject supported, DOTS recommended).

See `Documentation~/SUPPORT-POLICY.md` for the support window, feature support classes, tested configurations, the compatibility rows from the cross-package matrix, and how to report an issue.

## Branching and releases

**`develop` is the integration branch.** Pull requests target it, release tags are cut on
it, and the tags the Unity client pins point at commits reachable from it.

`main` still exists and CI still builds a push to it, but nothing targets it by default.

### Cutting a release

1. Land the work on `develop`.
2. Bump `version` in `package.json` **in the commit the tag will point at** — the release
   workflow refuses to publish when `package.json` and the tag disagree.
3. Add the matching `## [x.y.z]` heading to `CHANGELOG.md`; the workflow extracts the
   release notes from it by heading.
4. Tag `vx.y.z` on `develop` and push the tag.

`release.yml` triggers on the **tag**, not on a branch, so a tag cut anywhere runs it. The
branch matters for where the work lives, not for whether the release fires.

`release-reminder.yml` watches `develop` and says so when the version there has no tag yet.
It never tags and never publishes: pushing a `v*` tag is the last gate before `npm publish`,
which cannot be undone — a bad version can only be superseded, never withdrawn.

### `main` syncs itself

`sync-main.yml` runs on the tag push and opens a pull request moving `main` to the tagged
commit, set to auto-merge. Nothing to remember and nothing to do by hand.

It opens a PR rather than pushing because `main` requires one plus four passing checks, and
a workflow that bypassed that would be quietly removing the gate from the branch other
people read. When the tag is already reachable from `main` it does nothing and says so; when
the move would not be a fast-forward it opens the PR anyway and warns, rather than choosing
for you.

`workflow_dispatch` takes a tag, for when a tag was pushed while the workflow was broken or
a sync PR was closed.

### Why this is written down

`develop` fell two releases behind `main` (`v0.16.3` and `v0.17.0` were both tagged on
`main`) because the reminder watched a branch nothing was merging into, so nothing noticed.
Anyone branching from `develop` started without those releases. One integration branch, with
the reminder pointed at it, is what stops that recurring.
