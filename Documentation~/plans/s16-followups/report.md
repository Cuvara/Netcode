PASS: PR and CI pending (filled when CI settles)

# Run report - s16-followups / netcode (integration)

Candidate SHA: e312f761ec322fa79d58153526107e6face52f8a   (`git rev-parse HEAD` in the QA tree: e312f761ec322fa79d58153526107e6face52f8a - equal)
QA agent: claude (claude-opus-5-5)   Implementers: nc-docs-probe: claude (docs-refresh, probe-peers)
Tree: integration checkout `chore-mvp-s16-followups` (branch `chore/mvp/s16-followups`)
Note: same-family QA; Codex unavailable for this run.

## Acceptance criteria
| Task | Criterion | State | Evidence |
|---|---|---|---|
| nc-docs-probe | docs name v0.57.0 | PASS | `Documentation~/SUPPORT-POLICY.md` header "Written from the tree at **v0.57.0 plus Unreleased**", client manifest pin `#v0.57.0`, Unity floor row `0.57.0`, support-window example `0.57`, reporting example `v0.57.0`; CHANGELOG Unreleased entry names the refresh |
| nc-docs-probe | probe reports correct peers count with a test | PASS | `Runtime/World/WorldState.cs:113` `CountRemotePlayers(selfId)` counts type `"player"` entities other than self; `Samples~/E2ECertification/Scripts/SoloVisibilityProbe.cs` uses it for `peerPresent` and logs `peers` / `peakPeers`; `Tests/Editor/WorldStateRemotePlayerCountTests.cs` filtered headless run: Total 8, Passed 8, Failed 0 (includes the regression case `SelfAndMobs_CountsZero_EvenThoughCountIsFour`) |

## Checks
`run-checks.py --repo netcode --tier fast` (branch diff vs `origin/develop`, run 20261225T101207):
| Tier | Check | State | Evidence |
|---|---|---|---|
| fast | netcode.runtime check-metas | PASS | exit 0 |
| fast | netcode.samples check-metas | PASS | exit 0 (shared output) |
| fast | netcode.tests check-metas | PASS | exit 0 (shared output) |
| fast | netcode.tests headless-tests | PASS | total=864, executed=864, passed=864, failed=0 (Shared.GameLogic `sgl-v0.12.0`) |
| fast | netcode.measurement check-metas | PASS | exit 0 (shared output) |
| fast | netcode.measurement headless-tests | PASS | total=864, executed=864, passed=864, failed=0 (shared output) |
| fast | netcode.package check-metas | PASS | exit 0 (shared output) |
| fast | runner canonical-checkout-guard | PASS | canonical checkout unchanged |
| external | netcode.runtime / netcode.tests / netcode.measurement ci-unity | HUMAN_REQUIRED | Netcode `ci.yml` Unity jobs on this PR |
| external | netcode.samples ci-samples | HUMAN_REQUIRED | Netcode CI job `samples` on this PR |
| external | netcode.package ci | HUMAN_REQUIRED | Netcode `ci.yml` on this PR |
| extended | netcode.package release-ready | HUMAN_REQUIRED | not a release change |

No Unity Editor run in this session; the `unity-test` resource was not used.

## Regressions
- Full headless suite (every `Tests/Editor` file listed in `Tests~/Headless/Cuvara.Netcode.Tests.Headless.csproj`): 864 passed, 0 failed.

Failing at base: none
Fixed: none

## Edge and failure cases
- Null or empty `selfId` - `NullOrEmptySelfId_CountsEveryPlayer(null)` and `("")` - passed; every player is counted.
- Only mobs besides self (the original probe bug) - `SelfAndMobs_CountsZero_EvenThoughCountIsFour` - passed; `Count` is 4, remote players 0.
- Player removed by a delta snapshot - `ARemovedPlayer_DropsTheCount` - passed.
- Empty world - `AnEmptyWorld_CountsZero` - passed.
- Type string matches the codec and server: `Runtime/Codec/ProtobufWireCodec.cs:636` maps `EntityType.Player` to `"player"`; the game server's `EntityTypes.Player` is `"player"`.

## NOT_RUN
- Unity EditMode tests and sample compile - Netcode CI jobs `test` and `samples` - external; they run on this PR (see CI).

## Findings
- none

## Gate
Command: `factory-pipeline.py gate s16-followups.plan.json`   Result: NOT READY (plan-wide)
- Blockers: all name other repos, not netcode (run lead decision: one PR per repo, block only on this repo's blockers):
  - `integration:ubw: no qa verdict`
  - `uitoolkit: integration tree ... has uncommitted changes`
  - `uitoolkit: fast checks not PASS on the integrated tree: check-metas STALE`
  - `platform-openapi-destructive: review is STALE - owned paths changed after 5a162f6466`
  - `ubw-env-passthrough: no review verdict`
- Netcode note: open (report them): ci-unity HUMAN_REQUIRED, ci-samples HUMAN_REQUIRED, release-ready STALE, ci HUMAN_REQUIRED
- Commands the gate printed: not printed - gate NOT READY plan-wide; push and PR commands taken from the run lead's spec

## PR
- URL: pending
- Title: S16 follow-ups: SUPPORT-POLICY refresh for v0.57.0 and SoloVisibilityProbe remote-player count
- Base: develop   Head: chore/mvp/s16-followups

## CI
Command: `gh pr checks <pr> --watch`
| Check | State | Link |
|---|---|---|
| pending | | |

Final state: pending

## Cost
- Sessions: task lead nc-docs-probe, implementer sessions docs-refresh and probe-peers, verify session, integrator
- Models: claude-opus-5-5 (integrator and QA); task sessions per plan records
- Tokens: not recorded

VERDICT: PASS
