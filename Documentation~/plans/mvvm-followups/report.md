PENDING: local integration QA PASS and global gate READY_FOR_PR; PR CI will determine delivery outcome.

# Run report - mvvm-followups / netcode (integration)

Candidate SHA: 625a0ba185188789c0dc0e76753a0bd1338acf77 (`git rev-parse HEAD` in the QA tree: 625a0ba185188789c0dc0e76753a0bd1338acf77 - equal)
QA agent: codex (configured gpt-6.1-sol, high). Implementers: netcode-pacing-flake: claude (recorded fallback).
Tree: ${RPG_FACTORY_WORKSPACE}/wt/netcode-mvvm-followups

## Acceptance criteria
| Task | Criterion | State | Evidence |
|---|---|---|---|
| netcode-pacing-flake | Root cause named; the test is deterministic and still fails on a real pacing regression | PASS | CHANGELOG.md:18 and Tests/Editor/TransportReceivePacingTests.cs:201 name the likely Mono socket scheduling cause. The receive continuation previously exposed its frame scheduler through TaskScheduler.Current; Mono's QueueIOSelectorJob can inherit it and post an internal callback that reads no datagram. The extra counted frame does not represent an extra packet. HideScheduler prevents that scheduler inheritance in the test. A deterministic idle frame precedes receive registration, and only frames that read datagrams count toward the boundary. Independent repetitions: 50/50 iterations, 100/100 target-case executions, 150/150 complete pacing-fixture executions. In a temporary build copy, limiting the production drain to one datagram makes the True case fail Expected: 30 / But was: 2. |

## Checks
Command: `RPG_FACTORY_WORKSPACE=<workspace> python3 -B ${RPG_FACTORY_WORKSPACE}/wt/rpg-factory-mvvm-followups/scripts/run-checks.py --repo netcode --repo-path ${RPG_FACTORY_WORKSPACE}/wt/netcode-mvvm-followups --paths Tests/ Runtime/ CHANGELOG.md --tier fast`

| Tier | Module | Check | State | Evidence |
|---|---|---|---|---|
| fast | netcode.runtime | check-metas | PASS | exit 0 |
| external | netcode.runtime | ci-unity | HUMAN_REQUIRED | PR Unity job; pending delivery step |
| fast | netcode.samples | check-metas | PASS | exit 0; shared output |
| external | netcode.samples | ci-samples | HUMAN_REQUIRED | PR samples job; pending delivery step |
| fast | netcode.tests | check-metas | PASS | exit 0; shared output |
| fast | netcode.tests | headless-tests | PASS | total=888, executed=888, passed=888, failed=0 |
| external | netcode.tests | ci-unity | HUMAN_REQUIRED | PR Unity job; pending delivery step |
| fast | netcode.measurement | check-metas | PASS | exit 0; shared output |
| fast | netcode.measurement | headless-tests | PASS | total=888, executed=888, passed=888, failed=0; shared output |
| external | netcode.measurement | ci-unity | HUMAN_REQUIRED | PR Unity job; pending delivery step |
| fast | netcode.package | check-metas | PASS | exit 0; shared output |
| extended | netcode.package | release-ready | HUMAN_REQUIRED | Not required for this test-only change; no release |
| external | netcode.package | ci | HUMAN_REQUIRED | PR CI; pending delivery step |
| fast | runner | canonical-checkout-guard | PASS | Canonical checkout unchanged |

Summary: PASS 8, HUMAN_REQUIRED 6. A subsequent broad-scope status check confirms all seven recorded fast module checks remain PASS at the candidate SHA; the canonical guard passed in the execution above.

Direct command: `bash ${RPG_FACTORY_WORKSPACE}/wt/rpg-factory-mvvm-followups/scripts/checks/netcode-headless.sh --netcode ${RPG_FACTORY_WORKSPACE}/wt/netcode-mvvm-followups --keep`
Result: total=888 executed=888 passed=888 failed=0 error=0 timeout=0 aborted=0; skipped=0; exit 0. The earlier changed-file fast run also passed four rows, including headless 888/888.

Repeat command, in the temporary headless copy: 50 executions of `dotnet test --no-build -p:SglDir=<temporary pinned Shared.GameLogic> --filter FullyQualifiedName~TransportReceivePacingTests --logger trx;LogFileName=results.trx --results-directory <iteration-directory>`. Each execution contains both target cases and the direct drain case: 3 passed, 0 failed.

## Regressions
- The complete headless suite ran independently and through the fast-check runner: 888/888 passed per execution, with zero failed, error, timeout or aborted cases.
- Before-fix comparison: restored only the test source from a4fd7a2 in the temporary build copy, rebuilt, and ran the same 50 iterations. Baseline: 50 passed iterations, 0 failed; target 100/100 cases; complete fixture 150/150 cases. This does not reproduce the Mono-specific flake on CoreCLR and is not evidence that the Mono flake was absent.

Failing at base: none observed on CoreCLR.
Fixed: idle-frame accounting is directly demonstrated by the deterministic boundary mutation below.

## Edge and failure cases
- Injected idle frame: every candidate False case records one zero followed by thirty ones; 31 total frames, 30 datagram-reading frames.
- Real pacing regression: changed only the temporary copy's UdpDatagramDrain loop to `read < 1`. Fixture result: total=3, executed=3, passed=1, failed=2, exit 1. The True receive-loop case fails Expected: 30 / But was: 2, and the direct drain case fails Expected: 30 / But was: 1.
- Boundary regression: restored the drain and changed only the temporary copy's filtered frame count back to `perFrame.Count`. Fixture result: total=3, executed=3, passed=2, failed=1, exit 1. The False case deterministically fails Expected: 30 / But was: 31.
- Both mutations were restored in the temporary copy; the integration tree was never edited. The empty-socket nonblocking drain assertion and socket-close cleanup ran in the complete suite and repeated fixtures.

## NOT_RUN
- Unity Mono tests and complete Netcode PR CI await the authorized PR delivery step. No topic PR or topic CI run existed when checked. This report records local pre-PR QA; it does not claim CI green. No local Unity Editor was started and no unity-test resource was acquired.
- Release-ready is outside this test-only, no-release scope.

## Findings
- None blocking. The named root cause remains a source-backed Mono hypothesis; CoreCLR repetitions cannot prove the Mono scheduling path. The deterministic boundary mutation demonstrates the bad frame-count assumption without relying on that runtime race.

Cleanup: no tests/run-all.sh process was started. All subprocesses started for these checks exited before this verdict; no run-all slot names this checkout. The integration tree remains clean at the candidate SHA. Detailed iteration TRX files, mutation logs and counters are retained outside the product repository in the pipeline's report evidence directory.

## Resume validation (2026-12-27)
Candidate HEAD and clean tree reconfirmed at 625a0ba185188789c0dc0e76753a0bd1338acf77. Fast checks reran using the topic plugin scripts: PASS 8, HUMAN_REQUIRED 6; headless total=888 executed=888 passed=888 failed=0. The prior same-SHA repetition and mutation evidence is reused: 50/50 candidate iterations (100/100 target cases, 150/150 complete fixture cases), 50/50 baseline CoreCLR iterations, production-drain mutation 1 passed/2 failed and old-frame-count mutation 2 passed/1 failed. The prior persistent evidence JSON and TRX results remain available. No tests/run-all.sh process was started and no run-all slot names this checkout. PR CI is deferred to the authorized delivery step.

Local QA verdict: PASS

## Gate
Command: `python3 -B ${RPG_FACTORY_WORKSPACE}/wt/rpg-factory-mvvm-followups/scripts/factory-pipeline.py gate ${RPG_FACTORY_WORKSPACE}/wt/client-mvvm-followups/docs/plans/mvvm-followups/plan.json`

Result: `Gate: READY_FOR_PR (deliver: pr)`, exit 0, after explicit run lead clearance. Blockers: none. Netcode open notes: ci-unity, ci-samples and ci are HUMAN_REQUIRED pending PR CI; release-ready is STALE and outside this test-only no-release scope.

Delivery commands: `git push -u origin fix/ui/mvvm-followups`; `gh pr create --base develop --head fix/ui/mvvm-followups --title <plan title> --body-file Documentation~/plans/mvvm-followups/report.md`; `gh pr checks <pr> --watch`. These commands run from the integration checkout.

## PR
Delivery: PR. Base: develop. Head: fix/ui/mvvm-followups. Title: `fix(ui): mvvm-rollout follow-ups (last client presenters, frostbun leftovers, test flakes, pipeline and csc harness lows)`. PR URL and final CI results are recorded in the persistent pipeline delivery report after this report-only commit, keeping this checkout clean.

## CI
Pending PR creation. Final CI must run on the final report commit HEAD. No Unity Editor was started locally.

## Cost
- Resume sessions: 1 Codex integrator, no subagents.
- Model: gpt-6.1-sol, high.
- Prior same-SHA Codex QA evidence reused; upstream implementation fallback and task QA were recorded as Claude.
- Tokens: not recorded.

VERDICT: PENDING
