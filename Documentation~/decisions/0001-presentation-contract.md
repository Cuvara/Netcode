# 0001. Presentation contract: GameObject supported, DOTS recommended

- Status: Accepted, 2026-12-26
- Scope: `com.cuvara.netcode`, with follow-up work in `com.cuvara.dots` and the Unity client
- Related: [GameObject path guide](../GAMEOBJECTS.md)

## Context

A customer asked whether the server and the Cuvara packages support plain
GameObjects on the Unity client, or only DOTS/ECS. An audit of the current code
gives this result.

**What is already engine-neutral.**

- The game server and `wire.proto` carry no Unity or DOTS types.
- The Netcode core has no `Unity.Entities` dependency. Only `Samples~/DOTSSample`
  references it.
- Prediction (`LocalMovePredictor`, `ProjectilePredictor`), interpolation
  (`SnapshotInterpolation`, `InterpolationClock`), `WorldViewBinder`, `IEntityView`,
  `IEntityPoseView`, `ContentClient` and reconnect are plain C#.

**What is missing for a GameObject customer.** The GameObject path today is
`GameObjectEntityView`, a capsule demo. The game layer lives in `com.cuvara.dots`
(Entities only) and in the client's DI/Dots code. The gaps are:

1. No MonoBehaviour driver owns `NetworkClient`, `LocalMovePredictor` and
   `WorldViewBinder` (protocol and tick rate per join, input recording, tick and
   frame advance, reset on reconnect).
2. `IEntityView.SetState(id, x, y, hp, maxHp)` has no Z. `GameObjectEntityView`
   hard-codes `y = 1`, so remote jumps and 3D motor height are lost.
3. No prefab registry by entity type and no pooling. The view calls `Instantiate`
   and `Destroy` directly. The pooled asset provider and the view archetype library
   sit in the Entities-dependent DOTS assembly.
4. No game-event router to GameObjects and no action / `actionSeq` bridge to an
   Animator. `IEntityAnimationReceiver` lives in the DOTS assembly.
5. Projectile views (`PredictedProjectileViews`, `ProjectileExtrapolation`) exist
   only in the client.
6. No nameplate or health-bar anchors, no camera follow, no HUD view model outside
   ECS.
7. Session reset and input egress exist only in the client.
8. No VContainer installer for a GameObject world. The GameObject path has no tests
   and is documented as compile-checked only.

Unity is also moving. Its "ECS for All" roadmap makes GameObjects and entities
converge. Any presentation design we choose now must survive that move without a
rewrite of game code.

## Decision

1. **One engine-neutral presentation core.** It is plain C# in
   `Cuvara.Netcode.Runtime`, under `Runtime/Presentation/`. It owns the logic that
   both paths need: state and pose delivery, prefab resolution contracts, session
   reset, input egress and entity events. It references no `UnityEngine` or
   `Unity.Entities` types, so it compiles and runs in the headless tests. It builds
   on `WorldViewBinder`, `LocalMovePredictor` and the interpolation classes that
   already exist and does not rewrite them.

2. **Two thin adapters over that core.**
   - The GameObject adapter lives in a new assembly `Cuvara.Netcode.GameObjects`. It
     references `Cuvara.Netcode.Runtime` only and never `Unity.Entities`. VContainer
     glue lives in a gated assembly `Cuvara.Netcode.GameObjects.DI`, using the same
     defineConstraints and versionDefines pattern as `Cuvara.Netcode.DI`.
   - The DOTS adapter stays in `com.cuvara.dots`.
   - **DOTS stays the recommended path. GameObject is supported.** GameObject is the
     simpler path. DOTS is the path for projects that use Entities and for large-world designs.
     The G14 measurement found no entity cap for either path on PC up to 1600 entities.

3. **Unity roadmap alignment.** Dates are Unity's plans and can move.

   | Unity release | Change | What this contract does about it |
   |---|---|---|
   | 6.4 | `InstanceID` (int) becomes `EntityId`. `InstanceID` APIs are deprecated. | Presentation never uses Unity object ids as identity. See the identity rule. |
   | 6.7 | A GameObject and its Entity share one id. | The server entity id stays the only identity. A shared Unity id is a lookup detail inside an adapter, never a key in the core. |
   | 6.8 | CoreCLR replaces Mono in the Editor and runtime. | Presentation code follows the CoreCLR rule below. |
   | 7.0 | GameObjects are entities (chunk storage), with a unified transform and data components on GameObjects. | Transform writes go through one `ITransformSink`, so a unified-transform backend is one swap. The GameObject adapter can later add ECS data components without changing game code. |

4. **Identity rule.** The server entity id (the wire `EntitySnapshot.id` string, exposed
   as `ResolvedEntity.Id`; Protobuf interns it as a handle on the wire, the resolved
   value is the string) is the only identity of a networked entity.
   - Never use `GetInstanceID()` as identity.
   - Never use `GetHashCode()` as identity.
   - Never cast `EntityId` to `int`.
   - Never key a dictionary by a Unity object. Key it by the server entity id.

5. **Transform-sink rule.** Every transform write of a networked view goes through
   one `ITransformSink` interface. No view code assigns `transform.position` or
   `transform.rotation` directly. MonoBehaviours stay thin: they forward to plain C#
   classes and hold no presentation logic of their own.

6. **CoreCLR rule.** Presentation code is plain C#.
   - It is headless-testable, with no Editor or scene needed.
   - It avoids reflection-heavy paths.
   - It uses no Mono-only APIs.
   - It does not rely on domain-reload statics for correctness. State is owned by
     instances and reset by an explicit session boundary.

7. **Additive API.** `IEntityView` keeps working unchanged. `IEntityStateView`, which
   carries Z, is added beside it. Existing implementations and the DOTS sample need
   no change to keep compiling.

## Consequences

**Moves into Netcode now (G1 to G8).**

- G1: Z reaches the view layer. `IEntityStateView` is added, Z is carried through
  `InterpolationSample` and `SnapshotInterpolation`, the binder passes predicted and
  interpolated Z, and `GameObjectEntityView` stops hard-coding `y = 1`.
- G2: prefab resolver and pooling (`IViewPrefabResolver`, a prefab library asset, a
  view pool with prewarm and a reset hook).
- G3: a presenter driver, input egress and session reset ported from the client, and
  the single `ITransformSink`.
- G4: entity events, a game-event router, and an animator bridge. An engine-neutral
  copy of `IEntityAnimationReceiver` is added to the core.
- G5: projectile views, pooled, with handed-over and unconfirmed projectiles handled.
- G6: overlay anchors, camera follow and a HUD view model, all plain C#.
- G7: the DI installer in `Cuvara.Netcode.GameObjects.DI`.
- G8: a GameObject Starter sample, PlayMode tests, and the support policy updated
  from compile-checked to tested.

**Moves later (G9).** `com.cuvara.dots` switches to the moved contracts, such as
`IEntityAnimationReceiver` and the prefab resolver. That change ships with a
`### Migration` block and a bump of the Netcode CI pin. Afterwards, a client task
deletes the client copies of `InputEgress`, `SessionResetGate`,
`PredictedProjectileViews` and `ProjectileExtrapolation`.

**Costs and risks.**

- Two adapters must stay behaviorally equal. A parity test (G13) guards this.
- `IEntityView` and `IEntityStateView` coexist until a later major version removes
  the older shape. Both stay documented.
- The entity cap is measured (G14) and published, not assumed. On PC no cap was found up to
  1600 entities for either path. The Android cap is not measured yet. See
  [GAMEOBJECTS.md](../GAMEOBJECTS.md#choose-gameobject-or-dots).
- Unity dates can slip. The rules above do not depend on a date.

## Deferred

- G10: release preparation for both packages, up to ready-to-tag.
- G11: client proof in a GameObject-mode test scene against the dev stack, with two
  clients seeing each other.
- G12: customer docs "Choose GameObject or DOTS" and the `EntityId` audit.
- G13: parity test, one snapshot stream through both adapters.
- G14: entity-cap measurement on PC and Android.
- B1: spike on Unity 6.7 shared ids and Unity 7 data components on GameObjects.
