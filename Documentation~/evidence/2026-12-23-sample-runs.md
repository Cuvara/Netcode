# Sample runs: E2ECertification and PartyDungeonProbe (2026-12-23)

Evidence record for inventory row `netcode-samples` (plan s14-packages-mvp, task nc-samples-run).
Every value below was read from a headless Unity run; nothing is typed from memory.
Host names, IP addresses, key paths and key values are redacted: `<gateway>`, `<nakama>`
and `<vm>` stand for the cloud test stack, and no secret was written to a file, a log or this record.

## Summary

| Harness / probe | First run (2026-12-23, commit `79ae691`) | Rerun (slot 3, 2026-12-24, commit `0ea917c`) |
|---|---|---|
| PartyDungeonProbe (4 cases) | 4/4 PASS | not rerun (the first result stands; the sample did not change) |
| NetcodeE2EHarness (`runSeconds` 70) | FAIL (Nakama SSL error before any check) | **PASS**, every expected check met (1053 snapshots, KCP, sealed, Protobuf) |
| SoloVisibilityProbe (`runSeconds` 75) | FAIL (`TcpTls` without `TlsOptions`) | **PASS** (`DONE`, own entity visible, no `FATAL`); `PEER_VISIBLE` fires with no peer, see finding R1 |
| TwoClientVisibilityHarness | FAIL (Nakama SSL error before any check) | **PASS** (`ASeesB`, `BSeesA`, position advanced, removal observed) |

The first run found the gateway TLS wiring defect (fixed in `0ea917c`); the rerun shows the fix works against the cloud stack.
The first attempt's sections below are kept as history.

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

## Rerun (slot 3, 2026-12-24)

Rerun after commit `0ea917c` (`fix(samples): pass gateway TLS to the transport in the E2E harnesses`), which adds `NewTransportFactory` with
`BuildGatewayTlsOptions()` and the `[SampleNakamaAuth]` TLS diagnostics with one retry. Same stack, same client flags as the first run
(`nakamaScheme=https`, `nakamaPort=7350`, `gatewayPort=8000`, `mapId=map_01`, `requireSealedSession=true`, `gatewayUseTls=true`,
`gatewayTlsCertificatePemPath` = the stack's public certificate). `<gateway>` and `<nakama>` were the same VM, `<vm>`. No deploy hold; the live stack was not touched.

| Item | Value |
|---|---|
| Netcode commit | `0ea917c` (package `com.cuvara.netcode` 0.56.0) |
| Shared.GameLogic pin | `sgl-v0.12.0` |
| Unity | 6000.6.7f1, batchmode, `-nographics`, one Editor session for all three scenes |
| Samples | `Samples~/E2ECertification` recopied from `0ea917c` into the kept scratch project and diffed identical to the worktree (empty diff). |
| Compile | The batchmode compile of the scratch project, which includes both sample assemblies: `error CS` count in the Editor log = **0** (no error CS). |
| `runSeconds` | NetcodeE2EHarness 70 (default); SoloVisibilityProbe 75 (the sample default, not shortened); TwoClientVisibilityHarness has no run length (it ended on its own). |

### Times (UTC, 2026-12-24)

| Event | Time |
|---|---|
| Unity lock taken (machine-wide) | 15:34:06Z (waited from 15:32:05Z for another lane's lock; free RAM 5.5 GB at take) |
| Temporary SSH rule created (`tcp 22`, this machine's /32, description `temp-s14-samples-<UTC stamp>`) | 15:34:13Z |
| First VM contact (SSH key read, exit 0) | 15:34:18Z |
| Temporary SSH rule revoked (by rule id) | 15:34:25Z; rules with the temp description remaining = **0** |
| Unity started | 15:34:25Z |
| Last VM contact (Unity exit; last scene finished 15:38:02Z) | 15:38:13Z |
| Unity lock released | 15:38:13Z |
| Final check after the run | 0 security-group rules with a `temp-s14` description |

The key was read into a process environment variable only (Nakama key length 24; `TRANSPORT_KEY` empty on this stack, so the optional transport key stayed unset). Nothing was written to a file or printed.
The slot was 30 min from first VM contact; the run used 4 min 8 s. No harness was skipped, so there is no NOT_RUN item.

### NetcodeE2EHarness (`runSeconds` 70): PASS

Driver `how=finished`, `FatalError` empty, `Finished=true`.

| Check | Expected | Result | Verdict |
|---|---|---|---|
| Same-user re-auth | `true` | `SameUserOnReAuth=true` (both device auths returned user `ad2e928b...`) | PASS |
| Raw Nakama session token at the gateway | `REJECTED` | `REJECTED - NetworkException: gateway rejected authentication: invalid token` | PASS |
| Gateway JWT source | `nakama rpc gateway_token (raw HTTP)` | same | PASS |
| Join token present | `true` | `true` (length 281) | PASS |
| Transport used | `Kcp` | `Kcp`, map assigned to `<vm>:9000` over KCP/UDP | PASS |
| Encoding | `Protobuf` | `Protobuf` | PASS |
| Sealed session | join accepted and snapshots flowing | `[Net] sealed session established and the server's identity VERIFIED: its Ed25519 signature checked out ...` (5 times in the session: 2 for this harness, 1 solo, 2 two-client) | PASS |
| Snapshots | > 0 (several hundred) | `Snapshots=1053` | PASS |
| Keyframes / Deltas | `Keyframes` >= 1, `Deltas` > 0 | `Keyframes=35`, `Deltas=1018` | PASS |
| Resync | `ResyncRequested=true`, keyframes after > before | `true`; `KeyframesBeforeResync=15`, `KeyframesAfterResync=35` | PASS |
| Run length / heartbeat | `RanSeconds` >= 69, `SurvivedHeartbeatWindow=true` | `RanSeconds=70.07`, `SurvivedHeartbeatWindow=true`, `LastRttMs=140` | PASS |
| Clean disconnect | `true` | `CleanDisconnect=true` | PASS |
| Reconnect inside the 30 s hold | `ReconnectJoined=true`, same user, gap < 30, snapshots > 0 | `ReconnectJoined=true`, `ReconnectUserId` = `AuthedUserId` (`ad2e928b...`), `ReconnectGapSeconds=3.00`, `ReconnectSnapshots=62` | PASS |
| Fatal error / finished | empty / `true` | empty / `true` | PASS |

Other fields: `LastAckTick=1035`, `LastTick=165661`, `WorldCount=76` (the player plus server enemies), `ReconnectWorldCount=40`, `AuthedUserId` = `NakamaUserId1` = `NakamaUserId2`, `ServerAddrDialed=<vm>:9000`.
The gateway hop ran `auth_resp ok` then `enter_world_resp` with `transport='Kcp'`; the join used the pinned gateway TLS (`gatewayTls=True pinned=True`).

Log excerpt (redacted):

```
[E2E] A3 - Nakama at https://<vm>:7350, gatewayTls=True pinned=True, deviceId='unity-e2e-device-0001'
[E2E] A3.2 re-auth same deviceId - user_id=ad2e928b... SAME_USER=True
[E2E] A2 RESULT raw-session-token -> REJECTED - NetworkException: gateway rejected authentication: invalid token
[E2E] B5 enter_world_resp - server_addr(normalised)='<vm>:9000' ... transport='Kcp' join_token_present=True join_token_len=281
[E2E] C6 PASS join accepted, game session connected (session user_id='ad2e928b...')
[E2E] D10 RequestResync() sent at 30.0s (keyframes before=15)
[E2E] C7 snapshot #1050 tick 165649 delta sent 1034 ack 1032 rtt 140ms entities=76 keyframes=35 deltas=1015
[E2E] heartbeat: ran 70.1s, stillConnected=True rtt=140ms survived60s=True
[E2E] D10 keyframes after resync=35 (delta=20)
```

### SoloVisibilityProbe (`runSeconds` 75): PASS

Driver `how=finished`. Report lines: `USER_ID=8656fc67...`, `IN_WORLD as 8656fc67... on map 'map_01' via Protobuf`, then a `count` line every 5 s (`count=38` at t=0, `70` at 5 s, `76` from 10 s on, `peak=76`), `FINAL count=76 peak=76`, `DONE`. No `FATAL`.
Expected: `DONE`, no `FATAL`, own entity visible (`count` >= 1): all met. The gateway TLS wiring is proven for the second harness shape (the first run failed here with `TcpTls` without `TlsOptions`).

`PEER_VISIBLE at t=0s` and `LOCAL_PEER_PRESENT_FOR=75.0s` were printed although no second client was connected. The probe's `peerPresent` is `World.Count >= 2`, and the map's server enemies count. See finding R1.

### TwoClientVisibilityHarness: PASS

| Check | Expected | Result | Verdict |
|---|---|---|---|
| `DistinctIdentities` | `true` | `true` (users `072e6ee1...` and `4e0aa4d6...`) | PASS |
| `ASeesB` / `BSeesA` | `true` / `true` | `true` / `true` | PASS |
| `RemotePositionAdvanced` | `true` | `true` (B as seen by A matched B as reported by B at every 4 s sample, x from -0.95 to 113.14) | PASS |
| `RemovalObservedByA` | `true` | `true` (`WorldCountAAfterBLeft=59`, B gone from A's world) | PASS |
| `FatalError` / `Finished` | empty / `true` | empty / `true` | PASS |

Other fields: `WorldCountA=62`, `WorldCountB=63`, `MaxWorldCountA=MaxWorldCountB=122`, `EntitiesInSnapshotA=122`, `EverSawEachOther=true`, `RemovalWaitSeconds=0.20`.

### Cause evidence for the intermittent Nakama SSL error

Commit `0ea917c` logs `[SampleNakamaAuth] TLS attempt N/2 for <path> failed: unityError=..., pinCheck=...` (a warning) when a pinned https call fails, then retries once.
In this run the Editor log holds **zero** `[SampleNakamaAuth]` warning lines and zero `Unable to complete SSL` lines: every pinned Nakama call (device auth, re-auth, `gateway_token` RPC, for all five sessions) succeeded on the first attempt.
So the intermittent error of the first run did not recur in this one session, and no `pinCheck` value was captured. The retry path stayed untested here. The first run's three scenes (two failed, one passed in one session) cannot be explained from this run alone; treat the error as not reproduced, not as fixed.

### Findings (follow-ups for the E2ECertification sample; the files are outside this subtask's path, not edited)

- **R1. `SoloVisibilityProbe` reports `PEER_VISIBLE` with no peer.** `peerPresent = _client.World.Count >= 2` counts server-spawned enemies (`enemy-*`), so the probe reports a peer at t=0 on any map with NPCs and `LOCAL_PEER_PRESENT_FOR` is meaningless for the two-process shape. Suggested fix: count only entities whose id is not `enemy-` prefixed and not the own id (or a player flag if the snapshot has one). The probe's pass condition (`DONE`, no `FATAL`, own entity visible) is unaffected.
- **R2. Unrelated Editor error at startup:** `ArgumentOutOfRangeException: Index was out of range ...` (Unity Search indexing on a fresh project), same as the first run; not from the package or the samples.

### What the rerun proves

Against the cloud stack (gateway TLS, Nakama https, both pinned, `GAMESERVER_SEALED=require`): device auth, same-user re-auth, the `gateway_token` RPC, the gateway hop, a KCP/UDP game hop with a verified sealed session, 1053 snapshots over 70 s with keyframes, deltas and a resync, heartbeat survival, a reconnect inside the hold, and two clients seeing each other, moving and leaving.
Not proven: the intermittent SSL error's cause, a second client process for `SoloVisibilityProbe` (covered by `TwoClientVisibilityHarness`), WebGL or device builds (this was the Windows Editor).
