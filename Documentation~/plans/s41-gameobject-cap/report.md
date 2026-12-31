PASS: netcode QA PASS at 43f6485; gate READY_FOR_PR; PR and CI results are on the pull request

# Run report - s41-gameobject-cap / netcode (integration)

Candidate SHA: 43f6485f8f6e0e6c96a693cbf2b31f085ce23c60   (`git rev-parse HEAD` in the QA tree: 43f6485f8f6e0e6c96a693cbf2b31f085ce23c60 - equal)
QA agent: claude   Implementers: g12-docs-cap-audit: claude
Tree: `${RPG_FACTORY_WORKSPACE}/test-measure-s41-gameobject-cap` (integration checkout, branch test/measure/s41-gameobject-cap)

Diff vs base `7f248ad` (origin/develop): 4 files, +242 / -12 (`CHANGELOG.md`, `Documentation~/GAMEOBJECTS.md`, `Documentation~/decisions/0001-presentation-contract.md`, new `Documentation~/evidence/IDENTITY-AUDIT.md`). Docs only; no `Runtime/`, `Tests/` or `Samples~/` change.

## Acceptance criteria
| Task | Criterion | State | Evidence |
|---|---|---|---|
| g12-docs-cap-audit | docs state DOTS recommended, GameObject supported with the measured cap and its run id | PASS | `Documentation~/GAMEOBJECTS.md` "Choose GameObject or DOTS": "DOTS stays the recommended path. The GameObject path is supported"; measured result "no cap found on PC up to 1600 entities for either path" with run ids `g14-pc-gameobject-20261231-4..-6`, `-1x..-3x` and `g14-pc-dots-20261231-4..-6`, `-1x..-3x`; source record `docs/measurements/G14-ENTITY-CAP.md` at client commit `a0ba405`. Every quoted P95 range matches the record's per-repeat values (GameObject 800: 1.095/1.103/1.146 -> "1.10 to 1.15"; 1600: 1.810/1.831/1.844 -> "1.81 to 1.84"; DOTS 800: 2.822/2.955/2.878 -> "2.82 to 2.96"; 1600: 5.169/5.130/5.085 -> "5.09 to 5.17"; ratios 2.61 and 2.80 -> "about 2.6 / 2.8"). Android is stated NOT_RUN, with no number. The plan's wording expected "a lower cap"; the measurement found none, and the docs state the measured result instead of the assumption (the old "lower entity cap" claims are removed from GAMEOBJECTS.md, its Known limits line, and decisions/0001). |
| g12-docs-cap-audit | audit list committed | PASS | `Documentation~/evidence/IDENTITY-AUDIT.md` (192 lines, commit `771a1f4`): four repos with audited commits, reproduce commands, verdict per hit, totals 0 fix / 1 ticket (client `.claude/skills/unity-skill-create/SKILL.md:117`). Spot check on HEAD: `git grep -nE 'GetInstanceID|GetEntityId' HEAD -- Runtime Tests Samples~ Tests~ ':!*.meta'` returns 1 line, the XML comment at `Runtime/GameObjects/Entities/NetworkEntityRegistry.cs:12`, as the audit states; `git grep -c GetHashCode HEAD -- Runtime/Protocol/Generated/Wire.cs` = 161, as the audit states. |

## Checks
`run-checks.py --repo netcode --repo-path . --paths CHANGELOG.md Documentation~/GAMEOBJECTS.md Documentation~/decisions/0001-presentation-contract.md Documentation~/evidence/IDENTITY-AUDIT.md --tier fast` (evidence run `netcode-20270101T052451-11292-6b82ca62`). No Unity test run; the `unity-test` resource was not needed or held.
| Tier | Check | State | Evidence |
|---|---|---|---|
| fast | netcode.package/check-metas | PASS | exit 0 |
| fast | runner/canonical-checkout-guard | PASS | canonical checkout unchanged |
| extended | netcode.package/release-ready | HUMAN_REQUIRED (not required) | release prep only; docs-only change needs no tag |
| external | netcode.package/ci ("Netcode CI green") | pending - PR CI | runs on the PR in integrator step 4; recorded in the run report |

## Regressions
- none run - docs-only diff; no code, test or asmdef path changed. Package CI on the PR covers the full suites.

Failing at base: none
Fixed: none

## Edge and failure cases
- Local absolute paths or user folder names in public docs - grep for drive-letter paths, home-directory prefixes and the local user name over the 4 changed files - 0 hits.
- Removed claim left elsewhere - `GAMEOBJECTS.md` Known limits and `decisions/0001` both updated; no remaining "lower entity cap" text in the diff's files.
- Internal link `evidence/IDENTITY-AUDIT.md` from GAMEOBJECTS.md - target exists in the tree.
- `.meta` for the new file - not needed (`Documentation~` is ignored by Unity); check-metas PASS.

## NOT_RUN
- Netcode CI - `gh pr checks <pr> --watch` - runs after push (integrator step 4).

## Findings
- `Documentation~/GAMEOBJECTS.md` (Source bullet) low: it cites client commit `a0ba405`, which is not yet on any client remote branch (`git branch -r --contains a0ba405` is empty after fetch). Expected fix: the client task's PR (g14-cap-measure) must land with that commit kept (merge commit, no squash), or the reference must be updated. Not a blocker for this repo.
- Identity audit follow-ups (client ticket for the skill snippet; optional Netcode CI grep guard) are for the run lead, as the audit states.

QA verdict recorded: `factory-pipeline.py verdict ... --task integration:netcode --phase qa --sha 43f6485f8f6e0e6c96a693cbf2b31f085ce23c60 --state PASS`.

## Gate
Command: `factory-pipeline.py gate s41-gameobject-cap.plan.json`
- First integrator run: NOT READY (run twice, 10 minutes apart; exit 1). Blocker then: `client: uncommitted changes outside the recorded baseline: docs/plans/s41-gameobject-cap/report.md`.
- The two integrators' uncommitted run reports blocked the gate for each other (deadlock); the gate also listed `netcode: fast checks not PASS on the integrated tree: check-metas STALE`. The run lead allowed committing both run reports before READY to break it.
- Current result: READY_FOR_PR (exit 0, deliver: pr), after both run reports were committed and the netcode fast checks were rerun at the new HEAD (check-metas PASS).
- Notes: client tree dirty only with the recorded baseline (14 files); client unity-editor HUMAN_REQUIRED; netcode release-ready STALE (release prep only), ci HUMAN_REQUIRED (PR CI); QA and review verdicts cover HEAD (only run lead files changed since); SAME_MODEL notes for both tasks (Codex unavailable).
- Commands the gate printed: `git push -u origin test/measure/s41-gameobject-cap`, `gh pr create --base develop --head test/measure/s41-gameobject-cap ...`, `gh pr checks <pr> --watch` for each repo.

## PR
- URL: this pull request (client and netcode PRs are cross-linked in their descriptions)
- Base: develop   Head: test/measure/s41-gameobject-cap

## CI
Command: `gh pr checks <pr> --watch`
Final state: see this pull request's checks; the integrator records the final CI state in its report to the run lead

## Cost
- Sessions: 2 (netcode integrator, then the joint client + netcode integrator)
- Models: claude-opus-5-5
- Tokens: not recorded

VERDICT: PASS
