# GameObjects: the supported non-DOTS path

> **Status: skeleton.** Task G12 fills this guide. The GameObject path is under construction: the
> APIs named here land in tasks G1-G8 and are not released yet. Do not build against them until a
> release notes them in `CHANGELOG.md`.

## Choose GameObject or DOTS

DOTS stays the recommended path for large worlds. The GameObject path is supported, simpler to
adopt and fits projects that do not use Entities, but it has a lower entity cap. That cap is not
measured yet (task G14); this section will publish the number and a decision table.

## Architecture

One plain-C# presentation core in `Cuvara.Netcode.Runtime` owns what both paths need: state and
pose delivery, prefab resolution contracts, session reset, input egress and entity events. It builds
on the existing binder, prediction and interpolation classes. The GameObject adapter and the DOTS adapter are two thin layers over it, so
game code does not change when you switch adapters. The reasoning is in
[the presentation contract decision record](decisions/0001-presentation-contract.md).

## Identity and transforms

An entity is identified only by its server entity id (the `ResolvedEntity.Id` string), never by `GetInstanceID()`,
`GetHashCode()` or a cast of Unity's `EntityId`. All transform writes go through one
`ITransformSink`, so a future unified-transform backend replaces a single implementation.

## Assemblies

The GameObject adapter ships as `Cuvara.Netcode.GameObjects`, which references
`Cuvara.Netcode.Runtime` only and has no Entities dependency. VContainer glue lives in the gated
`Cuvara.Netcode.GameObjects.DI`, which compiles only when VContainer is installed.

## Getting started

This section will take an empty scene to a connected world driven by the presenter component:
required packages, the scene setup and the first replicated entity.

## Views, prefabs and pooling

This section will cover the prefab registry that maps an entity type to a view prefab, the view
pool (prewarm, recycle, reset hook) and the optional Addressables loader.

## Local prediction and remote interpolation

This section will show how the local player is predicted and reconciled and how remote entities
are interpolated, including the Z axis. The algorithms are described in
[PREDICTION.md](PREDICTION.md) and [INTERPOLATION.md](INTERPOLATION.md).

## Game events and animation

This section will cover the per-entity game-event router (damage, hit) and the animator bridge
that maps the action and its sequence number to animator parameters.

## Projectiles

This section will cover predicted and authoritative projectile views, including the handed-over
and unconfirmed states.

## Nameplates, camera and HUD

This section will cover overlay anchors for nameplates and health bars, the camera follow helper
and the plain-C# HUD view model.

## Dependency injection

This section will show the one-line VContainer registration for the GameObject world and how to
wire the same pieces by hand without VContainer.

## Reconnect and session reset

This section will explain what the presenter resets on reconnect and on a map or session change,
and how this fits the reconnect policy in [NETCODE.md](NETCODE.md).

## Sample: GameObject Starter

This section will describe the GameObject Starter sample: prefabs per entity type, local
prediction, remote interpolation, damage numbers, projectiles, nameplates and reconnect.

## Limitations and support status

The GameObject path is currently compile-checked only: no tests run against it yet. It moves to
"tested" when the sample and its PlayMode tests land (task G8). See
[SUPPORT-POLICY.md](SUPPORT-POLICY.md) for the support classes and tested configurations.

## Unity roadmap

The design follows Unity's "ECS for All" direction: Unity 6.4 replaces the `InstanceID` int with
`EntityId`, 6.7 gives a GameObject and its entity one shared id, 6.8 moves the runtime to CoreCLR,
and 7.0 makes GameObjects entities with a unified transform. This section will map each step to
the rules in the decision record and list what changes for you.
