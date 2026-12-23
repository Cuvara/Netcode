# Sample runs: E2ECertification and PartyDungeonProbe (2026-12-23)

Evidence record for inventory row `netcode-samples` (plan s14-packages-mvp, task nc-samples-run).
Every value below was read from a headless Unity run; nothing is typed from memory.
Host names, IP addresses, key paths and key values are redacted: `<gateway>`, `<nakama>`
and `<vm>` stand for the cloud test stack, and no secret was written to a file, a log or this record.

## Setup

| Item | Value |
|---|---|
| Netcode commit | `79ae691` on `feat/packages/s14-packages-mvp-nc-samples-run` (package `com.cuvara.netcode` 0.56.0) |
| Shared.GameLogic pin | `sgl-v0.12.0` (resolved to `fe029dd4cba450170b63102b1afff2760839e8bb` in `packages-lock.json`) |
| Unity | 6000.6.7f1, batchmode, `-nographics` |
| Project | Scratch project under the OS temp directory, outside every repo, deleted after the run. `Packages/manifest.json` = the package CI "Bootstrap test project" manifest, with `com.cuvara.netcode` pointing at the worktree through `file:`. |
| Samples | `Samples~/E2ECertification` and `Samples~/PartyDungeonProbe` copied unchanged into `Assets/Samples/`. |
| Driver | A scratch-only Editor script (not part of the package): per scene it opens the scene, sets the serialized fields by reflection from `CUVARA_*` environment variables, enters Play mode with domain and scene reload disabled (so the in-memory field values reach `Start()`), waits for the sample's static `Finished` flag (or the probe's final log line), dumps the static result fields to JSON, and leaves Play mode. |
| Compile | Both sample assemblies compiled with no `error CS` in the Editor log. The only compiler warnings came from the scratch driver itself. |

## Expected values (written before the cloud run)

PartyDungeonProbe (self-contained fake gateway, no backend), expected before its run:

| Case | Expected |
|---|---|
| Map entry | One `enter_world` reaches the fake gateway, `map_id` = `map_01`, `party_id` ABSENT (not `""`). |
| Dungeon entry | `map_id` = `dungeon_01`, `party_id` = the 32-hex party id. |
| Empty party id | `ArgumentException` thrown locally, no `enter_world` sent. |
| Reconnect | At least 2 requests, every one carrying the same `party_id`. |

E2ECertification against the cloud stack (TLS on gateway and Nakama, `GAMESERVER_SEALED=require`, so
`requireSealedSession=true`, `gatewayUseTls=true`, `nakamaScheme=https`, both hops pinned to the stack's public certificate):

| Check | Expected |
|---|---|
| Same-user re-auth (`SameUserOnReAuth`) | `true` |
| Raw Nakama session token at the gateway (`RawSessionTokenResult`) | `REJECTED`: the gateway verifies its own JWT; the `gateway_token` RPC is the documented path. Any other value is reported as a finding, not as a failure of the sample. |
| Gateway JWT source | `nakama rpc gateway_token (raw HTTP)` |
| Join token present (`JoinTokenPresent`) | `true` |
| Transport used (`TransportUsed`) | `Kcp` (KCP/UDP only, ADR-32) |
| Encoding (`EncodingUsed`) | `Protobuf` |
| Sealed session | Join accepted and snapshots flowing with `requireSealedSession=true` against a `require` server (an unsealed or mismatched join is refused, so this is the evidence; there is no result field for it). |
| Snapshots (`Snapshots`) | Greater than 0; at the server's 15 Hz snapshot rate over 70 s, expect several hundred. |
| Keyframes / Deltas | `Keyframes` >= 1 and `Deltas` > 0 |
| Resync | `ResyncRequested` = `true` and `KeyframesAfterResync` > `KeyframesBeforeResync` |
| Run length / heartbeat | `RanSeconds` >= 69 and `SurvivedHeartbeatWindow` = `true` |
| Clean disconnect | `CleanDisconnect` = `true` |
| Reconnect inside the 30 s hold | `ReconnectJoined` = `true`, `ReconnectUserId` = `AuthedUserId`, `ReconnectGapSeconds` < 30, `ReconnectSnapshots` > 0 |
| Fatal error | `FatalError` empty, `Finished` = `true` |

SoloVisibilityProbe (one client alone on the map): `DONE` written, no `FATAL`, own entity visible (`count` >= 1).
No peer is expected, so `PEER_VISIBLE` is not expected. The two-process shape of this probe needs a second client process;
the second client is covered by the two-client harness below.

TwoClientVisibilityHarness: `DistinctIdentities` = `true`, `ASeesB` = `true`, `BSeesA` = `true`,
`RemotePositionAdvanced` = `true`, `RemovalObservedByA` = `true`, `FatalError` empty, `Finished` = `true`.

## PartyDungeonProbe (local, Play mode)

Run: 2026-12-23, Unity process 10:26:17Z to 10:34:13Z (includes first project import and package resolution).
Driver result `how=finished`, driver exit code 0, `failures=0`.

| Case | Result | What the log line says |
|---|---|---|
| Map entry omits `party_id` | PASS | `map_id="map_01", no party_id on the wire` |
| Dungeon entry carries `party_id` | PASS | `map_id="dungeon_01", party_id="8f14e45fceea167a5a36dedd4bea2543"` |
| Empty party id refused locally | PASS | `refused locally: a dungeon entry needs a party id; pass one or call ConnectAsync for a map` (`ArgumentException`, parameter `partyId`) |
| Reconnect re-enters the same instance | PASS | `2 requests, every one carrying party_id="8f14e45fceea167a5a36dedd4bea2543"` |

Log excerpt (client lines, from the Editor log):

```
[PartyDungeonProbe] ── running every case ──
[PartyDungeonProbe] ▶ map entry omits party_id
[Net] gateway did not advertise a wire protocol version; this client speaks 3 and the agreement is unverified (the gateway predates the field)
[Net] join attempt 1/1 failed: gateway could not assign a server: probe: request recorded
[PartyDungeonProbe]   PASS  map_id="map_01", no party_id on the wire
...
[PartyDungeonProbe] ── done ──
```

The "did not advertise a wire protocol version" line is expected here: the fake gateway answers a minimal auth response.
The "join attempt failed" lines are expected too: the fake gateway refuses every assignment on purpose.
One unrelated Editor error appears at startup (`ArgumentOutOfRangeException` in `UnityEditor.Search.SearchDatabase.EnumerateAll`, Unity Search indexing on a fresh project); it is not from the package or the samples.

## Unity lock times

`PLAN` = `.../pipeline/s14-packages-mvp/unity-test.lock` (plan-local); `MACHINE` = `.../pipeline/unity-test.lock` (machine-wide, used from the 14:30Z slot on, per run lead).

| Run | Lock | Taken (UTC) | Released (UTC) | Outcome |
|---|---|---|---|---|
| Local compile + PartyDungeonProbe | PLAN | 2026-12-23T10:26:16Z | 2026-12-23T10:34:13Z | 4/4 PASS |
| Cloud attempt 1 (slot 13:00Z) | PLAN | 2026-12-23T12:59:41Z | 2026-12-23T13:00:27Z | SSH timed out, no Unity process |
| Cloud attempt 2 | MACHINE | 2026-12-23T14:29:38Z | 2026-12-23T14:31:05Z | key parse stopped it, no Unity process |
| Cloud attempt 3 | MACHINE | 2026-12-23T14:33:44Z | 2026-12-23T14:34:33Z | empty `TRANSPORT_KEY` check stopped it, no Unity process |
| Cloud run (final) | MACHINE | 2026-12-23T14:35:05Z | 2026-12-23T14:46:56Z | Unity 14:35:51Z-14:46:55Z, all three scenes ran and FAILED |

The local run waited for the lock from 09:42Z because another lane held it from 09:21Z.

## Cloud run

Stack: the manual stack (gateway TLS, Nakama https with the self-signed certificate, `GAMESERVER_SEALED=require`).
Client flags set on every scene: `nakamaScheme=https`, `nakamaPort=7350`, `gatewayPort=8000`, `mapId=map_01`,
`requireSealedSession=true`, `gatewayUseTls=true`, `gatewayTlsCertificatePemPath` = the stack's public certificate, `gatewayTlsTargetHost` empty.
`<gateway>` and `<nakama>` were the same VM, `<vm>`. Deploy hold: not set (read-only run, run lead decision).
No `cd.yml` run was in progress (latest run on develop completed 2026-12-23T10:32:03Z).

### Attempt 1, slot 13:00Z-13:30Z: NOT_RUN

First VM contact 13:00:06Z. The SSH read of the stack keys timed out (`ssh: connect to host <vm> port 22: Connection timed out`).
A TCP probe at 13:02:34Z-13:03:39Z showed port 22 closed to this machine while 7350 and 8000 answered. Last VM contact 13:03:39Z.
No key was read; no harness ran.

### Slot 14:30Z-15:00Z

Owner-approved temporary SSH ingress rule on the VM's security group for this machine's public /32 (rule description `temp-s14pkg-nc-samples-run-<UTC stamp>`), created before the key read and revoked right after it (earlier than the end of the harnesses, because SSH is only needed for the key read), plus a revoke in a `finally`. Four rules were created and each was verified gone with `describe-security-group-rules` (0 remaining); a final check after the run found 0 rules with the `temp-s14pkg` prefix.

| Rule | Created (UTC) | Revoked (UTC) | Verified gone |
|---|---|---|---|
| attempt 2 | 14:30:31Z | 14:31:04Z | yes |
| key-name diagnostic (names only, no values) | 14:31:54Z | 14:32:23Z | yes |
| attempt 3 | 14:34:04Z | 14:34:32Z | yes |
| final run | 14:35:18Z | 14:35:50Z | yes |

VM contact in the slot: first 14:30:36Z (SSH), last 14:46:55Z (Unity process exit; the last harness finished at 14:46:29Z).

Why attempts 2 and 3 did not start Unity: SSH worked (exit 0), but the stack's `.env` has `TRANSPORT_KEY=` **empty**
(the diagnostic listed key NAMES only: `NAKAMA_SERVER_KEY`, `NAKAMA_HTTP_KEY`, `NAKAMA_TLS_KEY`, `TRANSPORT_KEY`, `GATEWAY_TLS_KEY`).
My wrapper treated an empty transport key as missing. Fixed in the scratch wrapper: Nakama key required, transport key optional.
The stack therefore runs gameplay without the outer transport key; sealing (ADR-22) is the protection on that hop.
The Nakama key was read into a process environment variable only (length 24, never printed, never written).

### Results: all three scenes FAILED, and the failure is in the samples, not the stack

| Scene | Result | Cause (first fatal line) |
|---|---|---|
| NetcodeE2EHarness (`runSeconds` 70) | FAIL, `Finished=true`, no check reached | `FatalError = UnityWebRequestException: Unable to complete SSL connection` at the first Nakama call (device auth) |
| SoloVisibilityProbe (`runSeconds` 30) | FAIL | Nakama device auth and `gateway_token` succeeded (`USER_ID=406677e2...`), then `FATAL TransportException: TransportKind.TcpTls was requested but this factory has no TlsOptions; construct DefaultTransportFactory with them, or ask for TransportKind.Tcp` (12 gateway attempts, each refused locally) |
| TwoClientVisibilityHarness | FAIL, `Finished=true`, no check reached | `FatalError = UnityWebRequestException: Unable to complete SSL connection` at the first Nakama call |

`NetcodeE2EHarness` result fields as dumped (nothing was reached, so every counter is the field default):
`SameUserOnReAuth=false`, `RawSessionTokenResult=""`, `JoinTokenPresent=false`, `TransportUsed=""`, `Snapshots=0`, `Keyframes=0`, `Deltas=0`,
`ResyncRequested=false`, `RanSeconds=0.00`, `SurvivedHeartbeatWindow=false`, `CleanDisconnect=false`, `ReconnectJoined=false`, `ReconnectSnapshots=0`, `EncodingUsed=""`.
`TwoClientVisibilityHarness`: `DistinctIdentities=false`, `ASeesB=false`, `BSeesA=false`, `RemotePositionAdvanced=false`, `RemovalObservedByA=false`, `MaxWorldCountA=0`, `MaxWorldCountB=0`.

Per expected check, E2ECertification: every row of the expected-values table above is **FAIL (not reached)**; no row passed and none can be called PASS from this run.

### Findings (follow-ups for the E2ECertification sample; these files are outside this task's owned paths, so they were not edited)

1. **Gateway TLS is never wired into the transport factory (reproduced by SoloVisibilityProbe, same code in the other two).**
   `NetcodeE2EHarness`, `SoloVisibilityProbe` and `TwoClientVisibilityHarness` build `new DefaultTransportFactory(CUVARA_TRANSPORT_KEY)` with no `TlsOptions`,
   while commit `79ae691` set `GatewayUseTls` and the pinned certificate on `NetworkSettings`. `DefaultTransportFactory` then refuses `TcpTls` by design.
   The fix is to pass the options the settings already describe: `new DefaultTransportFactory(key, settings.BuildGatewayTlsOptions())`
   (`NetworkSettings.BuildGatewayTlsOptions()` exists and returns the target host and pinned certificate), in every place the three scripts create a factory
   (`NetcodeE2EHarness` has four, `SoloVisibilityProbe` one, `TwoClientVisibilityHarness` one). Not run after the fix: the slot ended.
2. **Intermittent `Unable to complete SSL connection` on the pinned Nakama https call.** The same `SampleNakamaAuth` code with the same pin
   failed in `NetcodeE2EHarness` and `TwoClientVisibilityHarness` and succeeded in `SoloVisibilityProbe` (after about 20 s) inside one Editor session.
   Not diagnosed. Candidates to check first: the pinned-DER comparison in `SamplePinnedCertificateHandler` against the certificate the stack serves now
   (a stale public copy would fail every time, so the one success argues against it), the Editor's TLS stack on the first request of a Play session, and the Nakama TLS endpoint under load.
3. The scratch wrapper needed the empty-transport-key fix above; this is wrapper-only and not a package or sample defect.

### What this run proves and does not prove

- Proven: the stack's Nakama https endpoint, device auth and `gateway_token` RPC answered from a Unity client at least once (`SoloVisibilityProbe`); the gateway and Nakama ports were reachable; the temporary SSH rule mechanism worked and was cleaned up.
- Not proven: any gateway hop, KCP hop, sealed session, snapshot, keyframe, delta, resync, heartbeat, reconnect, visibility or removal result. Those stay NOT_RUN until finding 1 is fixed and the run repeated in a new slot.

### Rerun

After the sample fix is committed, copy `Samples~/E2ECertification` into the scratch project and run the scratch wrapper `run-unity.ps1 -Scenes e2e,solo,two -Cloud` with `NC_RUN_SECONDS_SOLO=30`.
It takes the machine-wide lock, creates and revokes the temporary SSH rule, reads the key into the process environment, and leaves no secret on disk.
