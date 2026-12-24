# Publishing to OpenUPM

> **HUMAN GATE: openupm-submission.**
> Submitting a package to OpenUPM is an outward-facing, public action under a person's GitHub
> account. An agent never submits it. A person runs the steps below; an agent may only prepare
> this file and verify the preconditions.

OpenUPM does not host a copy of the package. Its build pipeline watches the GitHub repository for
git tags and mirrors each tag as a registry version. A package is listed by one YAML file,
`data/packages/com.cuvara.netcode.yml`, in the `openupm/openupm` repository.

## Package definition

Content of `data/packages/com.cuvara.netcode.yml`. Replace `<submitter-github-login>` with the
submitter's GitHub login and update `createdAt` to the submission time before submitting.

```yaml
name: com.cuvara.netcode
repoUrl: 'https://github.com/Cuvara/Netcode'
parentRepoUrl: null
licenseSpdxId: MIT
licenseName: MIT License
topics:
  - network
displayName: Cuvara Netcode
description: >-
  Client wire transport, codec, two-hop handshake (gateway to game server),
  snapshot resolution and world state management for the RPG MMO.
aliases: []
trackingMode: git
hunter: <submitter-github-login>
gitTagPrefix: v
gitTagIgnore: ''
minVersion: 0.53.0
image: null
readme: 'main:README.md'
createdAt: 1766400000000
```

Notes:

- `description` is the `package.json` description with the arrow written as "to", because the YAML
  file is plain ASCII in the OpenUPM repository.
- `createdAt` is a Unix time in milliseconds. The numeric example `1766400000000` must be updated
  by the submitter to the actual submission time when opening a pull request.
- `hunter` is a placeholder for the submitter's GitHub login; replace `<submitter-github-login>`.
- `topics` must come from OpenUPM's topic list. `network` is on it. Add `multiplayer` only if the
  list at https://openupm.com/packages/ still carries it when you submit.
- `readme: 'main:README.md'` points at the `main` branch. Change it to `develop:README.md` if the
  `main` README is behind the released tag.
- `minVersion: 0.53.0` skips every older tag. Tags before 0.53.0 are not meant to be installed.

## Submission steps

1. Check that the repository `https://github.com/Cuvara/Netcode` is public.
2. Check that the tag `v0.53.0` exists on the remote and that `package.json` sits at the repository
   root of that tag (`git show v0.53.0:package.json`). The tag version must equal the `version`
   field in `package.json`.
3. Check that `LICENSE` (MIT) is present at the repository root of the tag. Add it in a later
   release and raise `minVersion` to that release if `v0.53.0` has no `LICENSE`.
4. Submit the package. Use one of:
   - the form at https://openupm.com/packages/add/ (sign in with GitHub; paste the repository URL);
   - a pull request to https://github.com/openupm/openupm that adds
     `data/packages/com.cuvara.netcode.yml` with the content above.
5. Wait for the OpenUPM maintainers to approve the listing, then for the first build to finish.
   The package page at https://openupm.com/packages/com.cuvara.netcode/ shows the build status
   and the available versions.
6. Verify in a clean Unity project: add only the OpenUPM block from the README to
   `Packages/manifest.json` and confirm that `com.cuvara.netcode` 0.53.0 resolves with its
   dependencies and compiles (with `com.rpgmmo.shared-gamelogic` added as a git URL).
7. Record the approval in the release notes. Until then the README states that the OpenUPM route
   is not yet available.

## Known limits

- **Shared.GameLogic is not on OpenUPM.** `com.rpgmmo.shared-gamelogic` is a git subpath
  (`https://github.com/Cuvara/rpg-mmo-server.git?path=/backend/gameserver-dotnet/Shared.GameLogic#sgl-v0.12.0`)
  and a UPM package cannot declare it as a dependency. Every project, whether it installs from
  OpenUPM or from a git URL, must add it to its own manifest. `package.json` records the value
  under `x-manualDependencies`.
- **Dependencies come from OpenUPM too.** UniTask (`com.cysharp`) and
  `System.Runtime.CompilerServices.Unsafe` (`org.nuget`) resolve from the same registry, so the
  scopes in the README block are required, not optional. VContainer
  (`jp.hadashikick.vcontainer`) is needed only for the optional DI/Bootstrap assemblies.
- **Tag discipline.** OpenUPM builds every tag that matches `gitTagPrefix` and is at or above
  `minVersion`. A new release is a new `vX.Y.Z` tag whose `package.json` `version` matches.
