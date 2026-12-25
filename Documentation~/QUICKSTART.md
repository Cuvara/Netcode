# Start your game

Go from an empty Unity 6000.6 project to a game client running against a hosted stack in under one hour. You install the Cuvara packages, import the Quickstart sample, let the Cuvara Hosting window write a Connection Profile, and press Play in two instances.

> **Release status.** This guide names `com.cuvara.netcode` **v0.57.1**, `com.cuvara.hosting` **v0.1.0** and Shared.GameLogic **sgl-v0.12.0**. All three tags exist and the Git URLs below resolve. The [agent run](#timed-run) used the earlier pins `com.cuvara.netcode` v0.55.0 and Shared.GameLogic sgl-v0.7.0.

## What you get

- A Unity project with `com.cuvara.netcode`, Shared.GameLogic and `com.cuvara.hosting` installed.
- The Quickstart sample: Nakama device auth, the gateway hop (TCP) and a game server join (KCP/UDP). Every player is a primitive.
- A Connection Profile asset written by the Hosting window from your stack. It holds no secret.
- Two instances in the same world that see each other move.
- Optional: connect a repository, start a build, create a release and roll it back from the window.

## Prerequisites

- Unity Hub with Unity **6000.6** installed.
- `git` on your `PATH`. Unity Package Manager needs it for Git URLs.
- A Cuvara hosting account with an **API token** and a **provisioned stack**. Your platform administrator provides both.
- Outbound access to the gateway (TCP), Nakama (HTTP) and the game server (UDP). See [Troubleshooting](#troubleshooting).

## Time budget

| Step | Task | Minutes |
|---|---|---|
| 1 | Create an empty Unity 6000.6 project | 3 |
| 2 | Add the OpenUPM scoped registry | 3 |
| 3 | Add the packages by Git URL | 8 |
| 4 | Import the Quickstart sample | 3 |
| 5 | Connect the Hosting window and write the profile | 8 |
| 6 | Run the Quickstart scene | 7 |
| 7 | Start a second instance | 8 |
| 8 | Optional: repository, build, release, rollback | 10 |
| | **Total** | **50** |

Without the optional step 8 the total is 40 minutes. Package import and script compilation take most of the time in steps 3 and 4.

## 1. Create an empty Unity 6000.6 project (~3 min)

1. Open Unity Hub and select **New project**.
2. Pick Unity **6000.6** and the **3D (URP)** or **3D (Built-in Render Pipeline)** template.
3. Name the project and select **Create project**.

## 2. Add the OpenUPM scoped registry (~3 min)

UniTask lives on OpenUPM, not on Unity's registry. Add the registry to the project manifest.

1. Close any open Package Manager window.
2. Open `Packages/manifest.json` in a text editor.
3. Add this block at the top level, next to `dependencies`:

   ```json
   "scopedRegistries": [
     { "name": "OpenUPM", "url": "https://package.openupm.com",
       "scopes": ["com.cysharp", "jp.hadashikick", "org.nuget"] }
   ]
   ```

4. Save the file and return to Unity. Wait until the import finishes.

## 3. Add the packages by Git URL (~8 min)

Unity Package Manager does not resolve Git dependencies of a package. Install the packages **in this order**.

1. Open **Window > Package Management > Package Manager**.
2. Select **+ > Install package from git URL**. Install each URL below, one at a time. Wait for the compile to finish before the next one.

   After you install `com.cuvara.netcode` (item 1) and before you install Shared.GameLogic (item 2), the Console shows compile errors such as `error CS0246: The type or namespace name 'Shared' could not be found`. This is expected: `com.cuvara.netcode` needs Shared.GameLogic. The errors go away when item 2 finishes compiling. Do not continue to item 3 while errors remain.

   1. `com.cuvara.netcode` v0.57.1:

      ```text
      https://github.com/Cuvara/Netcode.git#v0.57.1
      ```

   2. Shared.GameLogic (the manual dependency of `com.cuvara.netcode`):

      ```text
      https://github.com/Cuvara/rpg-mmo-server.git?path=/backend/gameserver-dotnet/Shared.GameLogic#sgl-v0.12.0
      ```

   3. `com.cuvara.hosting` v0.1.0:

      ```text
      https://github.com/Cuvara/com.cuvara.hosting.git#v0.1.0
      ```

You can add the same packages as lines in `Packages/manifest.json` instead:

```json
"com.cuvara.netcode": "https://github.com/Cuvara/Netcode.git#v0.57.1",
"com.rpgmmo.shared-gamelogic": "https://github.com/Cuvara/rpg-mmo-server.git?path=/backend/gameserver-dotnet/Shared.GameLogic#sgl-v0.12.0",
"com.cuvara.hosting": "https://github.com/Cuvara/com.cuvara.hosting.git#v0.1.0"
```

The Shared.GameLogic tag is the one recorded in the `x-manualDependencies` entry of the Netcode `package.json` for your Netcode version. If it differs from the one above, use the one in `package.json`.

The Hosting Editor tools need `com.cuvara.netcode` 0.55.0 or later. With an older Netcode the `Cuvara.Hosting.Editor` assembly is compiled out and the window does not appear.

## 4. Import the Quickstart sample (~3 min)

1. In Package Manager, select **Cuvara Netcode** in the **Packages: In Project** list.
2. Open the **Samples** tab.
3. Select **Import** next to **Quickstart**.

The sample lands in `Assets/Samples/Cuvara Netcode/<version>/Quickstart/`. Its own notes are in [Samples~/Quickstart/README.md](../Samples~/Quickstart/README.md).

## 5. Connect the Hosting window and write the profile (~8 min)

1. Check that **Edit > Project Settings > Editor > Asset Serialization > Mode** is **Force Text**. A new project uses it by default. If your project uses another mode, set **Force Text**: the profile writer refuses any other mode.
2. Open **Window > Cuvara > Hosting**.
3. In **API token**, paste `<your-api-token>` and select **Save**.
   - The token goes to the OS keychain (Windows Credential Manager, macOS Keychain, Linux libsecret). If no keychain is available, it goes to `EditorPrefs`.
   - The token is never stored in the project. The window shows only `Token set` and the last four characters. Never commit a token.
4. Pick your **Tenant**.
5. Pick your **Stack**. Select **Refresh** and check that the status and health are healthy. If they are not, ask your platform administrator before you continue.
6. In **Write Connection Profile**, enter an asset path under `Assets/`, for example `Assets/Quickstart/HostedStack.asset`.
7. In **Nakama key ref**, enter the **name** of the variable that will hold your Nakama server key. This guide uses `CUVARA_NAKAMA_SERVER_KEY`. Enter a name, never the key value. If you leave the field empty, the profile keeps an empty reference and the sample falls back to the public `defaultkey`, which a hosted stack rejects.
8. Select **Write**.

The profile holds only non-secret fields: gateway host and port, the TLS flag, the Nakama endpoint and the **name** of the Nakama server key (`nakamaServerKeyRef`). The window refuses the write if a secret appears.

The window does not set the TLS pinned certificate or the TLS target host. If your gateway uses TLS with a pinned certificate, set those two fields in the asset yourself: paste the **public** certificate (`tls.crt`, PEM) into `gatewayTlsPinnedCertificatePem`, and set `gatewayTlsTargetHost` to a host name or address that the certificate lists. A self-signed gateway certificate works this way (checked in the agent run). See the TLS pin mismatch row in [Troubleshooting](#troubleshooting).

The **Advanced** section overrides the platform base URL (`EditorPrefs` key `Cuvara.Hosting.BaseUrl`). Leave it empty for the real platform.

## 6. Run the Quickstart scene (~7 min)

1. Open `Assets/Samples/Cuvara Netcode/<version>/Quickstart/Scenes/Quickstart.unity`.
2. Select the object with the `QuickstartClient` component. Drag your new `HostedStack.asset` into its **Profile** field. Keep **Map Id** at `map_01`, or use the map your stack serves.
3. Provide the Nakama server key under the name you entered in **Nakama key ref** (`CUVARA_NAKAMA_SERVER_KEY` in this guide). The client reads the value of that name at run time. Use one of these:
   - **Environment variable.** Set the variable, then start the Editor from the same shell. If the Editor is already open, close it first. Replace `<your-server-key>` with the key your platform administrator gives you.

     PowerShell (Windows):

     ```powershell
     $env:CUVARA_NAKAMA_SERVER_KEY = '<your-server-key>'
     & 'C:\Program Files\Unity\Hub\Editor\6000.6.<patch>f1\Editor\Unity.exe' -projectPath 'C:\path\to\YourProject'
     ```

     cmd (Windows):

     ```bat
     set CUVARA_NAKAMA_SERVER_KEY=<your-server-key>
     "C:\Program Files\Unity\Hub\Editor\6000.6.<patch>f1\Editor\Unity.exe" -projectPath "C:\path\to\YourProject"
     ```

     macOS and Linux (bash or zsh):

     ```bash
     export CUVARA_NAKAMA_SERVER_KEY='<your-server-key>'
     /path/to/Unity -projectPath /path/to/YourProject
     ```

     Start the Editor with its executable, as shown. A Unity Hub that is already running does not pick up a variable you set in a shell. Restart the Editor after you change a variable.
   - **Command line.** Start the Editor or the player with `--CUVARA_NAKAMA_SERVER_KEY=<your-server-key>`. For the Editor, add it after `-projectPath`.

   The command line wins over the environment. Never write the key value into the profile or into any asset.
4. If the stack uses a transport key, set `CUVARA_TRANSPORT_KEY` as an **environment variable** before you start Unity. The sample reads it only from the environment. A command-line argument does not work for it. Your platform administrator tells you when this applies.
5. Check the scheme of your Nakama endpoint: it is the `nakamaScheme` field of the profile asset. The `Nakama:` line of the status line also shows it after you press **Play**.
   - **`https://`**: no Unity setting is needed. The certificate must be one that Unity trusts, for example one from a public certificate authority. The Quickstart sample does not pin the Nakama certificate, so a self-signed Nakama certificate fails with `SSL CA certificate error`. Ask your platform administrator for an endpoint with a trusted certificate. The E2ECertification sample shows a pinned-certificate handler for Nakama `https://` (`SamplePinnedCertificateHandler`); the Quickstart sample does not use it.
   - **`http://`** (a dev or scratch stack): Unity 6000.6 blocks plain HTTP by default, and the status line shows `Phase: Error: Insecure connection not allowed`. Set **Edit > Project Settings > Player > Other Settings > Configuration > Allow downloads over HTTP** to **Always allowed**, then press **Play** again. In code the setting is `PlayerSettings.insecureHttpOption`. Rebuild a player after you change the setting. Use plain HTTP only on a throwaway or private stack.
6. Press **Play**. The status line moves through `Authenticating` and `Connecting` and ends in-world with `Players: 1`. `Other entities` counts mobs and can be above 0 (the agent run saw more than 100).

## 7. Start a second instance (~8 min)

Pick one:

- **Player build.** Open **File > Build Profiles**, add `Quickstart.unity` to the scene list, and select **Build And Run**. Keep the Editor in Play mode. A player that **Build And Run** starts inherits the environment of the Editor, so it sees the variables you set in step 6. To start the player yourself, set `CUVARA_NAKAMA_SERVER_KEY` in the shell that starts it, or pass `--CUVARA_NAKAMA_SERVER_KEY=<your-server-key>`, for example `Quickstart.exe --CUVARA_NAKAMA_SERVER_KEY=<your-server-key>` (checked with a Windows player and no variable set). `CUVARA_TRANSPORT_KEY`, if the stack needs it, works only as an environment variable.
- **Multiplayer Play Mode.** Install `com.unity.multiplayer.playmode` and enable a virtual player. It runs the same scene in a second instance.

Both instances must show **`Players: 2`**. Move one with WASD or the arrow keys. The other instance sees the primitive move. You now run a game against a hosted stack.

## 8. Optional: repository, build, release, rollback (~10 min)

Use the Hosting window to deploy your own game logic. Each action needs a successful earlier one.

1. **Repository.** Enter the repository full name (`owner/name`) and the GitHub App installation id, then connect. **Disconnect** asks for confirmation.
2. **Build.** Start a build from a commit SHA or a ref. Watch it in the build list. A running build can be cancelled.
3. **Release.** Create a release from a **successful** build. The stack runs the new release when it is applied.
4. **Rollback.** Select a previous release and roll back. A confirm dialog names the target release. Check the target before you confirm.
5. Select **Refresh** in **Stack** and check the deployed game logic.

## Troubleshooting

For ports, keys and more troubleshooting, see [NETWORKING.md](https://github.com/Cuvara/rpg-mmo-server/blob/develop/backend/docs/NETWORKING.md). That repository may be private.

| Symptom | Likely cause | Fix |
|---|---|---|
| Stuck on `Connecting` after the gateway hop | **UDP blocked.** Game traffic is KCP/UDP only. There is no TCP fallback. A firewall, VPN or network blocks outbound UDP to the game server port. | Open outbound UDP to the game server port. Try another network, for example without a VPN. Ask your platform administrator for the port. |
| Gateway hop fails with a TLS handshake error | **TLS pin mismatch.** `gatewayTlsPinnedCertificatePem` in the profile does not match the gateway certificate, or `gatewayTlsTargetHost` is wrong. The Hosting window does not write either field, and it keeps the values already in an existing asset. Writing the profile again does not refresh them. | Select the profile asset. In the Inspector, set `gatewayTlsPinnedCertificatePem` to the **public** gateway certificate (PEM) your administrator provides, for example after a certificate rotation. Set `gatewayTlsTargetHost` to the host name in that certificate. Never paste a private key. |
| `Phase: Error: Insecure connection not allowed` | The Nakama endpoint is `http://` and Unity 6000.6 blocks plain HTTP by default. | Use an `https://` endpoint, or set **Allow downloads over HTTP** to **Always allowed** on a throwaway stack. See step 6, item 5. |
| `Phase: Error: SSL CA certificate error` | The Nakama endpoint is `https://` with a certificate that Unity does not trust, for example a self-signed one. The Quickstart sample pins the gateway certificate only, not the Nakama certificate. | Use a Nakama certificate from a public certificate authority, or use `http://` on a throwaway stack (see the row above). The E2ECertification sample shows a pinned-certificate handler for Nakama `https://`; the Quickstart sample does not support it. |
| Nakama auth returns 401, or the sample falls back to `defaultkey` | **Wrong server key reference.** `nakamaServerKeyRef` is empty (the **Nakama key ref** field was empty when you wrote the profile), or it names a variable that is not set, or the value is wrong. | In the Hosting window, enter `CUVARA_NAKAMA_SERVER_KEY` in **Nakama key ref** and write the profile again, or set `nakamaServerKeyRef` in the asset Inspector. Then set the variable of that exact name, or pass `--CUVARA_NAKAMA_SERVER_KEY=<value>`. Restart Unity after you set an environment variable. The status line shows `Nakama key: resolved from '<name>'` when it works. |
| **Window > Cuvara > Hosting** is missing | `com.cuvara.netcode` is older than 0.55.0, so the `Cuvara.Hosting.Editor` assembly is compiled out. Or packages were installed in the wrong order. | Install `com.cuvara.netcode` v0.55.0 or later, then reinstall `com.cuvara.hosting`. Follow the order in step 3. |
| Write Connection Profile is refused | Asset Serialization Mode is not **Force Text**, or a secret was found in the asset. | Set the mode to **Force Text**. Check that no token is in the fields you entered. |
| Hosting window shows 401 | The API token is missing, expired or wrong. | Paste a valid token in **API token** and select **Save**. |
| Yellow warning on screen | No profile is assigned to `QuickstartClient`. | Assign the profile. |
| `Players: 1` on both instances | The second instance joined a different **Map Id**, or it did not finish joining. | Use the same **Map Id** in both. Check the status line of the second instance. |

More sample-specific problems are in [Samples~/Quickstart/README.md](../Samples~/Quickstart/README.md). The profile fields are described in the Connection profile section of [NETCODE.md](NETCODE.md). The package overview is in the [README](../README.md).

## Timed run

**Status: partly done. The human gate is still open.** An agent ran steps 1 to 7 on 2026-12-25 (local time, UTC+7) against a scratch project and a scratch test stack. This is not the gate run. The gate needs a person who is new to the project, using only this guide, with a provisioned stack. The guide passes when the total is under 60 minutes.

Agent run (scratch project and scratch stack, both deleted after the run; the live run was 22:51Z to 22:59Z):

- Date: 2026-12-25 local time (2026-12-24 in UTC). Steps 1 to 5 were run twice, offline first and again in the live run. The times below are from the live run for steps 6 and 7 and from the offline run for steps 1 to 5.
- Tester: agent (not new to the project). The agent emulated the Editor UI steps in batch mode, so the times are not human times.
- Unity version: 6000.6.7f1
- Package pins used: `com.cuvara.netcode` v0.55.0 and Shared.GameLogic sgl-v0.7.0 (the guide now names v0.57.1 and sgl-v0.12.0).
- Operating system: Windows 11
- Emulation: step 1 used `Unity -createProject` (no template). Steps 2 and 3 edited `Packages/manifest.json` and ran the Editor once. Step 4 copied `Samples~/Quickstart` from the package cache to `Assets/Samples/Cuvara Netcode/0.55.0/Quickstart/`. Step 5 wrote the profile asset by hand (gateway TLS on with the pinned certificate and target host, Nakama key ref `CUVARA_NAKAMA_SERVER_KEY`), because no Hosting stack was provisioned. The Hosting window was not opened. Step 6 ran Play mode in `-batchmode -nographics` with the Editor started from a shell that held `CUVARA_NAKAMA_SERVER_KEY`. A throwaway observer script in the scratch project (not in the package) logged the status lines and the player positions once per second, because the status line is drawn with `OnGUI`. Step 7 ran a Windows Mono player build, started with `-batchmode -nographics --CUVARA_NAKAMA_SERVER_KEY=<key>` and no variable, while the Editor stayed in Play mode. The observer drove the movement of the player for 5 seconds (held key `D`).
- Stack: a scratch test stack on a Linux VM, started with `stack.sh --scratch` from a private copy of `backend/deploy` with generated throwaway keys (Nakama server key, JWT and join secrets) and a self-signed certificate (`tls/make-self-signed.sh`) on the gateway. The Nakama hop was plain HTTP for the main run. The KCP transport key was empty and the sealed session off. The stack was torn down after the run. No host name, key or token is written in this guide.
- Result: both instances connected. The Editor reached `Phase: In world` with `Players: 1` 8 seconds after the Editor started (2 seconds after Play). The player reached `In world` 2 seconds after it started, and both instances showed `Players: 2` (the Editor at 22:56:36Z, the player at the same second). The player moved about 25 units along `x` and the Editor saw the other primitive move (`x` 0.3 to 25.2). When the player quit, the Editor showed `Players: 1` again. Console: 0 compile errors, 0 `[Quickstart]` errors in the successful runs, and one Unity Editor `ArgumentOutOfRangeException` in `UnityEditor.Search.SearchDatabase` at startup, which is not from the package.
- Also checked: with the Nakama hop on `https://` and a self-signed certificate, the Editor ended in `Phase: Error: SSL CA certificate error` (the sample pins only the gateway certificate). With the scratch key, Nakama answered 200. With `defaultkey` it answered 401, as the troubleshooting table says.
- Not run: step 8 (the Hosting API token needs the account owner). The Hosting window (steps 3 and 5 UI), `CUVARA_TRANSPORT_KEY` (the scratch stack ran without a transport key and without sealed sessions), Multiplayer Play Mode, and a Nakama server with a trusted `https://` certificate.

| Step | Planned (min) | Agent run (min) | Human run (min) |
|---|---|---|---|
| 1 Create an empty Unity 6000.6 project | 3 | 0.5 | |
| 2 Add the OpenUPM scoped registry | 3 | 0.2 | |
| 3 Add the packages by Git URL | 8 | 0.9 (three installs) | |
| 4 Import the Quickstart sample | 3 | 0.2 | |
| 5 Connect the Hosting window and write the profile | 8 | 0.1 (profile by hand, no window) | |
| 6 Run the Quickstart scene | 7 | 2.1 (first Play to `In world`; 1.4 of it was the first Play, which ended in the HTTP error) | |
| 7 Start a second instance | 8 | 0.8 (player build 0.6, start to `Players: 2` under 0.1) | |
| 8 Optional: repository, build, release, rollback | 10 | NOT_RUN | |
| **Total** | **50** | **4.8** (sum of steps 1 to 7; the live run of steps 6 and 7 took 8 minutes of wall-clock time, 22:51Z to 22:59Z) | |

Blockers found by the agent run:

- Steps 1 to 5: none.
- Step 6: the first Play ended in `Phase: Error: Insecure connection not allowed`, because the scratch stack's Nakama endpoint was `http://` and Unity 6000.6 blocks plain HTTP by default. The guide did not mention it. After **Allow downloads over HTTP** was set to **Always allowed**, the run connected.
- Step 6 with a self-signed Nakama certificate: `SSL CA certificate error`. The guide now says that the Nakama certificate must be trusted by Unity, and that the Quickstart sample does not pin it. The E2ECertification sample shows a pinned-certificate handler for Nakama `https://`, but the Quickstart sample does not use it. A stack with a self-signed Nakama certificate needs a trusted certificate or that handler added to the sample code. The guide does not fix this.

Doc fixes from the agent run:

- The release status note said the tags were pending. The tags it named now resolve, and the guide names the current ones: Netcode v0.57.1, Hosting v0.1.0 and sgl-v0.12.0.
- Step 3 now says that compile errors after the first install are expected until Shared.GameLogic is installed. In the run, the first install gave 267 error lines (89 distinct), all `CS0246` for the missing `Shared` types. They were gone after item 2.
- Step 5 now says that a new project is already in **Force Text** mode, and says how to fill the two TLS fields by hand (public certificate, target host that the certificate lists).
- Step 6 has a new item about the Nakama scheme: the **Allow downloads over HTTP** setting for `http://`, and the trusted certificate for `https://`. The Troubleshooting table has a row for each of the two errors.
- Step 7 now shows the command-line form for a player (`Quickstart.exe --CUVARA_NAKAMA_SERVER_KEY=<your-server-key>`).

Human gate checklist (open):

- [ ] Date: ________
- [ ] Tester (new to the project): ________
- [ ] Unity version: ________
- [ ] Operating system: ________
- [ ] Stack and account were ready before the timer started
- [ ] Both instances showed `Players: 2`
- [ ] Pass: total under 60 minutes (yes / no): ________
- [ ] Blockers found: ________
- [ ] Doc fixes filed: ________
