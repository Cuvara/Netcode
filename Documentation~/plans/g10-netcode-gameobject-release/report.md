PENDING: release PR creation and CI; integration QA PASS and gate READY_FOR_PR.

# Run report - g10-netcode-gameobject-release / netcode (integration)

Candidate SHA: 18fe5314dfa0acc7261d460e6f56027025b05ae4 (`git rev-parse HEAD` in the integration checkout: equal).
QA agent: codex. Implementers: nc-release-0580 implementation workers, coordinated by the task lead.
Tree: integration checkout, branch `chore/netcode/g10-gameobject-release`.

This prepares com.cuvara.netcode 0.58.0 with the GameObject-first presentation path, dated release notes, consistent installation and support documentation, and complete sample folder metadata. The run lead explicitly preserved the recorded integration QA PASS and refreshed its fast-tier evidence; this integrator did not rerun QA or local tests.

## Acceptance criteria

| Task | Criterion | State | Evidence |
|---|---|---|---|
| nc-release-0580 | package.json 0.58.0 | PASS | Recorded QA parsed version 0.58.0; 0 missing required manifest fields. |
| nc-release-0580 | CHANGELOG [0.58.0] dated, Unreleased empty | PASS | 1 heading dated 2026-12-31; 0 nonempty Unreleased lines; 30 release body lines. |
| nc-release-0580 | release PR merged on green CI | DEFERRED | Run lead owns merging after this integrator delivers the PR and green CI. |
| nc-release-0580 | READY_TO_TAG v0.58.0 sent to parent with commit sha | DEFERRED | Run lead owns the post-merge release-readiness check and exact-commit handoff. |

Counts: 2 applicable acceptance criteria PASS, 0 FAIL; 2 post-PR criteria deferred by explicit run lead ruling.

## Checks

Recorded command: `run-checks.py --repo netcode --repo-path <integration-checkout> --paths package.json CHANGELOG.md README.md Documentation~/ Samples~/DemoBootstrap/ Samples~/WorldView/ --tier fast`, with `RPG_FACTORY_WORKSPACE` set to the workspace root.
Refreshed evidence: `netcode-20261231T221739-18112-92def8e1.json`, candidate 18fe5314dfa0acc7261d460e6f56027025b05ae4.

| Tier | Module | Check | State | Evidence |
|---|---|---|---|---|
| fast | netcode.samples | check-metas | PASS | 427 tracked Unity-visible files and 77 folders have metadata; exit 0; 0.4 s. |
| external | netcode.samples | ci-samples | HUMAN_REQUIRED | Compile samples job on the integration PR. |
| fast | netcode.package | check-metas | PASS | Same execution and output shared with netcode.samples; 0.0 s. |
| extended | netcode.package | release-ready | HUMAN_REQUIRED | Outside fast tier; post-merge readiness belongs to the run lead. |
| external | netcode.package | ci | HUMAN_REQUIRED | Full CI workflow on the integration PR. |
| fast | runner | canonical-checkout-guard | PASS | Canonical checkout unchanged. |

Recorded runner counts: 3 PASS, 3 HUMAN_REQUIRED, 0 FAIL; the two metadata rows share 1 actual execution. The gate also reports the earlier extended `release-ready` FAIL: `NOT READY: releases are tagged from develop`. The run lead confirmed this is expected on the topic branch and requires a post-merge check on develop.

## Regressions

- Recorded repository-wide metadata coverage: 427 files and 77 folders, 0 missing; canonical checkout guard passed.
- No runtime source changed in this release-preparation diff. PR CI provides runtime, Unity and sample coverage.

Failing at base: none demonstrated.
Fixed: none reclassified.

## Edge and failure cases

- Manifest: 20 declared samples, 20 existing sample directories, 0 missing directories.
- Additional sample metadata review: 10 non-meta files/folders below DemoBootstrap and WorldView, 0 missing adjacent metadata files.
- Release extraction: exactly 1 dated heading, 0 nonempty Unreleased lines, 30 release body lines.
- This integrator verified the candidate HEAD before delivery and started 0 local test runs, 0 Unity Editors and 0 test-slot owners. Pipeline status and slot-directory inspection show no run-all slot for this checkout.

## NOT_RUN

- Local Unity tests: no Editor started; no local unity-test resource acquired. The PR workflow runs package suites.
- Post-merge `package-ready.py .`: run lead owns the check on develop and the READY_TO_TAG handoff.
- Release merge and tagging: merge remains with the run lead; this integrator creates or moves no tags.

## Findings

- Recorded QA found no blocking package-content findings.
- Advisory: the four added Unity folder metadata files contain 12 standard empty-field lines with trailing spaces (`userData`, `assetBundleName`, `assetBundleVariant`).
- Existing documentation follow-ups from task verification: `Documentation~/NETCODE.md:541` says CI does not diff Wire.cs, and `Documentation~/NETCODE.md:2125` says CI never executes PlayMode tests. Current CI has both the wire drift job and a filtered GameObject PlayMode step; these pre-existing statements are outside this release diff.

## Gate

Command: `factory-pipeline.py gate <plan>`.
Result: `Gate: READY_FOR_PR (deliver: pr)`, exit 0, independently confirmed before writing this report.
Blockers: none. Open notes: `ci-samples HUMAN_REQUIRED`, `release-ready FAIL`, `ci HUMAN_REQUIRED`, with the topic-branch readiness finding assigned to the run lead as described above.

Delivery commands, run in this integration checkout:

```text
git push -u origin chore/netcode/g10-gameobject-release
gh pr create --base develop --head chore/netcode/g10-gameobject-release --title "G10: Netcode release prep for the GameObject-first path (v0.58.0 READY_TO_TAG)" --body-file Documentation~/plans/g10-netcode-gameobject-release/report.md
gh pr checks <pr> --watch
```

The gate prints `--base origin/develop`; GitHub PR creation uses the remote branch name `develop`, as explicitly required by the dispatch ruling.

## PR

- URL: pending creation after the report commit and push.
- Title: G10: Netcode release prep for the GameObject-first path (v0.58.0 READY_TO_TAG).
- Base: `develop`. Head: `chore/netcode/g10-gameobject-release`.

## CI

Command: `gh pr checks <pr> --watch`.

| Check | State | Link |
|---|---|---|
| Release PR CI | pending PR creation | pending |

Final state: pending PR creation and CI.

## Cost

- Sessions: task lead records 9 worker sessions, all released; this is the fourth integrator session per dispatch. Full run-wide session count is not recorded here.
- Models: task lead reports implementation workers on claude-sonnet-5-5 medium/high and verification on codex gpt-6.1-sol xhigh; current integrator dispatch config is gpt-6.1-sol high.
- Tokens: not recorded.

VERDICT: NOT_RUN (delivery CI pending; recorded integration QA PASS)
