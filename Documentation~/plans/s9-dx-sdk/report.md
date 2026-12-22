PASS: PR and CI pending (filled when CI settles)

# Run report - s9-dx-sdk / netcode (integration)

Candidate SHA: f850d3652e4ae7dd8a54735d114a92e583f5e156   (`git rev-parse HEAD` in the QA tree: f850d3652e4ae7dd8a54735d114a92e583f5e156 - equal)
QA agent: claude (claude-opus-5-5)   Implementers: nc-connection-profile: codex (profile-code), claude-sonnet-5-5 (profile-docs); nc-quickstart-sample: claude-sonnet-5-5 (qs-docs, qs-scripts, qs-unity-assets, fixes); nc-quickstart-guide: claude-sonnet-5-5 (guide, fix-1, release); nc-release-0-55: claude-sonnet-5-5 (quickstart-version)
Tree: C:/Workspaces/UnityIndie/feat-sdk-s9-dx-sdk (integration checkout, branch feat/sdk/s9-dx-sdk)
Note: same-family QA; Codex disabled by owner (2026-12-22).

## Acceptance criteria
| Task | Criterion | State | Evidence |
|---|---|---|---|
| nc-connection-profile | ConnectionProfile maps onto NetworkSettings; headless tests pass with the new tests counted | PASS | `Runtime/Client/NetworkSettings.cs` ApplyProfile/FromProfile; `ApplyProfileMapsFieldsAndPreservesTransportAndTiming`, `FromProfileCreatesMappedSettings`; `dotnet test --filter FullyQualifiedName~ConnectionProfile`: Passed 27, Failed 0, Total 27; full headless: total=856 executed=856 passed=856 failed=0 (tests compiled in via `Tests~/Headless/Cuvara.Netcode.Tests.Headless.csproj:39-42`) |
| nc-connection-profile | secret-field guard test exists and fails when a field named e.g. apiToken is added (shown once in the report) | PASS | `Tests/Editor/ConnectionProfileTests.cs:206-241` `SerializedFieldGuardRejectsSecretLookingNames` + `SerializedFieldGuardIsProvenToFail`. Live mutation shown once: `git archive HEAD` into a temp dir, added `public string apiToken = string.Empty;` to `ConnectionProfileData`, ran `--filter SerializedFieldGuard`: `Failed SerializedFieldGuardRejectsSecretLookingNames` / "Serialized field name looks like a secret: ConnectionProfileData.apiToken" / `Failed: 1, Passed: 1, Total: 2`. Temp dir removed. |
| nc-connection-profile | NETCODE.md and CHANGELOG updated; .meta for every new file | PASS | `Documentation~/NETCODE.md:234` "## Connection profile"; CHANGELOG `[0.55.0]` entries for ConnectionProfile, ApplyProfile/FromProfile, IServerKeySource, guard test; `check_metas.py`: "All 271 Unity-visible tracked file(s) and 27 folder(s) have a .meta." |
| nc-quickstart-sample | sample listed in package.json samples[] with an asmdef that compiles | PASS | `package.json:44-46` "Quickstart" -> `Samples~/Quickstart`. Unity 6000.6 scratch compile passed at 418bfb9 in task QA (unity-test lock held then). Sample sources unchanged since 418bfb9; runtime changes from the develop merge (`git diff 418bfb9 f850d36 -- Runtime`) are additive only (no removed `public` member lines). Not re-run here: machine lock `unity-test.lock` held by plan s9-sgl-join-compat. CI `samples` job on the PR is the compile gate. |
| nc-quickstart-sample | only Cuvara and Unity packages referenced | PASS | `Samples~/Quickstart/Quickstart.asmdef` references: Cuvara.Netcode.Runtime, Shared.GameLogic, UniTask. `using` in Scripts/*.cs: System*, UnityEngine*, Cuvara.Netcode.*, Cysharp.Threading.Tasks, Shared.GameLogic.Components only |
| nc-quickstart-sample | two clients see each other on a stack, or HUMAN_REQUIRED (multi-client gate) with the exact steps | HUMAN_REQUIRED | Steps: 1. `cd rpg-mmo-server/backend/deploy && docker compose up -d` (gateway 8100, Nakama 7350, game server UDP 9200). 2. Unity 6000.6 project with com.cuvara.netcode, UniTask 2.5.11 and Shared.GameLogic (x-manualDependencies URL); import the Quickstart sample. 3. Add `Quickstart/Scenes/Quickstart.unity` to the Build Profiles scene list; File > Build And Run (client 1). 4. Open the same scene in the Editor and press Play (client 2), or use Multiplayer Play Mode. 5. Expected: both status lines show `Players: 2`, and each client renders the other as a primitive that moves with WASD. |
| nc-quickstart-guide | guide covers empty project to hosted stack with per-step times summing under 60 minutes | PASS | `Documentation~/QUICKSTART.md:24-34` steps 1-8: 3+3+8+3+8+7+8+10 = 50 min (40 without optional step 8) |
| nc-quickstart-guide | version 0.54.0 and dated CHANGELOG heading in one commit; report ends with ready to tag netcode v0.54.0 | PASS (superseded) | f0771e9 set package.json and the dated CHANGELOG heading in one commit. 0.54.0 was then released from develop, so nc-release-0-55 moved this branch to 0.55.0: merge cc742a9 changes package.json and the `[0.55.0] - 2026-12-23` heading together. Ready-to-tag line is now v0.55.0. |
| nc-quickstart-guide | timed-run checklist left for the owner (human gate) | PASS | `Documentation~/QUICKSTART.md:198` "Status: not yet done. This section is a human gate." with the per-step table (`:206-216`) and pass box (`:219`) |
| nc-release-0-55 | origin/develop merged into the topic through this task (no rebase) | PASS | cc742a9 parents 3ff5eb3 + 483e626 (origin/develop HEAD); `git merge-base --is-ancestor origin/develop HEAD` true; every earlier topic merge (a5515ce, f3f2d9b, 3ff5eb3) still in history |
| nc-release-0-55 | release version is the next free one (0.55.0 unless taken) in package.json, CHANGELOG heading, README and QUICKSTART | PASS | remote tags: max v0.54.0, no v0.55*; `package.json:3` 0.55.0; `CHANGELOG.md:5` `## [0.55.0] - 2026-12-23`; QUICKSTART:5/68/71/89/96/188 name v0.55.0; README has no reference to this branch's release (its v0.53.0 install pins come from develop, see Findings) |
| nc-release-0-55 | headless tests pass on the merged tree; report ends with ready to tag netcode v<version> | PASS | headless total=856 executed=856 passed=856 failed=0 at f850d36; ready to tag netcode v0.55.0 (after the PR merges to develop) |

## Checks
`run-checks.py --repo netcode --paths <32 changed files vs origin/develop>` (fast tier, run 20261223T013554):
| Tier | Check | State | Evidence |
|---|---|---|---|
| fast | netcode.runtime check-metas | PASS | exit 0 |
| fast | netcode.samples check-metas | PASS | exit 0 (shared output) |
| fast | netcode.tests check-metas | PASS | exit 0 (shared output) |
| fast | netcode.tests headless-tests | PASS | total=856, executed=856, passed=856, failed=0 (49.6 s) |
| fast | netcode.measurement check-metas | PASS | shared output |
| fast | netcode.measurement headless-tests | PASS | shared output, 856/856 |
| fast | netcode.package check-metas | PASS | shared output |
| fast | runner canonical-checkout-guard | PASS | canonical checkout C:\Workspaces\UnityIndie\Netcode unchanged |
| extended | netcode.package release-ready (approved: release prep) | FAIL (expected, informational) | `package-ready.py`: version 0.55.0, tag_exists False, previous_tag v0.54.0, changelog_section True, check_metas pass, dirty_paths 0; "NOT READY: on branch 'feat/sdk/s9-dx-sdk', releases of com.cuvara.netcode are tagged from 'develop'" - the only reason; clears once the PR merges to develop |
| external | ci-unity, ci-samples, ci | HUMAN_REQUIRED | Netcode ci.yml on the PR |

`run-checks.py --status`: every fast check PASS at f850d36 (current tree), none STALE.

Other checks:
| Check | State | Evidence |
|---|---|---|
| `bash rpg-factory/scripts/checks/netcode-headless.sh` | PASS | sgl-v0.7.0 by git archive; total=856 executed=856 passed=856 failed=0 error=0 timeout=0 aborted=0 |
| `dotnet test --filter FullyQualifiedName~ConnectionProfile` | PASS | Passed 27, Failed 0 |
| `.meta` coverage under Samples~/Quickstart (find comparison) | PASS | 9 non-meta entries, 0 missing .meta; `Samples~/Quickstart.meta` present |
| asmdef references grep | PASS | Cuvara.Netcode.Runtime, Shared.GameLogic, UniTask only |
| package.json version = newest CHANGELOG heading | PASS | 0.55.0 = `## [0.55.0] - 2026-12-23` |
| `git diff origin/develop -- CHANGELOG.md` | PASS | additions only above `## [0.54.0] - 2026-12-22`; develop's [0.54.0] section unchanged |
| relative links resolve | PASS | QUICKSTART -> ../README.md, ../Samples~/Quickstart/README.md, NETCODE.md; README -> Documentation~/QUICKSTART.md: all exist |

## Regressions
- Full headless suite (all modules, includes develop's 0.54.0 tests): 856 executed, 0 failed. No Unity test run in this session (unity-test lock held by plan s9-sgl-join-compat).

Failing at base: none
Fixed: none

## Edge and failure cases
- Secret-looking field added to ConnectionProfileData - temp-copy mutation (`apiToken`) - guard test failed with the field named, as required.
- Unsupported schema version / null profile - `ApplyProfileRejectsNullAndUnsupportedSchema` - PASS.
- Bad PEM, missing/invalid key reference, prefix-matched command-line args - covered by the 27 ConnectionProfile tests - PASS.
- Sample compile against the merged runtime - develop's runtime diff is additive only - carried; CI samples job re-checks.

## NOT_RUN
- Unity 6000.6 scratch compile at f850d36 - `Unity -batchmode -projectPath <scratch> -quit` - machine lock `unity-test.lock` held by s9-sgl-join-compat (client-pin QA); carried from 418bfb9 (sample sources byte-identical), CI `samples` job is the gate.
- Multi-client "two clients see each other" - steps above - human gate (docker stack plus a player build plus the Editor).

## Findings
- README.md:74,78 nit (pre-existing from develop): Git URL install examples pin v0.53.0 although v0.54.0 is released and v0.55.0 is next. Not in this plan's scope; candidate for a README bump at tag time.

## Gate
Command: `factory-pipeline.py gate C:\Users\duycu\.claude\plans\s9-dx-sdk.plan.json --allow-same-model`   Result: READY (Gate: READY_FOR_PR, exit 0), run by the server integrator on 2026-12-23 after all three integration QAs were recorded (netcode PASS at f850d36, platform PASS at ca9cc09, server PASS at 952b282).
- `--allow-same-model` reason: the owner disabled Codex on 2026-12-22, so every review and QA in this plan is same-family (Claude).
- Blockers: none at the READY run. Open notes from the gate: netcode ci-unity, ci-samples, ci HUMAN_REQUIRED (run on the PR), release-ready FAIL (only because the branch is not develop); server aot-publish STALE, integration-e2e STALE, ci-dotnet and ci-integration HUMAN_REQUIRED.
- Stale fast checks were rerun first: netcode check-metas PASS and headless-tests total=856 executed=856 passed=856 failed=0 (evidence netcode-20261223T024653-30608-a759507f.json); server fast tier PASS 7 (dotnet-test total=4026 passed=3842 failed=0 skipped=184).
- Server PR held back: the server topic is 88 commits behind origin/develop and conflicts in backend/gameserver-dotnet/CHANGELOG.md, tools/sgl-template/README.md and tools/sgl-template/tests/export_test.sh (PR #645 feat/sgl/sgl-kit). The run lead added plan task sv-develop-merge; the server PR opens after it.
- Commands the gate printed: `git -C 'C:\Workspaces\UnityIndie\Netcode' push -u origin feat/sdk/s9-dx-sdk`, `gh pr create --base develop --head feat/sdk/s9-dx-sdk --title 'Customer SDK v1: hosting SDK, Cuvara Hosting editor window, Netcode Quickstart, customer CI template' --body-file <report>` (the gate prints `--base origin/develop`; gh needs the branch name `develop`).

## Report location
Netcode's repository root is the UPM package root, so a `docs/` folder would be imported by Unity and fail `check_metas.py` (no .meta). This report lives in `Documentation~/plans/s9-dx-sdk/report.md`, which Unity and the meta check skip.

## PR
- URL: see the PR this report is the body of
- Title: Customer SDK v1: hosting SDK, Cuvara Hosting editor window, Netcode Quickstart, customer CI template
- Base: develop   Head: feat/sdk/s9-dx-sdk

## CI
Command: `gh pr checks <pr> --watch` - results are recorded in the pipeline run report when CI settles.

## Release
READY_TO_TAG netcode v0.55.0 after this PR merges to develop: repo Cuvara/Netcode, tag v0.55.0, the develop merge commit SHA and green CI. The parent creates the tag.

## Cost
- Sessions: integrator rounds 1-2 (netcode) plus the server integrator (gate, report, PR); task sessions are listed in the per-task reports
- Models: integrator QA and delivery claude-opus-5-5
- Tokens: not recorded

VERDICT: PASS
