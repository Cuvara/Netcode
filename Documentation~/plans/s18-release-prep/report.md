PASS: PR pending, CI pending (filled in after CI settles)

# Run report - s18-release-prep / netcode (integration)

Candidate SHA: 8563fabf0adf9a20f53745ef9c00aa859a5c031e   (`git rev-parse HEAD` in the QA tree: 8563fabf0adf9a20f53745ef9c00aa859a5c031e - equal)
QA agent: claude   Implementers: nc-release-0571: claude (task lead; subtasks ci-dots, version-docs)
Tree: C:/Workspaces/UnityIndie/chore-release-s18-release-prep

Integration QA was recorded PASS for `integration:netcode` at 8563fab (2026-12-25T05:02:37Z). The integration HEAD has not moved since, so this report reuses that QA evidence.

## Acceptance criteria
| Task | Criterion | State | Evidence |
|---|---|---|---|
| nc-release-0571 | package.json 0.57.1 | PASS | `package.json:3` `"version": "0.57.1"` (commit 14bb3d6); CHANGELOG.md:5 `## [0.57.1] - 2026-12-25`; README.md and QUICKSTART.md name v0.57.1 |
| nc-release-0571 | CI samples on dots v0.35.1 | PASS | `.github/workflows/ci.yml:242` `"com.cuvara.dots": "https://github.com/Cuvara/UnityDots.git#v0.35.1"` (was v0.33.0, commit 498b66e); UnityDots tag `v0.35.1` exists on the remote; SUPPORT-POLICY.md matches |

## Checks
`run-checks.py --repo netcode --tier fast --paths .github/workflows/ci.yml Documentation~/SUPPORT-POLICY.md CHANGELOG.md Documentation~/QUICKSTART.md README.md package.json`
(evidence: netcode-20261225T120212-9888-0b243e3e.json)
| Tier | Check | State | Evidence |
|---|---|---|---|
| fast | netcode.package/check-metas | PASS | exit 0 |
| fast | runner/canonical-checkout-guard | PASS | canonical checkout unchanged |
| extended | netcode.package/release-ready | HUMAN_REQUIRED | extended check, not approved in this session |
| external | netcode.package/ci | HUMAN_REQUIRED | graded from PR CI below |

Summary: PASS 2, HUMAN_REQUIRED 2. No Unity test run (no `unity-test` resource taken).

## Regressions
- none run - the change touches only version strings, docs and one CI manifest entry (6 files: ci.yml, SUPPORT-POLICY.md, CHANGELOG.md, QUICKSTART.md, README.md, package.json). No runtime or test code changed. The PR CI runs the full suites.

Failing at base: none
Fixed: none

## Edge and failure cases
- Tag v0.57.1 does not exist yet - expected; tagging is a human step after merge.
- Pinned dots tag v0.35.1 resolves on the remote, so the samples job can fetch it.
- Wire compatibility - `WireProtocolVersion` 3 and `MinimumServerVersion` 2 unchanged; no Runtime files changed.
- Working tree clean after checks.

## NOT_RUN
- netcode.package/release-ready - `run-checks.py --repo netcode --approve release-ready` - extended, needs user approval; the plan does not list it.

## Findings
- none (review noted 4 non-blocking nits)

## Gate
Command: `factory-pipeline.py gate s18-release-prep.plan.json`   Result: READY (Gate: READY_FOR_PR, exit 0)
- Blockers: none
- Notes: netcode open items release-ready STALE, ci HUMAN_REQUIRED; reviews SAME_MODEL (codex unavailable)
- Commands the gate printed: `git push -u origin chore/release/s18-release-prep`; `gh pr create --base develop --head chore/release/s18-release-prep --title 'Release prep: Netcode v0.57.1, unity-build-workflows v7.1.0, stale package compatibility docs'`

## PR
- URL: see the first line of this report
- Title: Release prep: Netcode v0.57.1, unity-build-workflows v7.1.0, stale package compatibility docs
- Base: develop   Head: chore/release/s18-release-prep

## CI
Command: `gh pr checks <pr> --watch`
Results: recorded in the run report sent to the run lead after CI settles.

## Cost
- Sessions: task lead nc-release-0571, 2 implementer subtasks (ci-dots, version-docs), review, QA, integration QA, integrator
- Models: lead claude-opus-5-5 medium; implement claude-sonnet-5-5 medium; review claude-opus-5-5 high; QA claude-sonnet-5-5 high; integrator claude-opus-5-5 medium
- Tokens: not recorded

VERDICT: PASS
