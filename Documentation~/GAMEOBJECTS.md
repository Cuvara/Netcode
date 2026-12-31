# GameObjects: the supported non-DOTS path

> **Status: shipped.** The APIs in this guide ship in `com.cuvara.netcode` v0.58.0 (see `[0.58.0]` in
> [`CHANGELOG.md`](../CHANGELOG.md)). The test status is in
> [Limitations and support status](#limitations-and-support-status).

Use this guide to present the replicated world with plain GameObjects and no Unity Entities. The
guide names the real types. The sample [GameObject Starter](../Samples~/GameObjectStarter/README.md)
is a complete working client that uses all of them.

## Choose GameObject or DOTS

DOTS stays the recommended path. The GameObject path is supported, simpler to adopt and fits
projects that do not use Entities. DOTS is recommended for projects that already use Entities and for
large-world designs, with a view library in `com.cuvara.dots`. It is not recommended because of a
measured entity cap.

**Measured entity cap (task G14).** Result: no cap found on PC up to 1600 entities for either path.
The Android cap is not measured yet.

- **What was measured.** A PC Windows player (Mono development build) drew N remote entities. The
  metric is the P95 main-thread CPU frame time. The budget is 16.67 ms (60 fps). Both paths stayed
  within the budget at every tested count, up to 1600, the largest tested count.
- **GameObject path.** P95 is 1.10 to 1.15 ms at 800 entities (runs
  `g14-pc-gameobject-20261231-4` to `-6`) and 1.81 to 1.84 ms at 1600 entities (runs
  `g14-pc-gameobject-20261231-1x` to `-3x`).
- **DOTS path.** P95 is 2.82 to 2.96 ms at 800 entities (runs `g14-pc-dots-20261231-4` to `-6`) and
  5.09 to 5.17 ms at 1600 entities (runs `g14-pc-dots-20261231-1x` to `-3x`).
- **Upper bound.** The harness measures presentation only (entity views and the root scope). A real
  client does more work per frame. Read these numbers as a floor for your frame cost, not as a
  promise for your game.
- **Above 1600.** Nothing was tested. This guide claims no count above 1600.
- **Android.** NOT_RUN. The phone was not attached. The device run is pending. This guide publishes
  no Android number.
- **DOTS was slower in this harness.** The DOTS presentation path cost more per entity than the
  GameObject path (about 2.6 times at 800 and 2.8 times at 1600). The cause is not profiled. A
  profiler capture is a follow-up.
- **Source.** Record `docs/measurements/G14-ENTITY-CAP.md` in the `Cuvara/IndieRPGMMOAdventure`
  repository, commit `a0ba405`.

Do not plan a world size from these numbers alone. Measure your own scene on your target device.

The identity rules that keep both paths safe (no Unity object id as entity identity) are checked in
the [identity audit](evidence/IDENTITY-AUDIT.md).

| Question | GameObject path | DOTS path |
|---|---|---|
| Support status | Supported | Recommended |
| Adoption cost | Lower. Prefabs, MonoBehaviours and plain C# | Higher. Entities, systems and a view library in `com.cuvara.dots` |
| Entity cap | None found on PC up to 1600 entities. Android not measured yet | None found on PC up to 1600 entities. Android not measured yet |
| Needs Unity Entities | No | Yes |
| Needs `com.cuvara.dots` | No | Yes |
| Where the adapter lives | `Cuvara.Netcode.GameObjects` in this package | `com.cuvara.dots` |
| Tested in package CI | Yes: EditMode and filtered PlayMode tests, PR 236 run 51912487823. See [support status](#limitations-and-support-status) | See [SUPPORT-POLICY.md](SUPPORT-POLICY.md) |
| Game code when you switch | Does not change. Both adapters sit on the same core | Does not change |

Choose the GameObject path when you want the simplest route to a connected, predicted and
interpolated world. Choose DOTS when your project already uses Entities or you design for a large
world. Start on the GameObject path and move later if you must: the core is
shared, so the move changes the adapter and not your game code.

## Architecture

One plain-C# presentation core in `Cuvara.Netcode.Runtime` (namespace
`Cuvara.Netcode.Presentation`, folder `Runtime/Presentation/`) owns what both paths need: state and
pose delivery, prefab resolution contracts, session reset, input egress and entity events. It
builds on the existing `WorldViewBinder`, `LocalMovePredictor` and interpolation classes and does
not rewrite them. The GameObject adapter and the DOTS adapter are two thin layers over it, so game
code does not change when you switch adapters. The reasoning is in
[the presentation contract decision record](decisions/0001-presentation-contract.md).

The core types you meet most:

| Type | Job |
|---|---|
| `WorldPresenter` | The frame driver. One `Frame(deltaSeconds)` runs the session gate, the input send and the binder feed in a fixed order |
| `IPresentationSession` | The session seam the presenter reads: `InWorld`, `Session`, `World`, `UserId`, `ServerProtocolVersion`, `TickRate`, `RoundTripMs`, `SendInput` and `Reconnected` |
| `InputEgress` | Samples input, paces sends, builds the `InputMessage` and records it on the predictor |
| `ITransformSink` | The one write path for a networked transform |
| `SessionBoundary`, `SessionResetGate<TSession>` | Decide when a new session object has begun, once per object |

The GameObject adapter in `Cuvara.Netcode.GameObjects` adds the Unity side:

| Area | Types |
|---|---|
| Presenter | `NetworkWorldPresenter`, `NetworkInputSender`, `NetworkClientPresentationSession`, `GameObjectTransformSink` |
| Views and pooling | `NetworkPrefabLibrary`, `IViewPrefabResolver`, `ViewPrefabKey`, `GameObjectViewPool`, `NetworkEntityViews`, `NetworkEntity`, `NetworkEntityRegistry` |
| Events and animation | `GameEventRouter`, `NetworkGameEventRouter`, `GameEventRole`, `NetworkAnimatorBridge` |
| Projectiles | `PredictedProjectileViews`, `ExtrapolatedProjectileView`, `ProjectileSpace` |
| Overlay and HUD | `OverlayAnchorDriver`, `CameraFollowRig`, `CameraFollow`, `CameraWorldToScreen`, `HudViewModelDriver` |

## Identity and transforms

An entity is identified only by its server entity id (the `ResolvedEntity.Id` string), never by
`GetInstanceID()`, `GetHashCode()` or a cast of Unity's `EntityId`. Every presentation dictionary is
keyed by a wire value (the entity id, the `spawn_seq` or a `ViewPrefabKey`), and none is keyed by a
Unity object.

This matters most with pooling. The pool reuses one GameObject for a different entity after a
despawn, so an object reference says nothing about which entity an event meant. Look an entity up
by id in `NetworkEntityRegistry`, or read `NetworkEntity.Id` from the component on the object. Do
the same in your own scripts: store the server entity id, not the GameObject.

All transform writes go through one `ITransformSink`, so a future unified-transform backend
replaces a single implementation. The GameObject implementation is `GameObjectTransformSink`. It is
keyed by the entity id and ignores an id it does not know, so a late write for a despawned entity
is not an error. Never assign `transform.position` or `transform.rotation` of a networked view
yourself.

The server's frame is Z-up: X and Y are horizontal and Z is the height of the feet. The sink maps a
wire point `(x, y, z)` to the Unity position `(x, z + PivotHeight, y)`. `PivotHeight` defaults to
`GameObjectEntityView.PivotHeight` (1.0, the centre of a default capsule). Set
`GameObjectTransformSink.PivotHeight` to 0 for a prefab whose pivot is at its feet. Facing arrives
as biased binary radians and the sink decodes it with `FacingCodec`. A zero facing means "not
sent", and the sink writes nothing. Z is carried through prediction and interpolation: see
[PREDICTION.md](PREDICTION.md) and [INTERPOLATION.md](INTERPOLATION.md).

## Assemblies

The GameObject adapter ships as `Cuvara.Netcode.GameObjects`. It references `Cuvara.Netcode.Runtime`
and `Shared.GameLogic` and has no Entities dependency. VContainer glue lives in the gated
`Cuvara.Netcode.GameObjects.DI`, which compiles only when VContainer is installed (it uses the
same `CUVARA_NETCODE_VCONTAINER` gate as `Cuvara.Netcode.DI`). Without VContainer the DI assembly
drops out and the rest of the package compiles unchanged.

## Getting started

You need Unity 6000.6, `com.cuvara.netcode` with its dependencies (UniTask and `Shared.GameLogic`,
see the README), and a running backend. VContainer is optional. You do not need `com.cuvara.dots`
or any Entities package.

1. **Make a prefab library.** In the Project window choose
   **Create > Cuvara > Netcode > Network Prefab Library**. Add one row per entity type (for
   example `player`, `mob`, `npc`, `projectile`) with its prefab. See
   [Views, prefabs and pooling](#views-prefabs-and-pooling).
2. **Build the pool, the sink and the views.**

   ```csharp
   var pool    = new GameObjectViewPool(library);           // library: NetworkPrefabLibrary
   pool.Prewarm(library);                                    // creates each row's prewarm count
   var sink    = new GameObjectTransformSink();
   var views   = new NetworkEntityViews(pool, new NetworkEntityRegistry(), sink);
   var predictor = new LocalMovePredictor(PredictionSettings.FromServer(
       0u, GameConstants.DefaultTickRate, fallbackPlayerSpeed, MapBounds.Default));
   var binder  = new WorldViewBinder(views, predictor);
   ```

   Give `NetworkEntityViews` straight to the binder. Do not wrap it in `TransformSinkView`: that
   wrapper keeps the height call for the sink and the views would never see it.
3. **Add a `NetworkWorldPresenter` to a scene object and initialise it.** It builds the shared
   `WorldPresenter` and calls `Frame` once per Unity `Update`, with unscaled time.

   ```csharp
   presenter.Initialize(client, binder, predictor);          // client: NetworkClient
   await client.ConnectAsync(mapId, ct);
   ```

   Initialise before you connect. The presenter does nothing until the client is in the world,
   then begins the session on the first in-world frame. The predictor must be the one the binder
   was built with, or null for no prediction.
4. **Feed it input.** Add a `NetworkInputSender` to the same object, assign it to the presenter's
   `InputSender` field, and set its `Source` to your `IGameplayInput` before `Initialize`. See
   [Local prediction and remote interpolation](#local-prediction-and-remote-interpolation).
5. **Connect and watch the first entity.** Give the client an `IAuthProvider` so it reconnects by
   itself. Press Play. The first replicated entity spawns as a pooled prefab instance.

The sample is this same flow, complete: `GameObjectStarterClient.BuildPresentation` and
`BuildClient` in `Samples~/GameObjectStarter/Scripts/`.

## Views, prefabs and pooling

**Prefab registry.** `IViewPrefabResolver` maps an entity type and an optional content id to a
prefab: `bool TryResolve(string entityType, string contentId, out GameObject prefab)`. The stock
implementation is the ScriptableObject `NetworkPrefabLibrary`. An exact `(type, contentId)` row
wins, and a `(type, no content)` row is the fallback. An unknown or empty type returns false and
never throws. Resolving does not allocate.

- Edit rows in the inspector, or from code with `Add`, `SetEntries` and `Clear`. Each rebuilds the
  lookup table. After you change a field of a row you already added, call `Rebuild()`.
- When two rows have the same key, the first wins. `Validate(List<string>)` reports empty entity
  types, null prefabs, negative prewarm counts and duplicates.
- Each row has a `prewarmCount`. `GameObjectViewPool.Prewarm(library)` creates that many instances
  now, so the first spawns make no `Object.Instantiate` call.
- `ViewPrefabKey` is the lookup key: an entity type plus an optional content id, built from wire
  strings. `ViewPrefabKey.ForType("npc")` makes a type-only key.
- You can implement `IViewPrefabResolver` yourself, for example over Addressables, a test table
  or your own content database. The package itself never loads through Addressables or Resources.

`NetworkEntityViews` resolves a spawn by entity type only, with `ViewPrefabKey.ForType`. Rows with
a content id are for your own code that calls `GameObjectViewPool.Acquire` with a full key.

**The pool.** `GameObjectViewPool` is keyed by `ViewPrefabKey`. `Acquire(key, position, rotation,
parent)` reactivates a parked instance or creates one. `Release(instance)` parks it. After
`Prewarm` the steady state makes no `Instantiate` call and allocates nothing per acquire or
release.

- `maxPoolSize` caps the parked instances per key. A release beyond it destroys the instance.
- `maxActivePerKey` caps the acquired instances per key (0 means no limit). When the budget is
  full, `Acquire` returns null and `AdmissionRejectedCount` goes up.
- A key the resolver cannot resolve makes `Acquire` return null and raises `UnresolvedCount`.
  `NetworkEntityViews.UnresolvedSpawns` counts the spawns that produced no view, so a content gap
  is visible without a log line per entity.
- The pool tracks ownership with a `PooledViewInstance` component on the root of each instance it
  creates. Releasing an instance the pool did not create is ignored and counted in
  `ForeignReleaseCount`. Releasing a parked instance twice is ignored and counted in
  `DuplicateReleaseCount`.
- `GameObjectViewPoolDisposePolicy` sets what `Dispose` does with views still acquired: `Destroy`
  (default) or `Detach`.
- The counters (`InstantiateCount`, `DestroyCount`, `ActiveCount`, `PooledCount`) let a test or a
  debug overlay check that a churn cycle stays inside the prewarmed size.

**Reset hooks.** A pooled view outlives the entity it showed, so it must forget that entity.

- `IPooledViewReset` (`OnAcquiredFromPool`, `OnReturnedToPool`): implement it on any MonoBehaviour
  of the prefab, on the root or a child. Clear trails, animator parameters, health bars and timers
  here.
- `IGameObjectViewPoolLifecycle` (`OnAcquired`, `OnReleased`): one host-wide hook for work that
  does not belong on the prefab, such as a layer or a material override. Pass it to the pool
  constructor.

**The entity component.** `NetworkEntity` is the component a game script finds on a networked
GameObject. `NetworkEntityViews` adds it when the prefab has none. It holds `Id`, `IsLocal`,
`EntityType`, the last `X`, `Y`, `Z`, `Hp`, `MaxHp`, `FacingBrad`, `Action` and `ActionSeq`, and
raises `Spawned`, `StateChanged`, `PoseChanged`, `GameEventReceived` and `Despawned`. Derive from it
and override `OnSpawned`, `OnState`, `OnPose`, `OnGameEvent` and `OnDespawned`, or subscribe to the
events. A handler that throws is logged and skipped. It does not stop other subscribers and does
not reach the netcode frame loop. The component clears its state when the view returns to the pool.

On despawn the order is fixed: the id leaves `NetworkEntityRegistry`, the transform leaves the
sink, `Despawned` is raised, and then the view returns to the pool.

## Local prediction and remote interpolation

The local player is predicted by `LocalMovePredictor` and reconciled against the server. Remote
entities are interpolated between snapshots. `WorldViewBinder` hands the predicted position
(local player) and the interpolated position (remote entities) to your view, and Z is included
both ways. The algorithms are described in [PREDICTION.md](PREDICTION.md) and
[INTERPOLATION.md](INTERPOLATION.md).

**Input.** You supply input through two small interfaces:

- `IGameplayInput`: `ReadMove(out float moveX, out float moveY)`, `JumpPressed()` and
  `CastPressed()`. The move vector is in wire space. A zero vector is valid and is sent: it is how
  a key release reaches the server.
- `IInputComposer` (optional): `Compose(InputMessage message, bool castPressed)` adds fields such
  as a cast and its aim before the message is stamped and sent. It must not change `Tick`,
  `MoveX`, `MoveY` or `Jump`, because the predictor records exactly the input that is sent.

`NetworkInputSender` is the MonoBehaviour shell. Set its `Source` and `Composer` properties and
the presenter builds the `InputEgress` when you call `Initialize`. The egress sends at
`InputCadence.RecommendedSendHz`, not once per frame. The `driveInput` inspector toggle turns input
off. `NetworkInputSender` has no `Update` of its own: the presenter drives the egress inside the
frame order, because the input recorded must be the input sent before the binder ticks.

Frames outside the world leave the binder and predictor idle: cached snapshots do not spawn or
update views, prediction does not advance, and no input is polled or sent. The input egress still
observes the frame to restart its send schedule, preventing catch-up sends on re-entry. The first
in-world frame begins a new session before feeding the world to the binder.

On world exit, existing views stay frozen through reconnect, transfer and join until the next
`BeginSession` resets the binder. After `Ended` or `Disconnected` without a new session, they stay
until the host acts: call `presenter.Core.Binder.Reset()` (or `binder.Reset()` on the binder passed to `Initialize`) from the host's event handler to despawn them,
or hide the world root. The client's DOTS ingress differs outside the world: it keeps feeding the
binder, so entities absent from the world despawn there.

**Frame order.** `WorldPresenter.Frame` does this each in-world frame, in this order:

1. The session gate. When the session object is new, the session
   begins first (see [Reconnect and session reset](#reconnect-and-session-reset)).
2. `InputEgress.Step`: sample, send, record on the predictor.
3. `WorldViewBinder.Tick` with the session's world and local user id.
4. `WorldViewBinder.AdvanceFrame` with the frame's delta, so the local player is drawn at this
   frame's prediction.

`NetworkWorldPresenter` calls `Frame` from `Update` with unscaled time. A slowed or paused
`Time.timeScale` does not change how fast a snapshot interval is consumed.

**Z and the pivot.** Position comes through the sink as `(x, z + PivotHeight, y)`. If your prefab
pivot is at its feet, set `PivotHeight` to 0. `ExtrapolatedProjectileView` uses this same sink and
pivot. Predicted projectiles use `ProjectileSpace` with no pivot offset; align the authoritative
prefab's visual child with that wire-space centre so handover does not jump in height. The starter
projectile prefab offsets its visual child by -1 to cancel the sink's default pivot height of 1.

## Game events and animation

**Game events.** A snapshot can spawn an entity and hit it in the same tick, and the binder
creates the view on its next tick. `GameEventRouter` queues the events of each snapshot and
delivers them on `Flush()`, after the binder ticked, to the `NetworkEntity` each event names by
server entity id.

- `NetworkGameEventRouter` is the MonoBehaviour shell. `Initialize(client, router, presenterCore)`
  feeds each received snapshot to the router and flushes in `LateUpdate`. Passing the presenter
  core (`presenter.Core`) clears the queue at every new session.
- Create the router with the registry that `NetworkEntityViews` fills:
  `new GameEventRouter(views.Registry, retryFlushes)`. The two must share one registry.
- An event reaches its target once and its source once. A party that is still missing waits up to
  `retryFlushes` more flushes (default 1), then the event is dropped and counted in
  `DroppedCount`. `DeliveredCount` and `PendingCount` are also public.
- A handler gets the entity, the `ResolvedGameEvent` and a `GameEventRole`: `Target` for the
  entity that took the damage or heal, `Source` for the entity that caused it. Filter on the role
  so a damage number appears once.

**Animation.** The wire sends an `EntityAction` and a retrigger counter, `ActionSeq`, in each
pose. `NetworkAnimatorBridge` is a thin component for the prefab: it needs a `NetworkEntity` on
the same object and writes an Animator int parameter (`actionParameter`, default `Action`) and a
trigger (`retriggerParameter`, default `ActionRetrigger`). The int carries what the entity is
doing. The trigger carries the edge "the same action started again", which an int cannot show.

- The once-per-occurrence rule lives in the engine-free `ActionRetriggerTracker`. It compares the
  counter with inequality, not greater-than, because the counter wraps and resets on respawn.
- `EntityAction.Unspecified` means "no action in this snapshot", not idle. The bridge writes
  nothing for it and keeps what the Animator shows.
- The bridge works without an Animator and still counts reports (`ActionReports`, `Retriggers`,
  and the `ActionReported` event).
- To animate with your own code, implement `IEntityAnimationReceiver` (`OnAction(action,
  retriggered)`) on a component of the view. It is an engine-neutral copy of the DOTS interface
  with the same signature.

## Projectiles

Two kinds of view, both pooled.

**Predicted projectiles** are the local player's own shots, drawn from the button press until the
server's entity takes over. `PredictedProjectileViews` follows a `ProjectilePredictor`:

```csharp
var projectilePredictor = new ProjectilePredictor(tickRate);
var projectileViews = new PredictedProjectileViews(pool, projectileKey, projectilePredictor, parent);
projectileViews.Prewarm(4);
projectileViews.Ended += OnProjectileEnded;
// every frame, after the predictor advanced and snapshots were applied:
projectileViews.Sync();
```

`Sync` positions one view per held prediction and returns the views of the ended ones to the pool.
`Ended` carries a `PredictedProjectileEnd`: `SpawnSeq`, `Reason`, `EntityId`, `LastPosition` and
`HadView`. `PredictedProjectileEndReason` has four values:

| Reason | Meaning |
|---|---|
| `HandedOver` | The server's projectile entity with the same `spawn_seq` arrived. `EntityId` is that entity. Continue the visual on its view |
| `Unconfirmed` | The server never confirmed the shot in time, for example a refused cast. Fade or remove the view |
| `Removed` | The prediction vanished with no event |
| `Reset` | `Clear()` was called: a session boundary, a reconnect or a teardown |

The pool can refuse a view (no prefab, or the admission budget is full). The shot is then tracked
without a view, counted in `RejectedCount`, and still ends with an event whose `HadView` is false.
Dispose `PredictedProjectileViews` before you dispose the pool. The projectile predictor restarts
its `spawn_seq` at 1 in a new session, so call `Clear()` on the views when a session begins.

**Authoritative projectiles** are the server's projectile entities. The transform sink writes an
interpolated position, which draws a fast projectile an interpolation delay behind its real path.
Put `ExtrapolatedProjectileView` on the projectile prefab and keep its server entity id registered
with the sink, so binder-facing updates still work. After the binder each frame, call
`Apply(sink, id, position, velocity, ageSeconds)` with the same `ITransformSink` and the replicated
position and velocity. The helper computes an extrapolated wire position and passes it to
`sink.SetPosition`; the sink owns every transform write, including axis mapping and pivot height.
This final sink write supersedes the binder's interpolated position for that frame. The
extrapolation is capped at `ProjectileExtrapolation.MaxSeconds` (0.25 s), so a projectile whose
snapshots stopped does not keep flying. `ProjectileSpace.ToUnity` maps a wire point to Unity space.

## Nameplates, camera and HUD

**Nameplates and health bars.** `OverlayAnchorDriver` owns an `OverlayAnchorProvider` and refreshes
it each frame through a `CameraWorldToScreen`. The provider is both an `ITransformSink` and an
`IEntityView`, so it must see every spawn, health value and position. Call
`Initialize(innerSink, innerView)` first when the real sink and view must receive the same calls,
then hand the provider to the binder in their place. The sample instead keeps the real views and
forwards each call to both from one small fan-out view (`StarterWorldView`). The provider reads
health from the planar state call and position from the sink call, so it needs both. After each
`Refresh`, read `Provider.Anchors` or `TryGetAnchor(id, out OverlayAnchor)`. Each `OverlayAnchor` has `Id`, `Type`, `IsLocal`,
`ScreenX`, `ScreenY`, `OnScreen`, `Hp`, `MaxHp` and `HealthFraction`. An anchor that is off screen
still carries its projected position, so a UI can clamp it to the edge. Inspector fields set the
height offset (default 2), the culling margin (default 32 px) and whether the local player gets
an anchor. The sample's `StarterNameplate` binds one pooled plate to one anchor id. The anchors
list is reused every frame: read it within the frame and do not keep it.

**Camera.** `CameraFollowRig` goes on the camera. Set its `Target` to the local player's
transform. It drives a plain-C# `CameraFollow` (offset, `Sharpness` and `LookAtTarget`) in
`LateUpdate`. The easing is frame-rate independent, and the first step, or the first after
`Snap()`, jumps to the goal so the camera does not fly across the map at a session start.

**HUD.** `HudViewModelDriver` owns a `HudViewModel`. Bind your UI (UI Toolkit, uGUI or IMGUI) to
its properties; the model raises `PropertyChanged` only when a value changes. It exposes `LocalHp`,
`LocalMaxHp`, `LocalHealthFraction`, `HasLocal`, a target (`SetTarget(id)`, `ClearTarget()`,
`TargetId`, `TargetType`, `TargetHp`, `TargetMaxHp`, `TargetHealthFraction`) and the connection
(`ConnectionState`, `IsInWorld`, `IsReconnecting`). Pass the presenter to `Initialize` so the model
resets at every new session.

The component order is fixed by `DefaultExecutionOrder`: `NetworkWorldPresenter` ticks in `Update`,
then `NetworkGameEventRouter` flushes in `LateUpdate`, `CameraFollowRig` (order 100) moves the
camera, and `OverlayAnchorDriver` (order 200) projects through the final camera position.

## Dependency injection

With VContainer, one call registers the GameObject world:

```csharp
builder.RegisterNetworking(/* your NetworkSettings and options */);   // Cuvara.Netcode.DI, first
builder.RegisterGameObjectWorld(prefabLibrary);                       // Cuvara.Netcode.GameObjects.DI
```

`RegisterGameObjectWorld` registers one singleton of each service: `GameObjectViewPool`,
`NetworkEntityRegistry`, `GameObjectTransformSink` (also as `ITransformSink`), `NetworkEntityViews`
(also as `IEntityView`, `IEntityStateView` and `IEntityPoseView`), `GameEventRouter`,
`CameraWorldToScreen` (also as `IWorldToScreen`) and `NetworkClientPresentationSession` (also as
`IPresentationSession`). When you pass a valid `projectileKey` it also registers
`PredictedProjectileViews`. Its parameters set the pool size and admission budget, the lifecycle
hook, the dispose policy, the view parent, the event retry count, the camera and the projectile
predictor.

- Call `RegisterNetworking` first or in the same `Configure`. `RegisterGameObjectWorld` does not
  register the `NetworkClient`, and registering it twice makes the container fail to build.
- The package MonoBehaviours (`NetworkWorldPresenter`, `NetworkGameEventRouter`,
  `HudViewModelDriver`, `OverlayAnchorDriver`) are not registered. They are scene components with an
  `Initialize` method. Register them in the hierarchy and call `Initialize` in a build callback
  with the resolved services.
- Substitute a dependency through the parameters of the method. Do not register the same type
  again afterwards: two registrations of one type fail the container build with
  `VContainerException: Conflict implementation type`.

**Without VContainer.** Wire the same pieces by hand, as in
[Getting started](#getting-started). The container adds no behaviour. It only builds the same
objects.

## Reconnect and session reset

Every connect, reconnect, retry, dungeon join and map transfer produces a new session object.
`WorldPresenter` compares the session object by reference and resets once per object, through
`SessionResetGate` and `SessionBoundary`. Both the per-frame check and the `Reconnected` event
route through the gate, so a session begins exactly once whichever sees the new object first.

When a session begins, before that session's first feed, the presenter does this in order:

1. `WorldViewBinder.Reset()`. This despawns every entity, so every view returns to the pool and
   the next snapshot respawns them. It also resets the binder's predictor and clock steering.
2. `LocalMovePredictor.Reset()`.
3. `UseServerProtocol` and `UseServerTickRate`, with the values the server sent on this join.
4. The `SessionBegan` event.

`SessionBegan` runs last, after the model and rate are selected, so a handler that sets map
geometry with `SetMapGeometry` is not undone. Use it for your own per-session state: clear the
`PredictedProjectileViews`, reset the projectile predictor, and clear your own caches.

Other parts reset themselves. `NetworkGameEventRouter` clears its queue (when given the presenter
core), and `HudViewModelDriver` clears the local and target values (when given the presenter) and
keeps the connection state, which is not session data.

A client reconnects by itself only when it was built with an `IAuthProvider`. The policy (which
failures retry, which are final) is in [NETCODE.md](NETCODE.md). The GameObject path adds no
policy of its own: it reacts to the new session object.

## Sample: GameObject Starter

The GameObject Starter sample is the smallest complete GameObject-first client, with no Unity
Entities. Import it from Package Manager (Cuvara Netcode, Samples). Its
[README](../Samples~/GameObjectStarter/README.md) has the steps and the full API map. It shows:

- **Prefabs per entity type** from `StarterPrefabLibrary.asset`, with pooled prewarm.
- **Local prediction** that moves your player the frame you press a key, reconciled against the
  server.
- **Remote interpolation** for other players and mobs.
- **Damage numbers** from `GameEventRouter` events, one per event, on the entity that took it.
- **Projectiles**: press F for a predicted shot that the server's entity takes over.
- **Nameplates** with a name and a health bar, from `OverlayAnchorProvider`.
- **Reconnect**: the client reconnects by itself and the presenter resets the world.

The sample needs a running backend (the `rpg-mmo-server` docker compose stack on loopback). CI
compiles it in the `samples` job and does not run it. The status panel, nameplates and damage
numbers use IMGUI to keep the sample small, and the projectile predictor uses a flat map. The
README lists these limits.

## Limitations and support status

The GameObject path is **tested in CI**. PR [236](https://github.com/Cuvara/Netcode/pull/236), run
[51912487823](https://github.com/Cuvara/Netcode/actions/runs/51912487823) passed 1861/1861 EditMode
and 21/21 GameObject PlayMode tests. This is the status from [SUPPORT-POLICY.md](SUPPORT-POLICY.md):

- **EditMode tests** in `Tests/Editor/GameObjects/**` ran in the `test` job's EditMode run.
- **PlayMode tests** in `Tests/Runtime/GameObjects/` (assembly
  `Cuvara.Netcode.GameObjects.Tests.PlayMode`) ran in the `test` job's filtered PlayMode step.
- **The GameObject Starter sample** is compiled by the `samples` job and never run.
- The *tested* status covers only the tests that run executed. Anything no test names stays
  compile-checked only. The counts above belong to that specific run.
- **`GameObjectEntityView`** (`Runtime/View/`) is a diagnostic capsule view used by the `WorldView`
  sample. It is compile-checked only and is not the supported GameObject path. Use
  `NetworkEntityViews`.
- **Entity cap.** No cap found on PC up to 1600 entities, for either path. The Android cap is not
  measured yet. See [Choose GameObject or DOTS](#choose-gameobject-or-dots).
- **WebGL realtime play is not supported.** Gameplay is KCP/UDP only and browsers have no UDP.
- **Unity floor** is 6000.6. Every package CI Unity job runs `6000.6.7f1`.
- The client project `IndieRPGMMOAdventure` does not use this path. It presents through DOTS.

See [SUPPORT-POLICY.md](SUPPORT-POLICY.md) for the support classes, the tested configurations and
how to report a problem. If this guide and that file differ, that file wins.

## Unity roadmap

The design follows Unity's "ECS for All" direction: Unity 6.4 replaces the `InstanceID` int with
`EntityId`, 6.7 gives a GameObject and its entity one shared id, 6.8 moves the runtime to CoreCLR,
and 7.0 makes GameObjects entities with a unified transform. The dates are Unity's plans and can
move. The rules in the [decision record](decisions/0001-presentation-contract.md) do not depend on
a date.

| Unity release | Change | What the package does about it | What changes for you |
|---|---|---|---|
| 6.4 | `InstanceID` (int) becomes `EntityId`. `InstanceID` APIs are deprecated | Presentation never uses a Unity object id as identity | Nothing, if you follow the identity rule. Remove any `GetInstanceID()` key from your scripts now |
| 6.7 | A GameObject and its Entity share one id | The server entity id stays the only identity. A shared Unity id may become a lookup detail inside an adapter, never a key in the core | Nothing in game code |
| 6.8 | CoreCLR replaces Mono in the Editor and runtime | Presentation code is plain C#, is headless-testable, avoids reflection-heavy paths and Mono-only APIs, and does not rely on domain-reload statics: state belongs to instances and is reset by the session boundary | Keep your own code free of domain-reload statics. Reset state in `SessionBegan` |
| 7.0 | GameObjects are entities, with a unified transform and data components | Transform writes go through one `ITransformSink`, so a unified-transform backend is one swap. The adapter can add data components later without changing game code | Write transforms only through the sink, so the swap needs no change in your code |

Nothing in this table is shipped yet. A spike on Unity 6.7 shared ids and Unity 7 data components
is planned (decision record, item B1).
