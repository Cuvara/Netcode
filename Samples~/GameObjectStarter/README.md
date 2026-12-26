# GameObject Starter

The smallest complete GameObject-first client for `com.cuvara.netcode`, with no Unity Entities. It logs in, joins a map and presents the replicated world with pooled prefabs:

- **Local prediction.** Your player moves the frame you press a key and is reconciled against the server.
- **Remote interpolation.** Other players and mobs move smoothly between snapshots.
- **Damage numbers.** Each damage or heal event floats a number over the entity that took it.
- **Projectiles.** Press F to fire. The shot is predicted at once, and the server's projectile entity takes over when it arrives.
- **Name plates.** Every player and mob has a name and a health bar.
- **Reconnect.** The client reconnects by itself, and the presenter resets the world for the new session.

Flow: Nakama device auth and the `gateway_token` RPC (plain HTTP, no Nakama SDK) -> gateway hop (TCP) -> game server join (KCP/UDP). Identity is the server entity id string everywhere. Nothing keys on a Unity object id.

## Prerequisites

- Unity 6000.6.
- `com.cuvara.netcode` with its dependencies: UniTask and Shared.GameLogic (`x-manualDependencies` in `package.json`). No VContainer, no `com.cuvara.dots` and no Entities packages are needed.
- A local backend stack (the `rpg-mmo-server` docker compose stack in `backend/deploy`) on loopback. The ports are the same as for the Quickstart sample: gateway TCP 8100, game server UDP (the gateway returns the address), Nakama HTTP 7350. Details: `rpg-mmo-server/backend/docs/NETWORKING.md`.

## Run it

1. In Package Manager, select Cuvara Netcode, open Samples, and import **GameObject Starter**.
2. Open `Assets/Samples/Cuvara Netcode/<version>/GameObject Starter/Scenes/GameObjectStarter.unity`.
3. Check the `GameObjectStarterClient` component. `Profile` must be `Profiles/LocalStack.asset`, `Prefab Library` must be `Prefabs/StarterPrefabLibrary.asset`, and `Map Id` must be `map_01`.
4. If the stack uses a transport key, set the environment variable `CUVARA_TRANSPORT_KEY` before you start Unity or the player.
5. Press Play. The status panel goes through the phases and ends at `Phase: In world`.

Controls: WASD or the arrow keys move. Space jumps. F fires along the last move direction. Keys come from IMGUI events, so the sample works with the legacy Input Manager, the Input System package or both.

For a second client, make a player build of the scene or use Multiplayer Play Mode, as in the Quickstart sample. Each client sees the other as an interpolated capsule with a name plate.

## What each part shows

| Feature | Where | Package API |
|---|---|---|
| Prefab per entity type | `Prefabs/StarterPrefabLibrary.asset` maps `player`, `mob`, `npc` and `projectile` to prefabs, plus the sample views `predicted_projectile`, `damage_number` and `nameplate`. | `NetworkPrefabLibrary`, `GameObjectViewPool` (prewarmed from the library) |
| Spawn, despawn and transforms | `StarterWorldView` forwards to the package's entity views and to the overlay provider. | `NetworkEntityViews`, `GameObjectTransformSink`, `NetworkEntityRegistry` |
| Local prediction, remote interpolation | `GameObjectStarterClient.BuildPresentation` | `WorldViewBinder` with a `LocalMovePredictor`, driven by `NetworkWorldPresenter` |
| Input | `StarterInput`, `StarterProjectileComposer` | `NetworkInputSender`, `IGameplayInput`, `IInputComposer` |
| Damage numbers | `GameObjectStarterClient.OnEntityGameEvent`, `StarterDamageNumber` | `NetworkGameEventRouter`, `GameEventRouter`, `NetworkEntity.GameEventReceived` |
| Hit flash, local tint | `StarterEntity` (a `NetworkEntity` subclass on the player and mob prefabs) | `NetworkEntity.OnSpawned`, `NetworkEntity.OnGameEvent` |
| Predicted projectiles | `GameObjectStarterClient.OnSessionBegan` and `LateUpdate` | `ProjectilePredictor`, `PredictedProjectileViews` |
| Server projectiles | `GameObjectStarterClient.ExtrapolateProjectiles` | `ExtrapolatedProjectileView` (on `Prefabs/Projectile.prefab`) |
| Name plates | `StarterNameplate` | `OverlayAnchorDriver`, `OverlayAnchorProvider`, `CameraWorldToScreen` |
| Camera | Main Camera in the scene | `CameraFollowRig` |
| Reconnect | `StarterAuth` (an `IAuthProvider`), the status panel's `Reconnect:` line | `NetworkClient.ReconnectProgress`, `Reconnected`, `ReconnectFailed`; `WorldPresenter.SessionBegan` |

The prefabs hold no mesh or material. `StarterPrimitiveVisual` builds a coloured primitive when a view first wakes, and a pooled view keeps it. Replace it with your own model.

## Projectiles

F sends ability id 4 with an aim point and a `spawn_seq`. Id 4 is the placeholder "Fire Bolt" in `rpg-mmo-server/backend/content/abilities.json` (speed 20, radius 0.3, range 25). The projectile fields on `GameObjectStarterClient` must match the server's content. A cast the server refuses, for example because of the cooldown, gets no projectile entity. Its prediction ends as `unconfirmed` after one second.

The server's projectile entity stays registered with the transform sink for position and facing. After the binder's interpolated write, the client calls `ExtrapolatedProjectileView.Apply(sink, id, position, velocity, ageSeconds)` with the replicated position and velocity. The helper passes the extrapolated wire position to that same sink, which owns the final transform write. The projectile prefab's visual child has a -1 height offset to cancel the sink's default pivot height of 1 and align with the predicted shot at handover.

## Reconnect

The client is built with an `IAuthProvider`, so it reconnects by itself when the game-server connection drops. A client without one never reconnects automatically. To see a reconnect against the local stack:

1. Get the client in world.
2. Run `docker compose pause gameserver-dotnet` in `backend/deploy`, wait about 10 seconds, then run `docker compose unpause gameserver-dotnet`.
3. Watch the status panel. `Phase` changes to `Reconnecting`, the `Reconnect:` line shows each retry round, and then `Phase: In world` comes back. `sessions begun` goes up by one, because the presenter reset the world and every view respawned from the next snapshot.

For a reconnect you can trigger from a button, and for the reconnect policy in detail, see the **Reconnect Policy Demo** sample.

## Limitations

- This sample needs a running backend. It is not run in CI. The CI `samples` job compiles it with every other listed sample.
- The status panel, name plates and damage numbers use IMGUI to keep the sample small. A real game draws them with UI Toolkit or a canvas.
- The device id is new on every run, so each run is a new user.
- The projectile predictor uses a flat map (`MapGeometry.Flat(MapBounds.Default)`). A predicted shot can fly through a wall that the server's map has. The server's entity takes over when it arrives. A real game passes the map geometry the server loaded to `ProjectilePredictor.SetMapGeometry` and `LocalMovePredictor.SetMapGeometry`.
- The profile never holds a secret. It holds only the **name** of the Nakama server key (`nakamaServerKeyRef`). The client resolves that name from the command line (`--NAME=value`) first, then from the environment. When the name is unresolved, the sample uses Nakama's public local-dev default `defaultkey`.
