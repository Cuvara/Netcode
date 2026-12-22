# Quickstart

Smallest end-to-end client for `com.cuvara.netcode`: log in, get a gateway token, join a map, move with WASD, and see every other player as a primitive. Two clients on one local stack see each other in about five minutes.

Flow: Nakama device auth and the `gateway_token` RPC (plain HTTP, no Nakama SDK) -> gateway hop (TCP) -> game server join (KCP/UDP). Every player is a primitive created by `WorldViewBinder` / `GameObjectEntityView`. The local player is green and larger. A status line shows the profile source, endpoints, phase, user id, player count and other entity count.

## Prerequisites

- Unity 6000.6.
- `com.cuvara.netcode` with its dependencies: UniTask and Shared.GameLogic (`x-manualDependencies` in `package.json`). No VContainer and no `com.cuvara.dots` are needed.
- A local backend stack (the `rpg-mmo-server` docker compose stack in `backend/deploy`) reachable on loopback:

  | Service | Port | Protocol |
  |---|---|---|
  | Gateway | 8100 (compose default `GATEWAY_CONTAINER_PORT`) | TCP, no TLS |
  | Game server | published UDP port, default 9200; the gateway returns the address, the client never configures it | UDP, KCP only |
  | Nakama | 7350 | TCP, HTTP |

  `Profiles/LocalStack.asset` uses gateway port 8100. If your `backend/deploy/.env` sets `GATEWAY_CONTAINER_PORT`, edit the profile's gateway port to match. With no profile assigned the defaults are `127.0.0.1:8000`, so that warning case also needs the gateway port to match your stack. Details: `rpg-mmo-server/backend/docs/NETWORKING.md`.

## Run it

1. In Package Manager, select Cuvara Netcode, open Samples, and import **Quickstart**.
2. Open `Assets/Samples/Cuvara Netcode/<version>/Quickstart/Scenes/Quickstart.unity`.
3. Check that the `QuickstartClient` component has `Profile` set to `Profiles/LocalStack.asset` and `Map Id` set to `map_01`.
4. If the stack uses a transport key, set the environment variable `CUVARA_TRANSPORT_KEY` before you start Unity or the player.
5. Press Play. The status line moves through the phases and ends in-world with `Players: 1`. `Other entities` counts non-player entities such as mobs. The server's enemy spawner (`GAMESERVER_ENEMIES`, on by default) adds mobs, so `Other entities` can be above 0.

## Second client

Pick one:

- **Player build:** Open File > Build Profiles and add `Quickstart.unity` to the scene list. Then select Build And Run. Keep the Editor in Play mode.
- **Multiplayer Play Mode:** install `com.unity.multiplayer.playmode` and enable a virtual player. It runs the same scene in a second instance.

Both clients must show **`Players: 2`**. Ignore `Other entities`: mobs from the enemy spawner appear there. Move one with WASD or the arrow keys: the other client sees the primitive move. Input works with the old and the new Input System backends.

## Another stack

1. Duplicate `Profiles/LocalStack.asset` (Ctrl+D).
2. Edit the gateway host and port, TLS fields, Nakama scheme, host and port.
3. Assign the copy to `Profile` on `QuickstartClient`.

The profile never holds a secret. It holds only the **name** of the Nakama server key (`nakamaServerKeyRef`). The client resolves that name from the command line (`--NAME=value`) first, then from the environment. When the name is unresolved, the sample uses Nakama's public local-dev default `defaultkey`. Never put a key value, token or password in a profile asset.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| Yellow warning on screen | No profile assigned. The sample uses loopback defaults. Assign a profile to remove the warning. |
| Auth fails | Nakama is not reachable on the profile's host and port, or the server key does not match. Check `http://127.0.0.1:7350`, and set the key by name. |
| Gateway hop fails | Wrong gateway port (compose default 8100; the no-profile default is 8000) or TLS settings that do not match the gateway. |
| Stuck on connecting | The game server UDP port is blocked, or the sealed session does not match. Open the UDP port, and make `CUVARA_TRANSPORT_KEY` and the profile's sealed-session settings match the server. |
| `Players: 1` on both clients | The second client joined a different `Map Id`, or it did not finish joining. Check its status line. |
