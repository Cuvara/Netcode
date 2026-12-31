DO NOT MERGE. PASS: PR https://github.com/Cuvara/Netcode/pull/236 - CI green (run 51919235682 at 7a8a0a4: 9/9 jobs pass, EditMode 1861/1861, PlayMode GameObjects 21/21).

# Run report - s12-gameobject-first / netcode (integration)

Candidate SHA: 05bebab043c681f03f985d1762f2a4e815979a87   (`git rev-parse HEAD` in the QA tree: 05bebab043c681f03f985d1762f2a4e815979a87 - equal)
QA agent: claude (rerun session; fallback: Codex unavailable, API 401 token_revoked)   Implementers: g0-adr, g1-view-z, g2-prefab-pool, g3-presenter, g4-entity-events, g5-projectiles, g6-overlay, g7-di, g8-sample-tests, g12-docs: claude
Tree: integration worktree of branch feat/netcode/s12-gameobject-first

Unity evidence: no local Unity (owner rule). Unity EditMode, PlayMode and sample compile evidence comes from PR #236 CI run 51916547522 at the candidate SHA (headSha 05bebab, conclusion success). The JUnit/NUnit artifacts `test-results-6000.6.7f1` and `playmode-test-results-6000.6.7f1` were downloaded and parsed for per-test results.

## Acceptance criteria
| Task | Criterion | State | Evidence |
|---|---|---|---|
| g0-adr | Decision record lists identity, transform-sink and CoreCLR rules | PASS | Documentation~/decisions/0001-presentation-contract.md:76 (identity rule), :84 (transform-sink rule), :89 (CoreCLR rule) |
| g0-adr | GAMEOBJECTS.md skeleton exists | PASS | Documentation~/GAMEOBJECTS.md exists |
| g1-view-z | IEntityView unchanged and still called | PASS | `git diff --quiet a4fd7a2 -- Runtime/View/IEntityView.cs` exit 0; legacy-view tests in the 1058/1058 headless run |
| g1-view-z | Z reaches IEntityStateView for local and remote entities | PASS | WorldViewBinderTests height tests (local unpredicted, local predicted, remote jump, vertical-only) in the 1058/1058 headless run |
| g1-view-z | Headless tests for Z pass with non-zero count | PASS | headless-tests total=1058, executed=1058, passed=1058, failed=0 |
| g2-prefab-pool | No Entities reference | PASS | `grep -rl 'Unity.Entities\|Unity.Transforms' Runtime/GameObjects Runtime/GameObjects.DI Runtime/Presentation` = 0 files; GameObjects asmdef references only Cuvara.Netcode.Runtime, Shared.GameLogic |
| g2-prefab-pool | Steady-state Instantiate count is 0 after prewarm in a test | PASS | CI EditMode: GameObjectViewPoolTests.SteadyState_AfterPrewarm_ChurnMakesNoInstantiate Passed; fixture 34/34 |
| g3-presenter | Frame order documented in code and tested headless | PASS | WorldPresenter class remarks; WorldPresenterFrameOrderTests in 1058/1058 headless run |
| g3-presenter | Reset on Reconnected clears predictor and binder state in a test | PASS | WorldPresenterReconnectTests.Reconnected_WithANewSessionObject_ClearsBinderAndPredictorState in 1058/1058 headless run |
| g4-entity-events | Event-once and retrigger-once tests pass | PASS | CI EditMode: GameEventRouterTests.DamageEvent_ReachesTargetExactlyOnce_AsTarget Passed, fixture 12/12; ActionRetriggerTrackerTests in headless 1058/1058 |
| g5-projectiles | HandedOver and Unconfirmed paths tested | PASS | Headless PredictedProjectileTrackerTests HandedOver/Unconfirmed; CI EditMode PredictedProjectileViewsTests.Fire_LiveView_HandedOver_ViewIsPooledWithReasonAndEntityId, Fire_LiveView_Timeout_Unconfirmed_ViewIsPooledWithNoEntityId, HandedOver_OneOfTwoShots_EndsOnlyThatShot Passed |
| g5-projectiles | No Instantiate per shot after prewarm | PASS | CI EditMode: Prewarm_CreatesParkedViews_AndShotsThenMakeNoInstantiate and AfterPrewarm_ManySequentialShotsReuseTheSameInstances Passed; fixture 20/20 |
| g6-overlay | HUD view model tested headless | PASS | HudViewModelTests in 1058/1058 headless run |
| g7-di | package.json version unchanged | PASS | base a4fd7a2 and candidate both `"version": "0.57.1"` |
| g7-di | Core assembly references nothing optional | PASS | Cuvara.Netcode.Runtime refs [UniTask, Shared.GameLogic]; GameObjects refs [Cuvara.Netcode.Runtime, Shared.GameLogic]; VContainer only in GameObjects.DI with defineConstraints [CUVARA_NETCODE_VCONTAINER]; CI "Install probe (no-vcontainer)" success |
| g8-sample-tests | Sample listed in samples[] | PASS | package.json:132 `"path": "Samples~/GameObjectStarter"` |
| g8-sample-tests | Samples~ .meta coverage 100 % | PASS | check-metas exit 0 (fast tier) |
| g8-sample-tests | PlayMode test count on CI is non-zero | PASS | CI check "PlayMode Test Results (GameObjects)": 21/21 passed, 0 failed, 0 skipped |
| g12-docs | CHANGELOG [Unreleased] entry present | PASS | CHANGELOG.md:3 `## [Unreleased]` with G0-G8 entry |
| g12-docs | Audit result in the report | PASS | Identity audit section of the run report |

Totals: 20 criteria, 20 PASS, 0 FAIL, 0 NOT_RUN.

## Checks
Command: `RPG_FACTORY_WORKSPACE=<workspace> python -B rpg-factory/scripts/run-checks.py --repo netcode --repo-path <integration checkout> --tier fast` (rerun once in this session after the g2-prefab-pool owned-path update, exit 0; same counts as the earlier run).
| Tier | Module | Check | State | Evidence |
|---|---|---|---|---|
| fast | netcode.runtime | check-metas | PASS | exit 0 |
| external | netcode.runtime | ci-unity | PASS (CI) | run 51916547522 "Unity Tests (6000.6.7f1)" success; EditMode 1861/1861 |
| fast | netcode.samples | check-metas | PASS | shared output |
| external | netcode.samples | ci-samples | PASS (CI) | "Compile samples (6000.6.7f1)" success; compile-only job, reporter shows 0/0 tests by design |
| fast | netcode.tests | check-metas | PASS | shared output |
| fast | netcode.tests | headless-tests | PASS | total=1058, executed=1058, passed=1058, failed=0 |
| external | netcode.tests | ci-unity | PASS (CI) | EditMode 1861/1861; PlayMode (GameObjects) 21/21 |
| fast | netcode.measurement | check-metas | PASS | shared output |
| fast | netcode.measurement | headless-tests | PASS | shared 1058/1058 output |
| external | netcode.measurement | ci-unity | PASS (CI) | same CI run |
| fast | netcode.package | check-metas | PASS | shared output |
| extended | netcode.package | release-ready | NOT_RUN | release-only; no tag or version bump authorized |
| external | netcode.package | ci | PASS (CI) | run 51916547522: all 9 jobs success (Wire.cs, 4 install probes, validate, headless, samples, Unity tests) |
| fast | runner | canonical-checkout-guard | PASS | canonical checkout unchanged |

Runner summary: PASS 8, HUMAN_REQUIRED 6 (the 5 external rows are satisfied by CI run 51916547522; release-ready is out of scope). No local Unity run, so the `unity-test` resource was not needed or held.

Markdown links: 9 changed .md files, 25 relative links, 0 broken.
Headless count rise: diff against base adds 227 `[Test...]` attribute lines and removes 0; base suite was not rerun (memory limit, one QA run).

## Regressions
- Full unfiltered headless suite 1058/1058 (codec, protocol, prediction, interpolation, transport, world, view, presentation); full Unity EditMode suite 1861/1861 on CI.

Failing at base: none
Fixed: none

## Edge and failure cases
- Remote vertical-only movement and jump convergence; predicted local Z - headless - pass.
- Reconnect with new session, repeated event, no session object, disposal - headless - pass.
- Action sequence wrap, zero, repeat, ten retriggers - headless - pass.
- Projectile handover, unconfirmed timeout, one-of-two handover, reentrant clear - headless and CI EditMode - pass.
- HUD zero/negative max HP, clamp, target removal, reset - headless - pass.
- Pool exhaustion, reset hooks, destroyed views, steady-state churn - CI EditMode GameObjectViewPoolTests 34/34 - pass.
- Package installs without VContainer - CI install probe no-vcontainer - pass.

## NOT_RUN
- release-ready - `run-checks.py --repo netcode --approve release-ready` - release prep (G10) deferred by owner.
- Local Unity - owner rule: no local Unity; CI evidence used instead.

## Findings
- CHANGELOG.md:9 nit: cites CI run 51912487823 (earlier commit); run 51916547522 at the candidate gives the same counts (1861/1861, 21/21). Optional refresh; no behavior impact.

## Identity audit

Carried from the previous integrator's audit at 3792493 (scope unchanged by the later fix commits, which touch presentation sinks, CI evidence and docs only):
- Netcode Runtime: no executable `GetInstanceID` calls. Non-generated `GetHashCode` uses are `ViewPrefabKey` (dictionary hash of full entity-type/content-id strings, not identity) and `Social/Chat/ChatChannelId` (value-key hash). Generated `Wire.cs` protobuf equality hashes are excluded. `NetworkEntityRegistry` stores the full server string id.
- UnityDots Runtime and Runtime.Netcode (read-only): only match is a comment in `ViewArchetypeLibrary.cs` rejecting `string.GetHashCode` for stable hashes.
- Client `Assets/Scripts` (read-only): `HudState`, `PartyMemberRow`, `PlayerStatsSnapshot`, `InventoryRow` implement ordinary value hashes; equality compares full ids. No `GetInstanceID` call.
- Result: no identity defect found. Repeat the audit if identity storage changes.

## Gate
Command: `factory-pipeline.py gate <plan> --allow-same-model`   Result: READY_FOR_PR (exit 0, deliver: pr)
- Blockers: none. The earlier g2-prefab-pool blocker (review recorded by claude, cross-model needs codex) is accepted by the run lead through `--allow-same-model`, because Codex is unavailable (API 401 token_revoked; `codex exec` cannot refresh its access token and needs a human login).
- Integration QA: PASS at 05bebab (rerun report recorded by the previous integrator); pipeline status shows it current, not STALE.
- Open externals (reported): ci-unity HUMAN_REQUIRED, ci-samples HUMAN_REQUIRED, ci HUMAN_REQUIRED (all satisfied by CI, see CI); release-ready STALE (release prep G10 is out of scope).
- SAME_MODEL notes printed by the gate:
  - g0-adr: SAME_MODEL (fallback: codex unavailable); delta at 05bebab after CI/review fixes and later plan tasks; subtask adr SAME_MODEL (single verify)
  - g1-view-z: SAME_MODEL (fallback: codex unavailable); delta after fix 558a34c+86cd60f (codex), claude cross-model to the fix; subtasks interp-z, shell-docs, view-z SAME_MODEL (single verify)
  - g2-prefab-pool: review SAME_MODEL (claude) accepted by --allow-same-model; subtasks s1-runtime, s2-tests SAME_MODEL (single verify)
  - g3-presenter: SAME_MODEL (fallback: codex unavailable); delta at 05bebab; subtasks go-adapter, input-egress, presenter-core, session-gate SAME_MODEL (single verify)
  - g4-entity-events: SAME_MODEL (fallback: codex unavailable); delta after CI fix f65eac8 (fix by codex, reviewer claude cross-model to the fix); subtasks anim-contract, animator-bridge, entity-router SAME_MODEL (single verify)
  - g5-projectiles: SAME_MODEL (fallback: codex unavailable); delta after fix 558a34c+86cd60f (codex), claude cross-model to the fix; subtasks core, reentry-fix, views SAME_MODEL (single verify)
  - g6-overlay: SAME_MODEL (fallback: codex unavailable); subtasks anchors, go-overlay, hud SAME_MODEL (single verify)
  - g7-di: SAME_MODEL (fallback: codex unavailable); delta at 05bebab; subtask installer SAME_MODEL (single verify)
  - g8-sample-tests: SAME_MODEL (fallback: codex unavailable); delta after fix 558a34c+86cd60f (codex), claude cross-model to the fix; subtasks s1-playmode-tests, s2-sample, s3-package-docs, s4-ci-playmode SAME_MODEL (single verify)
  - g12-docs: SAME_MODEL (fallback: codex unavailable); delta at 05bebab
- Commands the gate printed: `git push -u origin feat/netcode/s12-gameobject-first`; `gh pr create --base origin/develop ...` (not run: PR #236 already exists, body updated with `gh pr edit 236 --body-file`); `gh pr checks <pr> --watch`.

## PR
- URL: https://github.com/Cuvara/Netcode/pull/236 (opened earlier by the run lead; body replaced with this report)
- Title: feat(netcode): GameObject-first presentation path (G0-G8, G12) [DO NOT MERGE]
- Base: develop   Head: feat/netcode/s12-gameobject-first
- Owner rule: never merge, no tag, no version bump.

## CI
QA evidence run 51916547522 at the candidate 05bebab: all 9 jobs success.
| Check | State | Link |
|---|---|---|
| Generated Wire.cs matches the backend | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671040 |
| Install probe (bare) | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671211 |
| Validate package | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671264 |
| Headless tests (dotnet) | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671267 |
| Compile samples (6000.6.7f1) | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671346 |
| Unity Tests (6000.6.7f1) | pass (EditMode 1861/1861, PlayMode GameObjects 21/21) | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671354 |
| Install probe (openupm-registry-only) | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671388 |
| Install probe (no-vcontainer) | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671396 |
| Install probe (documented-prereqs) | pass | https://github.com/Cuvara/Netcode/actions/runs/51916547522/job/160513671427 |

Report commit 7a8a0a4 (adds only this file): run 51919235682, all 9 jobs pass - https://github.com/Cuvara/Netcode/actions/runs/51919235682. Test reporter checks: EditMode 1861/1861, PlayMode (GameObjects) 21/21 passed. The reporter check runs (EditMode Test Results, PlayMode Test Results, Sample compile results, install probe summaries) show conclusion neutral by design. `gh pr checks 236 --watch` exit 0.

Final state: green.

## Cost
- Sessions: 3 integrator sessions (two blocked earlier, this final one); task leads and verify sessions per pipeline status.
- Models: integrator claude-opus-5-5 (fallback; Codex unavailable, 401 token_revoked).
- Tokens: not recorded.

VERDICT: PASS
