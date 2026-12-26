# Remote Entity Interpolation

How `com.cuvara.netcode` smoothly renders remote entities between server snapshots.

## The problem

The server sends snapshots at 15 Hz. Without interpolation, a remote entity holds
still for 66ms and jumps to its next position — visible as stuttering. Interpolation
renders between the two most recent positions at frame rate, producing smooth motion.

## How it works

`SnapshotInterpolation.Evaluate` is the single interpolation method, called by both
the GameObject path (`WorldViewBinder.Tick` → `Update`) and the ECS path
(`RemoteInterpolationSystem` → Burst `IJobEntity`). There is no second implementation.

### Tick-based bracketing

Interpolation is by **server tick**, not by wall-clock arrival time:

1. `InterpolationClock` maintains a `RenderTick` — a fractional tick value held
   `TargetDelay` behind the newest received tick
2. `Evaluate` finds the two samples whose ticks straddle `RenderTick`
3. It lerps position by the tick fraction: `t = (renderTick - tickA) / (tickB - tickA)`

A skipped server tick interpolates across two ticks' worth of distance in two ticks'
worth of time, at unchanged speed — where arrival-interval interpolation would divide
doubled distance by a barely-changed interval and render at 1.5x speed before freezing.

### Buffer

Each entity maintains a ring buffer of `InterpolationSample` values:

```
ISampleBuffer / EntitySampleRing (GameObject path)
DynamicBuffer<SnapshotSample>    (ECS path)
```

Samples are keyed by server tick. A duplicate or reordered tick is rejected by
`InterpolationRing.Accepts` — the buffer only moves forward.

## InterpolationConfig

Every tuning parameter in one blittable struct (not a ScriptableObject — Burst jobs
cannot read managed assets):

| Field | Default (`InterpolationConfig.Default`) | Purpose |
|-------|---------|---------|
| `TargetDelay` | 0.100 s | Render delay behind the newest tick (jitter buffer) |
| `MaxExtrapolation` | 0.050 s | Longest extrapolation past the newest sample. 0 = never extrapolate |
| `ExtrapolationHold` | 0.150 s | How long an extrapolated entity is held at the cap before it eases back. `+Infinity` = hold forever (pre-0.48.0) |
| `ExtrapolationSettle` | 0.100 s | How long the ease back onto the newest sample takes. 0 = snap back |
| `MaxExtrapolationSpeed` | 0 (off) | A last segment faster than this (units/s) is a teleport and is not carried |
| `MaxExtrapolationSpan` | 0.250 s | A last segment longer than this is not a velocity and is not carried. 0 = no check |
| `ClockCatchUpRate` | 1.0 | How fast the render clock closes on its target |
| `MaxClockRateAdjust` | 0.10 | Largest dilation of the render clock (+/-10 %). It jumps only forward, after a stall (see below) |
| `MinInterval` / `MaxInterval` | 0.001 s / 0.500 s | Bounds on the measured seconds per tick |
| `DefaultInterval` | 1/15 s | Snapshot interval assumed before one is measured |
| `IntervalSmoothing` | 0.3 | Smoothing of the measured interval |
| `RingCapacity` | 8 | Samples kept per entity |
| `DeferUntilBracketed` | false | Hold back a new remote entity until it can be interpolated |

`Normalized()` replaces a non-positive field with its default. The exceptions are the fields
for which zero means something (`MaxExtrapolation`, `ExtrapolationHold`,
`ExtrapolationSettle`, `MaxExtrapolationSpan`). A configured zero there is kept, and only a
negative value or NaN takes the default. The all-zero `default(InterpolationConfig)` stands
for "netcode's defaults": since 0.48.0 it gets `Default`'s hold, settle and span. Its
`MaxExtrapolation` stays 0 (no extrapolation), as before.

### TargetDelay

The jitter buffer. Default 100ms is ~1.5 snapshot intervals at 15 Hz:
- 1 full interval is the minimum (below it, no newer sample to interpolate toward)
- The extra 33ms absorbs RTT spread (~8-13ms one-way) + client scheduling jitter (+/-16ms)

**The local player pays none of this.** Predicted entities carry `PredictedTransform`
and are excluded from interpolation — their response to input is zero-latency.

## InterpolationClock

One per connection. `WorldViewBinder` drives it, and `InterpolationClockSystem` drives it in
UnityDots:

```csharp
// Each new snapshot:
clock.NoteSnapshot(world.Tick, nowSeconds, tickRate.SnapshotTickGap, config);
// Each rendered frame:
clock.Advance(deltaSeconds, config);
double renderTick = clock.RenderTick;  // fractional tick to interpolate at
// A new session:
clock.Reset();
```

The clock steers toward `newestTick - TargetDelay / secondsPerTick`. `secondsPerTick` is
measured from the snapshot ticks and their arrival times. It dilates its rate within
`MaxClockRateAdjust`, so `RenderTick` strictly increases.
`SnapshotStalenessEstimator` steers the prediction clock, not this one.

**After a stall (0.48.0).** A client stall is followed by its backlog: the snapshots sent
meanwhile, delivered oldest first and close together. Before 0.48.0 the clock took the stall
gap (0.5 s per tick) and every backlog arrival (about 2.5 ms per tick) as rate samples. After
a 2 s stall it measured about 3 ms per tick, raced 91 ticks past the newest snapshot, and
needed the 10 % cap's 15 s to come back. Meanwhile every remote was held and stepped once per
snapshot (rpg-factory testlab S13). Now:

- A rate sample is measured from the last accepted arrival. It is taken only when it is within
  0.5x to 2x of the current estimate and the arrival itself came on cadence. Rejections are
  counted in `RejectedIntervalSamples`. After `RelearnSeconds` (5 s) of continuous rejection
  the rejected span is adopted, so a rate that really changed is still learned.
- After an episode of off-cadence arrivals, the first arrival back on cadence may set the clock
  forward. It does so when the clock is more than `ResyncBehindSeconds` (0.5 s) behind. This is
  the DOTS path, which advances by `Time.deltaTime`, capped at 0.333 s by Unity. It is counted
  in `ClockResyncs`.
- While snapshots arrive on cadence and the clock is past the newest one by more than the
  extrapolation hold window (`MaxExtrapolation + ExtrapolationHold`), it holds at the rate
  floor (`AheadHoldFrames`). Every entity is drawn at its newest sample there anyway.

**Removed and back within one frame (0.48.0).** The binder polls the merged world once per
frame, so an id removed and added again by snapshots merged in the same frame looked like one
entity that never left. Its old samples then pulled the new incarnation's first frames toward
where the old one had been. `WorldState.TakeRemovedIds` reports the removals since the binder's
last tick, and the binder despawns and respawns such an id with an empty ring
(`RespawnsWithinAFrame`).

**The first measurement (0.48.0).** Until the rate is measured, the seed is
`DefaultInterval` over the tick gap observed between snapshots. The first measurement is taken
over at least `FirstMeasurementSeconds` (0.25 s) from the first snapshot. Before that, a
bunched join pair (31 ms for two ticks of a 30 Hz server) became the rate, the band then refused
the real one for 5 s, and the first joiner rendered at twice the server's rate (S12).

Both exceptions are forward-only. Neither happens under jitter.
`ClientStallInterpolationTests` covers the binder and the capped-delta clock with a paced
backlog.

**Session boundaries.** `RenderTick` lives in one server's tick space. Call
`WorldViewBinder.Reset()` with `WorldState.Reset()` on every reconnect. Since 0.48.0, a binder
that sees the world tick go backwards restarts its render clock, its sample rings and its
estimators by itself, and counts it in `TickLineRestarts`. A server with a lower tick line is
then interpolated at once. Reset is still the correct call.

## Height (Z) and the Unity axis mapping

The server simulates in a Z-up frame: X and Y are horizontal, Z is the height of the feet.

`InterpolationSample` carries Z. `SnapshotInterpolation` interpolates Z like X and Y through
its Z-returning overloads. The XY overloads are kept and discard Z.

`WorldViewBinder` hands predicted Z (local player) and interpolated Z (remote entities) to
every view that implements `IEntityStateView`, through `SetState(id, x, y, z, hp, maxHp)`.
`IEntityView.SetState(id, x, y, hp, maxHp)` is still called for every view.

The GameObject mapping is Unity position = (server X, server Z + pivot offset, server Y).
The pivot offset is the capsule half height (1.0). The capsule pivot is at its centre, and
server Z is the feet.

## Remote entities through the presenter

The presenter path adds no second interpolation. `WorldPresenter` (engine-neutral, see
[NETCODE.md](NETCODE.md#presentation-core-engine-neutral) and
[the presentation contract](decisions/0001-presentation-contract.md)) only decides when the
binder runs. Each frame `WorldPresenter.Frame(deltaSeconds)` calls `WorldViewBinder.Tick` and then
`WorldViewBinder.AdvanceFrame`. The binder drives the `InterpolationClock` and evaluates
`SnapshotInterpolation` as described above.

An interpolated remote entity reaches its transform like this:

1. The binder evaluates the entity at `RenderTick` and calls
   `IEntityStateView.SetState(id, x, y, z, hp, maxHp)`. Z is interpolated like X and Y.
2. The view forwards the position to `ITransformSink.SetPosition(id, x, y, z)`. The view is the
   engine-neutral `TransformSinkView`, for an adapter that wraps an inner view around an
   `ITransformSink`, or `NetworkEntityViews` on the GameObject path, which writes the sink itself.
   Either way, the planar `IEntityView.SetState` never writes a position.
3. The sink writes the transform. `GameObjectTransformSink` maps wire space to Unity space as
   `(x, z + PivotHeight, y)`. `PivotHeight` defaults to `GameObjectEntityView.PivotHeight` (1.0).
   Set it to 0 for a prefab whose pivot is at its feet.

Facing takes the pose path. The binder calls `IEntityPoseView.SetPose`, and the view
(`TransformSinkView`, or `NetworkEntityViews` on the GameObject path) forwards the facing to
`ITransformSink.SetFacing(id, facingBrad)`. A facing of 0 means the server did not send one: the
sink writes nothing and the entity keeps its last facing.

What this means for a game:

- **One writer per transform.** The sink is the only code that writes the transform of a networked
  view. A view script that also assigns `transform.position` fights the sink one frame in two.
  That reads as jitter, and it is not a network problem.
- **Anything that reads a position reads the interpolated one.** `OverlayAnchorProvider` sits on
  the sink seam, so name plates and health bars anchor to the position the entity is drawn at.
  They do not anchor to the newest snapshot, which is `TargetDelay` ahead of the picture.
- **Despawn and respawn.** `TransformSinkView.Despawn` calls
  `ITransformSink.Remove(id)` before the inner view releases the visual. On the GameObject path,
  `NetworkEntityViews` unregisters the id from `GameObjectTransformSink` on despawn. A sink never
  writes to an id it does not know. A late write for a removed entity is a no-op.
- **Sessions.** On a new session `WorldPresenter` calls `WorldViewBinder.Reset()` before the first
  feed. That restarts the render clock, the sample rings and the estimators. The first frame of a
  new session never interpolates against the old session's samples.
- **Frame time.** `NetworkWorldPresenter` passes `Time.unscaledDeltaTime`. A paused or slowed
  `Time.timeScale` does not change how fast the render clock advances.
- **The local player is not interpolated.** It is drawn at the predicted position, through the same
  sink. See [PREDICTION.md](PREDICTION.md#how-the-presenter-consumes-local-prediction).

### Replicated projectiles are extrapolated, not interpolated

A server projectile flies a straight line at constant velocity until it hits something. Its last
snapshot position plus its replicated velocity (`vel_x`, `vel_y`, `vel_z`) predicts the path
exactly. Interpolation would draw it `TargetDelay` behind that path. The local player's own
predicted projectile is drawn at the present, so it would jump backwards at handover.

`ProjectileExtrapolation.Evaluate(position, velocity, ageSeconds, maxSeconds)` returns the position
advanced along the velocity for `ageSeconds`:

- `ageSeconds` is clamped to `[0, maxSeconds]`. A negative or NaN age counts as 0.
- `MaxSeconds` is 0.25 s. This is longer than the 0.05 s `MaxExtrapolation` of an entity, because
  a projectile's velocity is replicated and not inferred from two samples. The cap still stops a
  projectile whose snapshots ended (it hit, or left interest) from flying on the screen.
- Z is advanced with X and Y.

On the GameObject path, call
`ExtrapolatedProjectileView.Apply(sink, id, position, velocity, ageSeconds)` after the binder, using
the same `ITransformSink` and the registered server entity id. The helper calls
`ProjectileExtrapolation.Evaluate` and sends the resulting wire coordinates to `sink.SetPosition`;
it never writes a transform itself. The sink maps to `(x, z + PivotHeight, y)`, and its final
extrapolated position supersedes the binder's interpolated position for that frame. Keep the id
registered so facing updates still reach the view. The game supplies position, velocity and age
from its snapshot read. Predicted views use `ProjectileSpace` without a pivot offset; align the
authoritative prefab's visual child with that wire-space centre for a seamless handover (the
starter projectile's child offset is -1 for the sink's default pivot height of 1).

## Edge cases

| Situation | Behaviour |
|-----------|-----------|
| Buffer empty | `Evaluate` returns false — nothing honest to draw |
| Single sample | Entity renders at that position, no lerp |
| Dropped snapshot | Interpolates across the gap at unchanged speed |
| Early arrival | Sample waits in the buffer instead of displacing current segment |
| Late arrival | Covered by the TargetDelay margin |
| Reordered tick | Rejected by `InterpolationRing.Accepts`. Upstream, `WorldState` drops a snapshot older than its tick, or a second one at its tick, and counts it (`StaleSnapshotsDropped`) |
| Entity stops | The binder pushes no sample for an unchanged position. Past the newest sample the entity is extrapolated up to `MaxExtrapolation`, held for `ExtrapolationHold`, then eased back over `ExtrapolationSettle` |
| Teleport / respawn | A last segment faster than `MaxExtrapolationSpeed` or longer than `MaxExtrapolationSpan` is not carried past the destination |
| World tick goes backwards (new session) | The binder restarts its render timeline (`TickLineRestarts`) |

## Clock sync

`SnapshotStalenessEstimator` fits the client/server clock ratio from snapshot arrivals
alone. There is no NTP and no explicit clock exchange. The ratio feeds the PREDICTION clock
(`PredictionClockSteering`, see `PREDICTION.md`). The interpolation clock measures its own
seconds per tick and needs no ratio.

A fitted rate outside 0.75..1.33 is refused (`FitsRefused`). The development machine measured
+110,000 ppm, which silently disabled the fit until 0.23.0.
