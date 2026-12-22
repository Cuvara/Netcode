PASS: PR pending, CI pending

# Run report - s9-social-mod / netcode (integration)

Candidate SHA: 0e80a6047f26c7624ced32005d98178f2b51f81d   (`git rev-parse HEAD` in the QA tree: 0e80a6047f26c7624ced32005d98178f2b51f81d - equal)
QA agent: claude (claude-opus-5-5; codex disabled by owner, same-family review)   Implementers: netcode-social-core: claude-sonnet-5-5, netcode-social-nakama: claude-sonnet-5-5
Tree: integration checkout of branch feat/social/s9-social-mod (Netcode)

## Acceptance criteria
Integration QA for netcode is recorded PASS at 0e80a60 (current HEAD) and was not rerun in this session.
| Task | Criterion | State | Evidence |
|---|---|---|---|
| netcode-social-core | Asmdef has no Nakama or SGL reference | PASS | recorded integration QA at 0e80a60 |
| netcode-social-core | Tests for rate limiter and filter seam green in the package test run | PASS | headless-tests PASS at 0e80a60 (headless 856/856) |
| netcode-social-nakama | Package compiles with and without the Nakama SDK | PASS without SDK; with SDK HUMAN_REQUIRED | no CI job installs com.heroiclabs.nakama-unity (client-package-toggle) |
| netcode-social-nakama | EditMode tests with a fake socket: matched event, cancel, rate limit before send | PASS headless; Unity EditMode on PR CI | assembly Cuvara.Netcode.Social.Nakama.Tests.Editor |
| netcode-social-nakama | Docs describe setup and the ADR-37 flow | PASS | recorded integration QA at 0e80a60 |

## Checks
`run-checks.py --repo netcode --status` at 0e80a60 (current tree):
| Tier | Check | State | Evidence |
|---|---|---|---|
| fast | netcode.runtime/check-metas | PASS | at 0e80a60 |
| fast | netcode.samples/check-metas | PASS | at 0e80a60 |
| fast | netcode.tests/check-metas | PASS | at 0e80a60 |
| fast | netcode.tests/headless-tests | PASS | at 0e80a60 |
| fast | netcode.measurement/check-metas | PASS | at 0e80a60 |
| fast | netcode.measurement/headless-tests | PASS | at 0e80a60 |
| fast | netcode.package/check-metas | PASS | at 0e80a60 |
Summary: PASS 7, HUMAN_REQUIRED 5, STALE 1 (extended tier). Local Unity batch unavailable (run-lead decision); Unity EditMode evidence comes from PR CI.

## Regressions
- Plan-wide gate inputs rerun in this session: server fast tier at rpg-mmo-server 09262498: 20 PASS (gateway go-test 1167 passed / 0 failed, nakama go-test 2509 / 0, dotnet-test 3924 passed / 0 failed / 186 skipped); uitoolkit fast tier at 777ae9e: check-metas PASS, samples PASS.

Failing at base: none observed in this run
Fixed: server.gateway/go-test (plan known_failing TestCoordinatedAssignmentSamePlayer/redis) passed in this run: 1167 passed, 0 failed

## Edge and failure cases
- see recorded integration QA at 0e80a60

## NOT_RUN
- Compile with com.heroiclabs.nakama-unity installed - HUMAN_REQUIRED (client-package-toggle)

## Findings
- none new. Follow-ups: ADR-37 decision 4 says guild_join while API.md and Go use guild_invite/guild_accept; IChatService.ChannelLeft carries no reason.

## Gate
Command: `factory-pipeline.py gate s9-social-mod.plan.json`   Result: READY (Gate: READY_FOR_PR, exit 0)
- Blockers: none
- Commands the gate printed: push feat/social/s9-social-mod, gh pr create --base develop, gh pr checks --watch

## PR
- URL: pending
- Title: S9 epic F: chat, friends and guilds, matchmaking, moderation on Nakama
- Base: develop   Head: feat/social/s9-social-mod

## CI
Command: `gh pr checks <pr> --watch`
Final state: pending

## Cost
- Sessions: integrator sessions 2 (QA, gate and delivery)
- Models: claude-opus-5-5
- Tokens: not recorded

VERDICT: PASS
