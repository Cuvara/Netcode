PENDING: PR and CI filled after push

# Run report - s20-pins-ci-hardening / netcode (integration)

Candidate SHA: 7e3bcfd0ee4c715e4dca3403141d6228cd45e912   (`git rev-parse HEAD` in the QA tree: 7e3bcfd0ee4c715e4dca3403141d6228cd45e912 - equal)
QA agent: claude   Implementers: nc-wire-fetch-retry: claude
Tree: C:/Workspaces/UnityIndie/chore-mvp-s20-pins-ci-hardening

## Acceptance criteria
| Task | Criterion | State | Evidence |
|---|---|---|---|
| nc-wire-fetch-retry | step retries transient 5xx | PASS | `.github/workflows/ci.yml:627` `curl -fsSL --retry 5 --retry-all-errors --retry-delay 5 --connect-timeout 20 --max-time 120` (commit 02a1fe6). Same flags (retry delay shortened to 1 s for the test) against a local server answering 503 twice then 200: exit 0, body fetched, 3 requests. CHANGELOG.md `[Unreleased] / Changed` entry present (commit cfd32fc). |

## Checks
`run-checks.py --repo netcode --paths .github/workflows/ci.yml CHANGELOG.md --tier fast`
(evidence: netcode-20261225T144122-7700-fd999ba9.json)
| Tier | Check | State | Evidence |
|---|---|---|---|
| fast | netcode.package/check-metas | PASS | exit 0 |
| fast | runner/canonical-checkout-guard | PASS | canonical checkout C:\Workspaces\UnityIndie\Netcode unchanged |
| extended | netcode.package/release-ready | HUMAN_REQUIRED | extended release check; this is not a release |
| external | netcode.package/ci | HUMAN_REQUIRED | "Netcode CI green" - graded from PR CI by the integrator |

Summary: PASS 2, HUMAN_REQUIRED 2. No Unity test run (no `unity-test` resource taken).

## Regressions
- none run - the diff against base 54a076d is 2 files (ci.yml: 1 curl line plus 3 comment lines; CHANGELOG.md: 4 lines). No runtime or test code changed. PR CI runs the full suites, including the `wire` job.

Failing at base: none
Fixed: none

## Edge and failure cases
- Transient 503 x2 then 200 - local flaky server, retry flags as in ci.yml - exit 0, 3 requests (recovered).
- Persistent 503 - local server always 503 - exit 22 after 6 requests (1 + 5 retries); a real outage still fails the step.
- Local curl is 8.16.0; ubuntu-latest curl supports `--retry-all-errors` (needs >= 7.71).
- Working tree unchanged by QA; temporary files lived outside the repo and were removed.

## NOT_RUN
- netcode.package/ci - `gh pr checks <pr> --watch` - external; graded after the PR is opened.

## Findings
- .github/workflows/ci.yml:627 nit `--retry-all-errors` also retries a non-transient 404, delaying a hard failure by about 25 s. Acceptable; no fix required.

## Gate
Command: `factory-pipeline.py gate C:\Users\duycu\.claude\plans\s20-pins-ci-hardening.plan.json`   Result: NOT READY (exit 1), plan-wide
- Netcode blockers: only "integration tree has uncommitted changes" (this report, cleared by its commit). Netcode QA PASS recorded at 7e3bcfd.
- Other repos, own PRs (do not block this PR, per the run lead's per-repo PR decision):
  - client: integration tree has uncommitted changes
  - client: fast checks not PASS on the integrated tree: package-pins STALE
  - integration:client: no qa verdict
  - integration:server: no qa verdict
  - integration:ubw: no qa verdict
  - client-pins: QA BLOCKED at bf4403af4f
  - ubw-ci-release-branches: no review verdict
- Netcode notes: release-ready STALE (extended, not a release), ci HUMAN_REQUIRED (graded on this PR); nc-wire-fetch-retry review SAME_MODEL (Codex off).
- Commands the gate printed: not printed - gate NOT READY plan-wide; push and PR follow the per-repo PR decision.

## PR
- URL: pending
- Title: ci(wire): retry transient failures on the Wire.cs fetch
- Base: develop   Head: chore/mvp/s20-pins-ci-hardening

## CI
Command: `gh pr checks <pr> --watch`
| Check | State | Link |
|---|---|---|
| pending | pending | pending |

Final state: pending

## Cost
- Sessions: integrator 1 (this session); task lead and review sessions for nc-wire-fetch-retry not counted here
- Models: integrator claude-opus-5-5
- Tokens: not recorded

VERDICT: PASS
