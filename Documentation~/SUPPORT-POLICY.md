# Support policy

What `com.cuvara.netcode` supports, how far each feature goes, which configurations CI tests, which
package versions the client pinned together, and how to report a problem.

Written from the tree at **v0.57.1** (`origin/develop` `72623a4` plus release prep), the CI workflow
`.github/workflows/ci.yml`, and the consuming client `IndieRPGMMOAdventure` (`develop` `4e802cf`,
manifest pin `https://github.com/Cuvara/Netcode.git#v0.57.0`). Where an older README or CHANGELOG line says more
than the source does, the source wins.

The compatibility rows in sections 4 to 7 are copied from
[`PACKAGE-COMPATIBILITY.md`](https://github.com/Cuvara/rpg-mmo-server/blob/develop/backend/docs/PACKAGE-COMPATIBILITY.md)
in `rpg-mmo-server` (`backend/docs/PACKAGE-COMPATIBILITY.md`), **As of 2026-12-22**, content commit
`5220100b` (still the latest revision on `origin/develop` when this file was refreshed). That file
is the canonical source. If this file and that file differ, that file wins.

Two things this file keeps apart:

- **Source presence vs. test evidence.** A type in `Runtime/` is not a tested feature. A test that
  compiles is not a test that runs in a given CI job. Each row below names the test files, or says
  there are none.
- **Package CI vs. client use.** CI proves the package builds and its tests pass. A client call site
  proves the client uses the feature. The two are listed in separate columns on purpose.

## 1. Classification key

| Class | Meaning |
|---|---|
| **implemented** | Code exists, is installed by a documented entry point, and has at least one test that exercises it |
| **integrated in client** | The client project has a live call site (named in the Client column), not merely the assembly compiled |
| **sample-only** | Exists only under `Samples~/`; copied into a consumer, never part of the installed package assemblies |
| **data-contract-only** | A type with no producer or no consumer in the package. Safe to reference, does nothing on its own |
| **planned** | Named in a roadmap or changelog; no code in the tree |
| **compile-checked only** | Implemented, but no test names it. CI only proves it compiles. (Used as a qualifier next to *implemented*.) |

## 2. Feature matrix

Paths in **Where** are relative to the package root. Paths in **Tests** are under `Tests/Editor/`
unless stated. Tests marked *(headless)* also run in the `headless` CI job
(`Tests~/Headless/Cuvara.Netcode.Tests.Headless.csproj` lists the files). All test files run in the
`test` job (EditMode). The GameObject path also has PlayMode tests; the `test` job has a filtered
PlayMode step for them that has not run yet (see section 3). No test counts are given: this file
does not count them.

| Feature | Class | Where | Tests | Client |
|---|---|---|---|---|
| Gateway hop over TCP, optional TLS and certificate pin (`TcpTransport`, `TlsOptions`, `GatewayClient`, `WireFraming`, `FrameBuffer`) | implemented, integrated in client | `Runtime/Transport/TcpTransport.cs`, `TlsOptions.cs`, `WireFraming.cs`, `FrameBuffer.cs`; `Runtime/Client/GatewayClient.cs` | `GatewayTlsTests`, `TcpTransportTlsPinTests`, `FrameBufferTests` *(headless)*, `TransportReadPumpTests` *(headless)* | `Assets/Scripts/DI/ClientRootInstaller.cs:71-72` (`DefaultTransportFactory` with `BuildGatewayTlsOptions()`) |
| KCP/UDP gameplay transport, the only gameplay transport (`KcpTransport`, `KcpClientSession`, `Kcp`, `UdpDatagramDrain`, `NetworkEndpoint`). A TCP gameplay assignment is refused | implemented, integrated in client | `Runtime/Transport/Kcp*.cs`, `UdpDatagramDrain.cs`, `NetworkEndpoint.cs`, `TransportKind.cs`, `TransportKinds.cs`, `DefaultTransportFactory.cs` | `KcpCoreTests`, `KcpReliabilityTests`, `KcpGameplayTransportTests`, `KcpCloseFlushTests`, `KcpSilenceTests`, `TransportReceivePacingTests`, `NetworkEndpointTests` (all *headless*); `GameplayTransportPolicyTests` (Editor only: `KcpTransport` shell and the TCP refusal) | `Assets/Scripts/DI/ClientRootInstaller.cs:71` (`DefaultTransportFactory`) |
| KCP datagram encryption (`KcpCrypto`, AES-256-CFB, key from `NetworkSettings.TransportKey`) | implemented, integrated in client | `Runtime/Transport/KcpCrypto.cs` | `KcpCryptoTests` *(headless)* | `Assets/Scripts/DI/ClientRootInstaller.cs:70-72` (passes `backend.TransportKey`) |
| Sealed session: key exchange, frame sealing, sequence check, server identity check (`SealedClientExchange`, `SealedCrypto`, `SealedSession`, `SealedHandshakeClient`, `ServerIdentityVerifier`) | implemented, integrated in client | `Runtime/Crypto/*.cs`, `Runtime/Client/SealedHandshakeClient.cs`, `SealedRefusalReason.cs` | `SealedCryptoTests`, `SealedTransportTests`, `SealedWireMessageTests`, `ServerIdentityVerifierTests` | `Assets/Scripts/DI/ClientRootInstaller.cs:52` (`RequireSealedSession = backend.Sealed`) |
| Protobuf and JSON wire codecs, inbound encoding sniff (`ProtobufWireCodec`, `JsonWireCodec`, `EncodingSniffer`, `Runtime/Json`) | implemented, integrated in client | `Runtime/Codec/*.cs`, `Runtime/Json/*.cs`, `Runtime/Protocol/**` | `CoreV3WireTests`, `ProtocolVersionTests`, `SnapshotV3ResolveTests`, `IdentityWireTests`, `PartyEntryWireTests`, `SnapshotSpeedCodecTests`, `SglIdWireTests` *(headless)*, `SnapshotPipelineReuseTests` *(headless)* | `Assets/Scripts/DI/ClientRootInstaller.cs:70` (`WireEncoding.Protobuf` or `Json`) |
| Generated `Wire.cs` equals the backend's copy | implemented (CI gate, no unit test) | `Runtime/Protocol/Generated/Wire.cs` | CI job `wire` (byte comparison with `rpg-mmo-server` `develop`) | via the client's `com.cuvara.netcode` pin |
| Snapshot interning, delta merge and world state (`SnapshotResolver`, `EntityHandleTable`, `WorldState`) | implemented, integrated in client | `Runtime/Snapshot/*.cs`, `Runtime/World/WorldState.cs` | `SnapshotResolverInterningTests` *(headless)*, `FieldDeltaMergeTests`, `WorldStateTests` *(headless)*, `WorldStateEntityCounterTests` *(headless)*, `SnapshotFreshnessTests` *(headless)*, `WithheldEntityDoesNotFreezeTests` *(headless)* | `Assets/Scripts/DI/Dots/EntityElevationFeeder.cs:70` (reads `WorldState`); resolution runs inside `NetworkClient` |
| Remote entity interpolation (`SnapshotInterpolation`, `InterpolationClock`, `InterpolationRing`, `InterpolationConfig`) | implemented, integrated in client | `Runtime/Interpolation/*.cs`, `Runtime/View/EntitySampleRing.cs` | `InterpolationCoreTests`, `InterpolationScenarioTests`, `InterpolationConfigNormalizationTests`, `RemoteInterpolationContinuityTests`, `DeferUntilBracketedTests`, `ClientStallInterpolationTests` (all *headless*) | `Assets/Scripts/DI/Dots/EcsSessionInstallation.cs:215` (`InterpolationConfig.Default`) |
| View binding (`WorldViewBinder`, `IEntityView`, `IEntityPoseView`, `StopwatchViewClock`) | implemented, integrated in client | `Runtime/View/*.cs` | `WorldViewBinderTests`, `WorldViewBinderLeadTests`, `WorldViewBinderRateGateTests` (all *headless*) | `Assets/Scripts/DI/Dots/EcsSessionInstallation.cs:217` (`new WorldViewBinder(...)`) |
| `GameObjectEntityView` | implemented, **compile-checked only** | `Runtime/View/GameObjectEntityView.cs` | none (excluded from the headless project; no Editor test names it). It is the diagnostic capsule view of the `WorldView` sample, not the supported GameObject path (next row) | not used (client view is `DotsEntityView` from `com.cuvara.dots`, `EcsSessionInstallation.cs:70`) |
| GameObject presentation path (assemblies `Cuvara.Netcode.GameObjects`, and `Cuvara.Netcode.GameObjects.DI` behind the same VContainer gate as `Cuvara.Netcode.DI`): `NetworkWorldPresenter`, `GameObjectViewPool`, `NetworkPrefabLibrary`, `NetworkEntityViews`, `GameObjectTransformSink`, `NetworkGameEventRouter`, overlay and camera helpers, predicted projectile views, `RegisterGameObjectWorld` | implemented, **not yet tested in CI**: no CI run has executed these tests yet. The EditMode files are in the `test` job's EditMode run; the PlayMode files are **compile-checked only** (see the paragraph under the table in section 3) | `Runtime/GameObjects/**` (assembly `Cuvara.Netcode.GameObjects`), `Runtime/GameObjects.DI/**` (assembly `Cuvara.Netcode.GameObjects.DI`) | EditMode, in `Tests/Editor/GameObjects/**`: `NetworkWorldPresenterTests`, `GameObjectViewPoolTests`, `NetworkPrefabLibraryTests`, `ViewPrefabKeyTests`, `NetworkEntityViewsTests`, `GameObjectTransformSinkTests`, `NetworkGameEventRouterTests`, `GameEventRouterTests`, `NetworkAnimatorBridgeTests`, `PredictedProjectileViewsTests`, `ProjectileSpaceTests`, `CameraFollowTests`, `CameraWorldToScreenTests`, `GameObjectWorldRegistrationTests`. PlayMode, in `Tests/Runtime/GameObjects/` (assembly `Cuvara.Netcode.GameObjects.Tests.PlayMode`): `NetworkWorldPresenterPlayModeTests`, `GameObjectViewPoolPlayModeTests`, `NetworkGameEventRouterPlayModeTests`. Sample: `GameObjectStarter` (compiled by CI job `samples`, not run) | not used (the client presents through DOTS) |
| Local movement prediction and reconciliation (`LocalMovePredictor`, `PredictionClockSteering`, `AckLatencyEstimator`, `TickRateEstimator`, `SnapshotStalenessEstimator`, `InputCadence`) | implemented, integrated in client | `Runtime/Prediction/*.cs`; model: `Documentation~/PREDICTION.md` | `LocalMovePredictorTests`, `ReconcileLeadTests`, `ReconcileAdoptionTests`, `ReconciliationDivergenceTests`, `HeldMovementParityTests`, `ClientExecutedGoldenVectorTests`, `PredictionClockRateTests`, `AckLatencyEstimatorTests`, `TickRateEstimatorTests` (all *headless*), `PredictionSurfaceContractTests` *(headless)*, `PredictionModelSelectionTests` | `Assets/Scripts/DI/DotsRegistration.cs:159` (`new LocalMovePredictor(...)`) |
| Projectile prediction (`ProjectilePredictor`) | implemented, integrated in client | `Runtime/Prediction/ProjectilePredictor.cs` | `PredictionModelSelectionTests`, `ClientExecutedGoldenVectorTests` *(headless)* | `Assets/Scripts/DI/Dots/EcsSessionInstallation.cs:648` |
| Reconnect policy, a cause to decision table (`ReconnectPolicy`, `FailureClassifier`) | implemented, integrated in client | `Runtime/Client/ReconnectPolicy.cs`, `FailureClassifier.cs`; table: `Documentation~/NETCODE.md` | `ReconnectDecisionTableTests` *(headless)*, `FailureDecisionBaselineTests` *(headless)*, `FailureClassifierTests` *(headless)*, `ReconnectPolicyTests`, `NetworkClientRetryTests`, `NetworkClientRecoveryTests` | `Assets/Scripts/DI/Dots/EcsSessionInstallation.cs:240` (subscribes `client.Reconnected`); the policy runs inside `NetworkClient` with default settings |
| `sgl_id` handshake and the named build-mismatch failure (`SglIdCheck`, `NetworkSettings.SglId`, `FailureKind.SglVersionMismatch`) | implemented, integrated in client | `Runtime/Client/SglIdCheck.cs`, `NetworkSettings.cs`; `Runtime/Protocol/Messages/JoinToken*.cs` | `SglIdWireTests` *(headless)*, `SglIdRefusalTests` *(headless)*, `SglIdSessionTests` | `Assets/Scripts/DI/ClientRootInstaller.cs:58` (`SglId = SglIdentity.Id`); `Assets/Scripts/DI/SessionFailureMapper.cs:73` reads `ClientSglId`/`ServerSglId` |
| Command channel (`SendCommandAsync`, `CommandCorrelator`, `ServerPushReceived`) | implemented, integrated in client | `Runtime/Client/CommandCorrelator.cs`, `CommandChannelErrors.cs`, `NetworkClient.cs` | `CommandChannelTests` | `Assets/Scripts/Gameplay/Inventory/NetworkClientCommandChannel.cs:33` |
| Join token claims reader (`JoinTokenClaims`) | implemented | `Runtime/Auth/JoinTokenClaims.cs` | `JoinTokenClaimsTests` | not used directly |
| Auth seam (`IAuthProvider`) | implemented, integrated in client | `Runtime/Auth/IAuthProvider.cs` | used through `NetworkClient` in `NetworkClientRetryTests`, `NetworkClientRecoveryTests`, `SglIdSessionTests` | client implements it: `Assets/Scripts/Nakama/Auth/NakamaAuthProvider.cs:32` |
| `DevAuthProvider`, `DelegateAuthProvider`, `DevJwt` (development JWT mint, delegate wrapper) | implemented, **compile-checked only** | `Runtime/Auth/*.cs` | none | not used (the client registers `NakamaAuthProvider`; see `ClientRootInstaller.cs:149-153`) |
| Nakama auth provider | **not in this package** | the client owns it: `Assets/Scripts/Nakama/` | not applicable | `Assets/Scripts/Nakama/DI/NakamaRegistration.cs` |
| VContainer registration (`RegisterNetworking`, assembly `Cuvara.Netcode.DI`; gated on `CUVARA_NETCODE_VCONTAINER`) | implemented, integrated in client | `Runtime/DI/NetworkingRegistration.cs` | `NetworkingRegistrationTests`; CI job `install-probe` row `no-vcontainer` proves the gate | `Assets/Scripts/DI/ClientRootInstaller.cs:68` |
| `NetworkBootstrap` MonoBehaviour (assembly `Cuvara.Netcode.Bootstrap`; same gate) | implemented, **compile-checked only** | `Runtime/Bootstrap/*.cs` | none | `Assets/Scripts/DI/ClientRootInstaller.cs:161` injects it only when a scene hosts one |
| Diagnostics and metrics (`NetworkClientDiagnostics`, `NetworkMetrics`, `NetworkDiagnosticsViewModel`) | implemented | `Runtime/Client/NetworkClientDiagnostics.cs`, `Runtime/Diagnostics/*.cs` | `NetworkClientDiagnosticsTests` *(headless)*, `NetworkMetricsTests` *(headless)*, `NetworkDiagnosticsViewModelTests`, `LinkCounterTests` | not used (no `GetDiagnostics` call in `Assets/Scripts`) |
| Content pipeline client (`ContentClient`, `ContentJsonReader`) | implemented, **compile-checked only** | `Runtime/Content/*.cs` | none; sample `ContentPipeline` is compiled by CI | not used |
| Map transfer (`NetworkClient.TransferToMapAsync`) | implemented, **compile-checked only** | `Runtime/Client/NetworkClient.cs` | none names it | not used (no call in `Assets/Scripts`) |
| WebGL realtime play | **not supported** (`KcpTransport` throws `NotSupportedException`; no fallback) | `Runtime/Transport/KcpTransport.cs:50-51,150`; `Documentation~/NETCODE.md` (WebGL) | none | the client has a WebGL build config, see Platforms in section 3 |
| Samples (20 declared in `package.json`, including `GameObjectStarter`) | sample-only | `Samples~/*` | compile gate only: CI job `samples` | the client holds imported copies under `Assets/Samples/` |
| Ability cast protocol, status effects in snapshot | planned | none (tracked as Cuvara/Netcode#85 and #86 in `Documentation~/NETCODE.md`) | none | none |

## 3. Tested configurations

Source of truth: `.github/workflows/ci.yml`. Triggers: push and pull request on `develop` and `main`.
Every Unity job runs on `ubuntu-latest` through `game-ci/unity-test-runner` (pinned by SHA,
v4.3.2, unchanged since v0.53.0).

| Job id | Name | Unity | What it runs | What it asserts |
|---|---|---|---|---|
| `validate` | Validate package | none (Node, Python) | package metadata and file checks | `package.json` has `name`, `version`, `displayName`, `description`, `unity`; `CHANGELOG.md` has an entry for the current version; every Unity-visible file has a `.meta` (`.github/scripts/check_metas.py`); lists asmdef names |
| `headless` | Headless tests (dotnet) | none (.NET 10) | `dotnet test` on `Tests~/Headless`, with `Shared.GameLogic` checked out at the tag in `package.json` `x-manualDependencies` | the test files listed in the csproj pass; zero executed tests fails the job |
| `samples` | Compile samples (6000.6.7f1) | 6000.6.7f1, EditMode | imports every sample declared in `package.json` (`samples`) into a bootstrapped project that also holds `com.cuvara.dots` `v0.35.1`, `sgl-v0.14.0`, VContainer, MessagePipe, and the Input System package | the samples and the `com.cuvara.dots` netcode adapter compile; samples are not run |
| `test` | Unity Tests (6000.6.7f1) | 6000.6.7f1, EditMode, then a filtered PlayMode run | Step 1: `Tests/Editor` (EditMode) against the package as `file:../package`, with UniTask 2.5.11, VContainer 1.18.0, `sgl-v0.14.0`. Step 2: PlayMode with `-assemblyNames Cuvara.Netcode.GameObjects.Tests.PlayMode`, so only `Tests/Runtime/GameObjects/` runs, with no network. Same action, SHA pin and secrets as step 1 | zero executed tests, any failure or any error fails the job, in each step separately (the PlayMode step has its own assert on `artifacts-playmode/`) |
| `install-probe` | Install probe (`bare`) | 6000.6.7f1, EditMode compile | package only, no registry | informational, may fail (`continue-on-error`) |
| `install-probe` | Install probe (`openupm-registry-only`) | same | package plus the OpenUPM scoped registry | informational, may fail |
| `install-probe` | Install probe (`documented-prereqs`) | same | package, OpenUPM registry, `sgl-v0.14.0`: the install the README documents | **required**: must compile |
| `install-probe` | Install probe (`no-vcontainer`) | same | documented install with VContainer withheld | **required**: must compile; proves `Cuvara.Netcode.DI` and `Cuvara.Netcode.Bootstrap` drop out cleanly |
| `wire` | Generated Wire.cs matches the backend | none | `cmp` of `Runtime/Protocol/Generated/Wire.cs` with `rpg-mmo-server` `develop` | byte-identical, or the job fails with a diff |

**GameObject path evidence.** No pull request and no CI run exist yet for the change that adds the
GameObject path, so no CI run has executed its tests. The status is:

- **EditMode tests** in `Tests/Editor/GameObjects/**`: inside the `test` job's EditMode run, but no
  CI run of that job has been observed on this branch yet.
- **PlayMode tests** in `Tests/Runtime/GameObjects/` (assembly
  `Cuvara.Netcode.GameObjects.Tests.PlayMode`): **compile-checked only**. The filtered PlayMode step
  in job `test` exists, but it has not run yet.

The GameObject path becomes *tested* only once a pull request CI run has executed these tests, and
only for the tests that run executed. Both steps fail on zero executed tests, so a green `test` job
will then mean at least one test ran in each. This file gives no counts, because a count belongs to
one CI run and is read from that run's job log (the `PlayMode tests passed` notice), not from this
file. Anything in the GameObject path that no test in those two sets names stays *compile-checked
only*, and the `GameObjectStarter` sample is compiled by job `samples` and never run.

What is **not** tested by package CI:

- **Live-backend PlayMode.** `Tests/Runtime` also holds the assembly `Cuvara.Netcode.Tests.PlayMode`
  with live-backend measurements (`GameplayV2LiveTests`, `PredictionLatencyMeasurement`,
  `AckAheadOfSendInduction`). The PlayMode step is filtered by assembly name to
  `Cuvara.Netcode.GameObjects.Tests.PlayMode`, so these never run in CI. They need a running
  gateway, Nakama and game server (`LiveBackend.cs`) and CI has no backend and no secrets for one.
- **Samples at runtime.** The `samples` job compiles them. Nothing runs them.
- **Compile-checked only rows** in section 2.
- **Other Unity versions.** Every Unity job uses `6000.6.7f1`.
- **`sgl-v0.14.0` golden vectors beyond the replayed set.** CI pins `sgl-v0.14.0`; the vector files the client never executes (`aoi.json`, `hitbox_rewind.json`, and the `push` kind of `command_opcodes.json`) are not replayed. `custom_fields.json` is not replayed yet: the client reader that shares its fixture (ADR-36, `x3-netcode-reader`) is not shipped. See section 6.
- **`com.cuvara.dots` newer than `v0.35.1`.** Only the `samples` job installs dots, at `v0.35.1`;
  the client pins the same `v0.35.1`.

### Platforms

| Platform | Evidence | Status |
|---|---|---|
| Editor on Linux (`ubuntu-latest`, game-ci image) | CI jobs `test`, `samples`, `install-probe` | EditMode tests pass; the GameObject EditMode and PlayMode tests have no observed CI run yet (section 3). This is the only Unity platform CI runs |
| .NET 10 on Linux | CI job `headless` | headless tests pass |
| Android, Windows | client targets (`IndieRPGMMOAdventure/BuildConfig/base.json`: Android IL2CPP ARM64, Windows x86_64) | **client targets, not package CI.** CI builds no player |
| Linux player | client targets (workspace `CLAUDE.md`); no Linux section in `BuildConfig/base.json` | **client target, not package CI** |
| WebGL | the client has a `webgl` section in `BuildConfig/base.json` | **not supported for realtime play**: gameplay is KCP/UDP only and browsers have no UDP. `System.Net.Sockets` is unavailable for the TCP gateway hop too (`Documentation~/NETCODE.md`, WebGL) |

No CI job builds a player, so no IL2CPP, stripping or AOT statement about this package cites its CI.

## 4. Compatibility matrix

Copied from `PACKAGE-COMPATIBILITY.md`, **As of 2026-12-22**, rpg-mmo-server content commit
`5220100b`. Source:
<https://github.com/Cuvara/rpg-mmo-server/blob/develop/backend/docs/PACKAGE-COMPATIBILITY.md>.

A row means the client pinned the set together in `Packages/manifest.json` on `develop`. It does not
mean this package's CI ran that set. CI pins lag; see section 6.

| Engine contract | SGL tag | com.cuvara.netcode | com.cuvara.dots | com.cuvara.uitoolkit | Status |
|-----------------|---------|--------------------|-----------------|----------------------|--------|
| **0.2** | `sgl-v0.10.0` | `v0.53.0` | `v0.35.0` | `v0.10.0` | **Current** |
| 0.1 | `sgl-v0.9.0` | `v0.53.0` | `v0.35.0` | `v0.10.0` | Superseded 2026-12-09 |

**The canonical matrix is behind the client.** The client refs were read on 2026-12-25: the client
`origin/develop` (`4e802cf`) `Packages/manifest.json` now pins `com.cuvara.netcode` `v0.57.0`,
`com.cuvara.dots` `v0.35.1`, `com.cuvara.uitoolkit` `v0.12.0` and `sgl-v0.14.0`. No canonical row
covers that set, and this file adds none: only `PACKAGE-COMPATIBILITY.md` adds rows. The engine
contract of `sgl-v0.14.0` is **not verified** here.

## 5. Unity floor

| Package | `package.json` `"unity"` | Source |
|---------|--------------------------|--------|
| com.cuvara.netcode `0.53.0` | `6000.6` | Netcode `07b50e3` `package.json` (canonical row) |
| com.cuvara.netcode `0.57.1` | `6000.6` | this tree, `package.json` `"unity"` |

**Unity floor is 6000.6** for this package, at `0.53.0` and at `0.57.1`: a package minor does not
support an editor below `6000.6`. The client project is on `6000.6.7f1`, and package CI runs `6000.6.7f1`.

## 6. CI pins and lag

| Package CI | Pins | Current row | Lag | Source |
|------------|------|-------------|-----|--------|
| Netcode | `sgl-v0.14.0` | `sgl-v0.10.0` (canonical) / `sgl-v0.14.0` (client `4e802cf`) | 4 minors ahead of the canonical row, matches the client pin | this tree `.github/workflows/ci.yml` (`com.rpgmmo.shared-gamelogic` entries, jobs `samples`, `test`, `install-probe`) |
| Netcode | dots `v0.35.1` (job `samples` only) | `v0.35.0` (canonical); client `4e802cf` pins `v0.35.1` | Current: matches the client pin; a patch of the canonical row's minor | this tree `.github/workflows/ci.yml` (`com.cuvara.dots` entry) |
| Netcode `package.json` | `sgl-v0.14.0` | `sgl-v0.10.0` (canonical) / `sgl-v0.14.0` (client `4e802cf`) | 4 minors ahead of the canonical row, matches the client pin | this tree `package.json` `x-manualDependencies.com.rpgmmo.shared-gamelogic` (manual, not UPM-resolved) |

The canonical `PACKAGE-COMPATIBILITY.md` still lists the v0.53.0 CI pins (`sgl-v0.7.0`, dots
`v0.33.0`). The `sgl-v0.14.0` and dots `v0.35.1` rows above are read from this tree, not copied from
it. The sgl pin moved to `sgl-v0.14.0` after `v0.57.1` (it moved to `sgl-v0.12.0` in `v0.57.0`); the dots pin moved in `v0.57.1`.

What this means for Netcode:

- Netcode is tested in CI against `sgl-v0.14.0`, the same tag the client pins. `sgl-v0.9.0` and `sgl-v0.10.0` are older than
  the CI pin and are not tested.
- The Netcode `package.json` `x-manualDependencies` entry points to `sgl-v0.14.0`. It is a manual
  dependency, not UPM-resolved, so the client manifest must pin its own `sgl-v` tag.
- Netcode tags are cut on `develop`: `v0.57.1` is cut on `develop`; read Netcode state from
  `develop`, not `main`. (The canonical file records `v0.53.0` as not contained in `origin/main`
  `88278a6`; this file did not re-check `main`.)

## 7. Support window

Copied from `PACKAGE-COMPATIBILITY.md`. Applies to every row above:

- The **latest minor** (`0.N`) is supported.
- The **previous minor** (`0.N-1`) gets fixes until the next minor (`0.N+1`) ships.
  Example: with netcode `0.57` latest, `0.56` gets fixes until `0.58` ships.
- All four packages are pre-1.0: **any minor may break**. Before moving a pin across a
  minor, read the package's `CHANGELOG.md` entry for that release. Where a release has
  migration notes they sit in that entry (Netcode: inline under a **BREAKING** item in
  `CHANGELOG.md`). SGL changes are in `Shared.GameLogic/CHANGELOG.md`.
- An engine contract MAJOR bump is a breaking change for any customer SGL; a MINOR bump is
  additive.

The Unity floor above is part of the window: a package minor does not support an editor
below its floor.

What is in scope inside the window:

- **In scope:** features classed **implemented** or **integrated in client** in section 2. A bug in
  one of them, on a version inside the window, on a Unity version at or above the floor, is a
  supported report.
- **Not supported features:** rows classed **sample-only**, **data-contract-only** or **planned**,
  and the **WebGL realtime play** row. A report about these is a feature request, not a bug.
- **Compile-checked only** rows are in scope, but no test guards them. Expect a regression test to
  be added with the fix.

## 8. Reporting an issue

Open a GitHub issue at <https://github.com/Cuvara/Netcode/issues>.

Check the support window first. A report against a version outside the window is answered by asking
the reporter to upgrade to the latest minor.

Include:

- Package version or git tag (for example `v0.57.1`), and whether you use the git URL or OpenUPM.
- Unity editor version (for example `6000.6.7f1`).
- Wire encoding: Protobuf or JSON.
- The `Shared.GameLogic` pin (`sgl-v...`) and the `com.cuvara.dots` pin, if you use them.
- Platform and scripting backend (Editor, Android IL2CPP, Windows Mono, and so on).
- Server version, or the wire protocol version, if you know it.
- The `NetworkClientDiagnostics` output (`NetworkClient.GetDiagnostics()`), if available.
- A minimal repro: the shortest steps, or a failing test.
- Expected result and actual result.

**Security problems.** Do not put a security problem in a public issue. Use GitHub private
vulnerability reporting: open the **Security** tab of the repository and choose **Report a
vulnerability**. If that option is not available, open a public issue that only asks for a private
contact. Give no details of the problem in that issue.
