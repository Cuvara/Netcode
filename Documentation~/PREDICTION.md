# Client-Side Prediction

How `com.cuvara.netcode` predicts the local player's movement to hide network latency.

## The problem

Without prediction, pressing a key sends input to the server, the server applies it
on the next tick, and the result comes back in a snapshot — a full round trip of
visible lag on your own avatar. Prediction applies the input locally the instant it
is sent and corrects itself against the authoritative answer when it arrives.

## The loop

```
1. Player presses key
2. Client assigns a tick number to the input
3. Input is applied IMMEDIATELY to the predicted position (via Shared.GameLogic)
4. Input is sent to the server AND kept in a local buffer
5. Server processes it, includes AckTick in the next snapshot
6. Client receives snapshot with AckTick = newest accepted input tick
7. Client drops all inputs up to AckTick
8. Client rewinds to the authoritative position from the snapshot
9. Client replays only unacknowledged inputs → new predicted position
10. If the error is small: smooth. If large: snap.
```

## LocalMovePredictor

The predictor. **Movement only, on purpose** — combat has server-side rules the
client cannot reproduce (cooldowns, range validation), so a predicted hit that the
server refuses is worse than showing the hit late.

### Key methods

The predictor does not send anything. The game sends its own `InputMessage` and records the
same tick on the predictor. `WorldViewBinder` (GameObject path) and `LocalPredictionSystem`
(UnityDots) run the per-snapshot and per-frame calls for you. A game that drives a predictor
directly makes these calls:

```csharp
// After every join, before the first Reconcile:
predictor.UseServerProtocol(session.ServerProtocolVersion);
predictor.UseServerTickRate(session.TickRate);

// Each input the game sends, with the tick that input carries:
predictor.RecordInput(inputTick, moveX, moveY);
steering.NoteInputSent(inputTick, nowSeconds);   // PredictionClockSteering

// Each NEW snapshot (world.Tick advanced), in this order:
predictor.SeedBaseTick(world.Tick);              // once per session; later calls do nothing
predictor.SetServerSpeed(entity.Speed);          // NaN = not sent; 0 = immobile
steering.OnSnapshot(predictor, world.Tick, world.AckTick, nowSeconds);
predictor.Reconcile(new Vec2(entity.X, entity.Y), world.AckTick, world.Tick, world.AckAppliedTick);

// Each rendered frame:
predictor.Advance(deltaTime);
Vec2 renderPos = predictor.Position;             // predicted + decaying smoothing offset
Vec2 simulated = predictor.SimulatedPosition;    // without the offset

// On a session boundary (reconnect, map transfer):
predictor.Reset();                               // also forgets the 256-tick history
```

### Replay through Shared.GameLogic

Replay calls `MovementSystem.TryMove` — the **exact** entry point the server's
`InputHandler` calls. This matters in two specific ways:

1. **`Integrate`** splits `pos += dir * speed * dt` into separate float locals to
   deny the JIT an FMA contraction (which rounds once instead of twice). A hand-written
   multiply-add re-introduces exactly the divergence that split prevents.

2. **`ResolveDirection`** normalizes magnitude above 1, so diagonal input `(1,1)`
   moves at unit speed, not 1.414x. Calling `Integrate` directly with unnormalized
   input would predict diagonal movement 41% too fast.

### 3D movement: the character motor (protocol 3, 0.46.0)

Against a protocol 3 server (ADR-28) every step goes through `Shared.GameLogic`'s
`CharacterMotor.Step` instead of `MovementSystem.TryMove`: planar input times speed, gravity, a
jump honoured only when grounded, step-up onto low boxes, a slope limit, and walls — over a
`MapGeometry`. The predicted body carries height, vertical velocity and grounded-ness. Requires
`sgl-v0.7.0` or newer (CI tests `sgl-v0.14.0`).

```csharp
// After every join, before the first Reconcile:
predictor.UseServerProtocol(session.ServerProtocolVersion); // 3 -> motor, 2/0 -> planar
predictor.UseServerTickRate(session.TickRate); // the server's BASE rate (60), not the 15 Hz world rate
predictor.SetMapGeometry(mapGeometry);   // the SAME map file the server loaded; null = flat
predictor.SetMotorParams(MotorParams.Default); // only if content overrides the defaults

// Input: the jump rides on the step this input takes.
predictor.RecordInput(tick, moveX, moveY, jump);

// Reconcile with height and vertical velocity (WorldViewBinder does this itself when
// predictor.UsesCharacterMotor):
predictor.Reconcile(new Vec3(e.X, e.Y, e.Z), e.VelZ, world.AckTick, world.Tick);

Vec3 render = predictor.Position3; // server (x, y, z) -> Unity (x, z, y)
```

- **Model selection is by protocol, not by configuration.** `UseServerProtocol` picks the motor
  for version 3 and the planar path for version 2 or an unversioned server. A call that changes
  the model resets the predictor; one that keeps it does nothing. The default is planar, so a
  consumer that never calls it behaves exactly as before.
- **The tick rate is the server's, adopted the same way.** `UseServerTickRate` replaces the rate
  the predictor was constructed with (a guess, at a composition root that runs before the join)
  with the advertised one; a change re-derives the timestep and resets, the same rate or zero
  changes nothing. A predictor left at the 15 Hz world rate against a 60 Hz server corrects by a
  whole 15 Hz step (0.333) on about half of all snapshots and hard-resyncs its clock about once a
  second; `PredictionClockSteering.PredictorRateDisagrees` reads true. See NETCODE.md "The
  predictor's tick rate is the server's".
- **The planar path is bit-identical to 0.45.0.** Under it height and vertical velocity stay 0,
  grounded stays true, and `jump` is ignored; every existing prediction test passes unchanged.
- **Gravity does not wait for input.** The clock, rule 1, the hold window, the history
  comparison, replay and smoothing are the same code for both models. The one addition: on a
  base tick that neither an input nor the hold steps, an *airborne* body still takes one motor
  step with no horizontal input, so a jump keeps rising and falling between keypresses. That
  passive step stamps the last-moved tick like a held step, so an input arriving later on the
  same tick re-takes the tick's single step (rule 1) rather than adding a second.
- **Under the motor a step always happens.** `CharacterMotor.Step` integrates gravity even for a
  stop or a refused vector, so the "refused input rolls back to the tick start" rule of the planar
  path becomes "the tick's step is the motor's step with that input".
- **Grounded is derived on reconcile.** A snapshot carries position and `vel_z`, not the flag:
  zero vertical velocity with the feet within 1 mm of `MapGeometry.SupportHeight` is standing,
  anything else is airborne. The `Vec2` overloads keep the predicted height and vertical state.
- **The geometry must be the server's.** A flat prediction of a hilly map is corrected on every
  step. `MapGeometry.Flat(settings.Bounds)` is the default and is exactly the protocol 2 world.
- `Position3.X/Y` always equal `Position.X/Y`; the render offset and the in-step spread gain a
  vertical component. `LastCorrection` is the 3D distance when height changed, the planar one
  otherwise.

### Projectile prediction: `ProjectilePredictor` (protocol 3, ADR-29)

Predicts the local player's own skillshots from the button press until the server's projectile
entity with the same `spawn_seq` appears, then hands over:

```csharp
var projectiles = new ProjectilePredictor(tickRate, mapGeometry);

uint seq = projectiles.Fire(origin, aimPoint, speed, radius, range); // 0 = refused, send nothing
input.SpawnSeq = seq; input.AimX = aimPoint.X; /* ... */
session.SendInput(input);

projectiles.Advance(Time.deltaTime);              // whole server ticks, ProjectileLogic.Step
client.SnapshotReceived += s => projectiles.ApplySnapshot(s);
projectiles.HandedOver += (predicted, entityId) => { /* swap visuals */ };
projectiles.Unconfirmed += predicted => { /* server never claimed it */ };
```

- Spawn and flight are `ProjectileLogic.Spawn`/`Step` over the same geometry, one step per server
  tick, so the path matches the server's wherever the inputs agree. The origin cannot match
  exactly — the server launches from the caster's *authoritative* position — so a small offset at
  handover is normal and is the game's to blend.
- The server sends `spawn_seq` only to the owner's connection; any entity carrying one this
  predictor issued is the authoritative copy. Seqs start at 1 and skip 0 on wrap.
- A prediction nobody claims (cast refused, or the projectile lived less than a snapshot
  interval) is dropped after `HandoverTimeoutSeconds` (1 s) and reported, never kept.
- Hits are not predicted: impact is `PROJECTILE_HIT` and damage is `DAMAGE`, both from the server.

### Predicted projectile tracking: engine-neutral lifecycle

`ProjectilePredictor` owns the simulation. It does not own a view. The lifecycle of a predicted
shot on screen lives in plain C# under `Runtime/Presentation/Projectiles/`, so a GameObject view
and a DOTS entity follow the same rules.

`PredictedProjectileTracker` turns the set of predictions the predictor holds each frame into
callbacks on an `IPredictedProjectileSink`:

| Callback | When |
|---|---|
| `OnBegin(spawnSeq)` | The prediction is held for the first time. A view is created here. |
| `OnUpdate(spawnSeq)` | The prediction is still held. The view is moved here. |
| `OnEnd(spawnSeq, reason, entityId)` | The prediction is no longer held. The view is released here. |

The sink reads the prediction's data (position, velocity, radius) from the predictor by
`spawnSeq`. The tracker reports identity and lifecycle only. It references no prediction type,
no `UnityEngine` type and no `Unity.Entities` type.

A caller runs one frame in this order:

```csharp
tracker.BeginFrame();
predictor.GetProjectiles(list);
foreach (var p in list) tracker.Hold(p.SpawnSeq);                            // new: OnBegin, known: OnUpdate
// from the predictor's events, usually raised in the same frame:
//   HandedOver  -> tracker.MarkHandedOver(p.SpawnSeq, entityId)
//   Unconfirmed -> tracker.MarkUnconfirmed(p.SpawnSeq)
tracker.EndFrame();                                                          // OnEnd for every sequence not held
```

A prediction ends in one of four states. `PredictedProjectileEndReason` names them:

| Reason | Meaning | What the view should do |
|---|---|---|
| `HandedOver` | The server's projectile entity with the same `spawn_seq` arrived. `entityId` is that entity. | Continue the visual on the entity's own view. Do not let it vanish. |
| `Unconfirmed` | The server never claimed the shot within `HandoverTimeoutSeconds`. `entityId` is null. | Fade or drop the view. Nothing replaces it. |
| `Removed` | The prediction left the held set and nothing said why (expired, or dropped by a predictor reset). | Drop the view. |
| `Reset` | `tracker.Clear()` ran: a session boundary, a reconnect or a teardown. | Drop the view. |

Rules the tracker keeps:

- **A mark targets an earlier frame.** The predictor usually raises `HandedOver` on the frame the
  prediction left the held set. `MarkHandedOver` and `MarkUnconfirmed` therefore apply to a
  sequence tracked from an earlier frame. A mark for a sequence the tracker does not track returns
  false and is ignored: that prediction never had a view.
- **Holding a marked sequence again withdraws the mark.** When both marks are set, the later one
  wins.
- **Every sequence ends exactly once.** `OnEnd` may call `Clear` or `EndFrame`. An entry is removed
  before its `OnEnd` runs, so a nested call ends the rest and the outer call skips them. `Hold`,
  `Mark*` and `BeginFrame` from `OnEnd` are not supported.
- **Clear at a session boundary.** The predictor restarts `spawn_seq` at 1 on `Reset`. Call
  `tracker.Clear()` (on the GameObject path, `PredictedProjectileViews.Clear()`) together with
  `ProjectilePredictor.Reset()`. Without it, a shot fired before the next frame reads as an update
  of the old view with the same sequence.
- **No allocation in steady state.** Storage is reused once the number of tracked predictions has
  reached its peak.

The GameObject adapter is `PredictedProjectileViews` (`Cuvara.Netcode.GameObjects.Projectiles`).
It implements `IPredictedProjectileSink`, takes views from a `GameObjectViewPool` (`Prewarm` makes a
shot cost one `SetActive(true)` and no `Instantiate`), and subscribes to `HandedOver` and
`Unconfirmed`. Call `Sync()` once per frame after the predictor advanced. It raises
`Ended(PredictedProjectileEnd)` after the view went back to the pool. The event carries the reason,
the entity id for a handover, the last drawn position and `HadView`. When the pool refuses a view
(the prefab does not resolve, or the admission budget is full), the shot is tracked without a view,
counted in `RejectedCount`, and still ends with an event whose `HadView` is false.

Two different positions meet at a handover. The predicted view is drawn at
`PredictedProjectile.RenderPosition`, at the present. The authoritative entity is drawn by
extrapolation (see [INTERPOLATION.md](INTERPOLATION.md#replicated-projectiles-are-extrapolated-not-interpolated)),
also at the present. The two paths agree up to the small origin offset described above. The
`Ended` event's last position lets a game blend instead of snapping. `com.cuvara.dots` does not use
the tracker yet. Moving it onto the shared tracker is the planned follow-up in the
[decision record](decisions/0001-presentation-contract.md).

### How the presenter consumes local prediction

Both adapters consume the same predictor with the same calls. The GameObject path runs them from
`WorldPresenter`. The DOTS path runs them from `LocalPredictionSystem` and the client's session
bridge.

`WorldPresenter.Frame(deltaSeconds)` is the frame driver of the GameObject path. It runs, in order:

1. **Session gate.** When the session object is new, run `BeginSession` before the feed:
   `WorldViewBinder.Reset()`, `LocalMovePredictor.Reset()`, `UseServerProtocol(session.ServerProtocolVersion)`,
   `UseServerTickRate(session.TickRate)`, then the `SessionBegan` event. The protocol and tick rate
   are chosen per join, before the first reconcile. A change of either resets the predictor, so
   choosing them later would throw away the first reconcile's seed. `SessionBegan` runs last, so a
   handler that calls `SetMapGeometry` is not undone.
2. **Input.** `InputEgress.Step` samples the input, sends it, calls `RecordInput` and
   `NoteInputSent`. It runs before the binder tick. The input is stamped with the render tick the
   player was looking at, and the predictor records it before the frame's reconcile replays the
   pending inputs.
3. **Binder feed.** `WorldViewBinder.Tick(world, userId)` reconciles on a new snapshot.
4. **Frame advance.** `WorldViewBinder.AdvanceFrame(deltaSeconds)` calls `predictor.Advance` and
   draws the local player at the predicted position, with Z from `Position3`. It runs last, so the
   position drawn is this frame's prediction and not the snapshot's.
5. **Reconnect.** The session's `Reconnected` event runs the same gate. A session is begun exactly
   once, whether the frame check or the event sees the new session object first.

The predictor passed to `WorldPresenter` must be the one the binder was built with. With two
predictors, one records inputs and is never reconciled, and the other reconciles an empty history.

The predicted position reaches the transform through `ITransformSink.SetPosition(id, x, y, z)`,
like a remote entity. The view that writes the sink is the engine-neutral `TransformSinkView`, for
an adapter that wraps an inner view around an `ITransformSink`, or `NetworkEntityViews` on the
GameObject path, which writes the sink itself. The facing and the action come from the last
snapshot and are not predicted. The local player pays none of the interpolation delay.

`SessionResetGate<TSession>` is the once-per-session-object rule. It is plain C# with no engine
type, so any adapter can use it for the same boundary.

### Which history entry a snapshot describes: `ack_applied_tick` (0.46.1)

The reconcile compares the snapshot with the predictor's own **history** -- where it thought
the player was at the tick the snapshot describes -- and moves the prediction by the
difference. Before 0.46.1 it looked that entry up at the snapshot's own tick number `T`. That
is the wrong entry:

- The server applies an input on the tick whose **input drain** accepts it, not on the tick
  the client was at when it recorded it. The client runs ahead by its lead, so an input
  recorded on client base tick `B` is applied on server tick `P`, and the two tick lines are
  offset by `B - P` -- about the lead minus one, plus whatever skew the clock steering has not
  removed.
- The snapshot at server tick `T` therefore matches the client's history at
  `T + (B - P)`, not at `T`. Every tick of that offset came back as a correction: about
  0.0033 units per tick of offset per reconcile on a curve, and a whole step at every start
  and stop -- the rubber-banding.

The server now says which tick applied the acknowledged input: `SnapshotMessage` field 7,
`ack_applied_tick` (protocol 3 servers only; the server's `docs/API.md`, *Reconciliation*, is
normative). It travels as `SnapshotMessage.AckAppliedTick` -> `ResolvedSnapshot.AckAppliedTick`
-> `WorldState.AckAppliedTick` (kept paired with `WorldState.AckTick`), and the predictor takes
it through two new overloads:

```csharp
predictor.Reconcile(Vec2 position, long ackTick, long serverBaseTick, long ackAppliedTick);
predictor.Reconcile(Vec3 position, float velZ, long ackTick, long serverBaseTick, long ackAppliedTick);
```

`WorldViewBinder` and the DOTS `LocalPredictionSystem` (com.cuvara.dots) pass
`world.AckAppliedTick`; a consumer reconciling by hand should do the same.

**The offset is a stable one, not the pair of each acknowledgement.** `B` is the base tick
stored with the acked input; `P` is `ack_applied_tick`. But every input's pair carries a tick of
drain quantisation -- it lands somewhere inside a server tick and is drained at the next one --
so consecutive pairs differ by one tick roughly as often as not, and on a moving body moving the
comparison point by a tick moves it by a whole step. The exact-pair version was measured
*worse* than no field at all. The predictor therefore keeps the last 15 measured pairs and
compares at `T + median`, moving that offset only when fewer than a third of the window still
agree with it. What is left is real: an input whose drain landed a tick away from the shared
offset changed direction a tick early or late on the server, which is at most one step at a
start or stop and a fraction of a step on a curve.

Diagnostics: `AckTickOffset` (the offset in use), `LastMeasuredAckTickOffset` (the newest exact
pair), `AckOffsetSamples`, `AckOffsetChanges` (each change on a moving body is a one-step
correction; a steadily growing count means the clock is drifting) and `AckOffsetUnresolved`.

**No field, no change.** With `ack_applied_tick` absent or zero (a protocol 2 or older server)
the overloads behave exactly as `Reconcile(position, ackTick, serverBaseTick)` always did.

Three smaller defects were fixed beside it, on every path:

- **An input tick's history entry is re-recorded after the input.** `Advance` wrote the entry
  when the tick began; the input then stepped the tick (or rolled a held step back on a stop),
  and the history kept the stale value -- a +1/-1 step pair at every start and stop.
- **A new tick carries the unshown part of the step on screen into the render offset**, as an
  input boundary already did. It used to vanish, and the rendered position jumped forward by it
  in one frame: up to 2.3x the normal per-frame motion on a curve and 16.7x at a start or stop
  (1 ms frames), 1.3x now.
- **The clock steering has an integral term** -- see *The clock runs on the server's timebase*.

Measured on the deterministic headless harness (`Tests/Editor/PredictionHarness.cs`: the
server's per-tick rules on one clock, the predictor on another, seeded latency and jitter;
`AckAppliedTickReconcileTests` asserts these):

| Run (55 s unless noted) | 0.46.0 | 0.46.1 |
|---|---|---|
| 60.0 Hz server, 15 Hz sends, no jitter, circle: nonzero corrections | 38 | **0** |
| 59.6 Hz server, 13 Hz jittered sends, lead 6, circle: mean correction | 0.0208 | **0.0011** |
| same, start/stop: largest correction | 4 steps | **1 step** |
| same, 1 ms frames (20 s): largest frame-to-frame motion vs normal, circle / start-stop | 2.32x / 16.67x | **1.31x / 1.34x** |
| DOTS path (2-argument reconcile, no steering, before): client clock lead over the server after 55 s | 22 ticks and climbing | 2 ticks, the measured target, with `PredictionClockSteering` |

### Smoothing vs snapping

Every reconcile produces some position error:

| Error magnitude | Behaviour |
|----------------|-----------|
| Up to `LocalMovePredictor.SmoothingThreshold` (0.5 units) | Absorbed into a decaying render offset (`SmoothedCorrections`) |
| Above `SmoothingThreshold` | Offset dropped, avatar snaps to the corrected position (`Snaps`) |

The render position (`Position`) is always the simulated position plus the smoothing offset.
The offset decays by `OffsetDecayPerSecond` raised to the frame time, so the same fraction is
retired per second at any frame rate (about 99 % after 250 ms). Both values are constants on
`LocalMovePredictor`, not settings.

### After a client stall

`Advance` never simulates more than `MaxCatchUpTicks` in one frame. The rest of a long frame
is discarded (`ClampedFrames`, `DiscardedCatchUpSeconds`). The clock is then behind the
server's tick line by the discarded time. `SteerToServerTick` does not walk that gap back at
0.5 tick per snapshot. It jumps the clock onto the line (`StallResyncs`). Pending inputs,
holds and the history are kept. Ordinary jitter never triggers a jump: it needs a clamped
frame, or a clock that is behind by more than the catch-up budget.

**The backlog after the stall (0.48.0).** The snapshots the server sent during the stall are
not always all there when it ends. Before 0.48.0 the KCP receive loop read one datagram per
frame, and a network can also deliver late and then in a burst. The live client applied the
backlog of a 2 s stall oldest first, about one snapshot every 10 ms over 300 ms (rpg-factory
testlab S13). The jump was then decided against the oldest, stale snapshot. The clock fell
behind the backlog as it kept arriving, and the jump fired again and again, 6 to 15 corrections
of 16 ticks each. `PredictionClockSteering.OnSnapshot` now classifies each snapshot by its
arrival gap against its tick gap at the advertised rate (band 0.5x to 2x):

| Delivery | What is done | Counter |
|---|---|---|
| **Late** (above the band) | steered to its tick plus the delay times the rate: the server's tick now. After a stall this is the first snapshot read, so the jump happens there, once. Not measured: its age is the delivery stall, not the route | `LateSnapshots` |
| **Bunched** behind a late one (below the band) | the backlog: not measured, not steered on, and its reconcile is skipped, because its acknowledgement maps into the ticks the clock jumped over. `TickError` is still updated | `BunchedSnapshots`, `LocalMovePredictor.BunchedReconcilesSkipped` |
| **On cadence**, or early outside such an episode (jitter) | measured and steered as before | |

`ClientHitchRecoveryTests` covers both shapes: the whole backlog handed over in the stall-end
frame, and the backlog paced at 10 ms with the frame delta capped at 0.333 s, as Unity caps
`Time.deltaTime`.

**The stall-end input (0.48.0).** The client records a frame's input before the frame's
snapshot is steered on (`DotsWorldBridge.Update` runs before `LocalPredictionSystem`). In the
frame that ends a stall, that input is stamped on the old tick line. A forward jump therefore
moves every input recorded since the last `Advance`, together with the hold and tick-start
markers it set, onto the new line (`RestampedInputs`). Without that, the first reconcile
replayed the input from a whole stall back, and the next one took the overshoot back: two
corrections per stall (S13 run uwrf). `PredictionHarness.InputBeforeSnapshot` runs the harness
in the client's order.

**The snapshot is used one frame late.** The client reconciles a snapshot one frame after the
transport applied it. The jump can therefore come one `Advance` after the stall frame's input. The
restamp is deferred to the next reconcile. It covers the last two `Advance` windows and the stall
tick or the one before it, and it skips inputs that reconcile's snapshot acknowledges
(`PredictionHarness.SnapshotsVisibleNextFrame`). After a clamped frame, any clock error beyond 2
ticks is jumped. The 8-tick steering band is for jitter, and a stall slightly longer than the
clamp left the clock 7 to 8 ticks behind.

**The stall frame's own input (live trace replay, 0.48.0).** In the client, the frame that ends a
stall records its input and then calls `Advance` with the stall as its delta. The clamp then runs
15 ticks after an input that was really sampled at the end of them. A clamped `Advance` therefore
moves the inputs recorded since the previous `Advance` to the clamp's end tick
(`InputsMovedToClampEnd`), where the next jump's restamp finds them. This was found and verified by
replaying recorded live traces (`LiveTraceReplayTests`, `Tests/Editor/Fixtures/S13Traces`), not by a
model of the frame order.

**Unity's late `deltaTime`.** `Time.deltaTime` reports the previous frame. A stall inside a
frame therefore reaches `Advance` one frame after the jump made in it. The jump credit lasts for
two `Advance` calls, so that next frame does not simulate the stall a second time
(`JumpCreditSpentSeconds`). `PredictionHarness.DeltaTimeLagsOneFrame` models it.

## TickRateEstimator

Measures the server's tick rate and the gap between snapshot ticks from snapshot
arrivals. The server sends `tick_rate` in the join reply, and the predictor takes it through
`UseServerTickRate`. The estimator does not set the predictor's timestep. It checks the rate
(`PredictionClockSteering.PredictorRateDisagrees` reports a predictor that runs at another
rate). Its `SnapshotTickGap` sets the hold window (`SetHoldTicks`) and seeds the
interpolation clock. Its `EstimatedHz` converts the acknowledgement floor to ticks
(`AckFloorConversionHz`).

## SnapshotStalenessEstimator

Fits the client/server clock ratio from snapshot arrivals. It reports how many ppm the
client clock runs fast or slow relative to the server (`SkewPpm`). When the rate is
corroborated, `PredictionClockSteering` feeds it to the prediction clock
(`SetClockRateScale`). The interpolation clock does not use it.

**The fit is a lower envelope, not a regression.** Each epoch keeps its lowest
(least-delayed) sample. The line goes through two such anchors far apart in time. A late
sample (GC pause, radio wake, a server stall) cannot pull the line, because it is never the
lowest of its epoch.

A fitted rate outside `MinimumSkew`..`MaximumSkew` (0.75..1.33) is refused and counted
(`FitsRefused`). The development machine measured +110,000 ppm (host `CLOCK_REALTIME`
running 11 % fast against `CLOCK_MONOTONIC`), which silently disabled the fit until 0.23.0
added the bounds and the probe scene.

### The warm-up window, and why the reading is offered in two strengths

A rate is a slope, and a slope over a short baseline is mostly the noise of its two
endpoints, so `IsUsable` — "a line has been fitted" — cannot turn true early and
deliberately does not. Two consecutive `EpochSeconds` epochs cannot span the
`MinimumBaselineSeconds` a fit needs, so against a 15 Hz snapshot stream **the first
fit lands 8.2 s after join**.

For those eight seconds `WorldViewBinder.TargetLeadTicks()` used to fall back to a
derived figure of one snapshot interval. On localhost that is **4 base ticks against
a real age of 0.06**. The lead is not a diagnostic — the clock is steered onto it — so
a four-tick error there means a tick number stops naming the same moment on the two
sides, and `LocalMovePredictor.Reconcile`'s history path, which indexes the client's
own history by the *server's* tick number, reports the whole of it as a positional
correction of **0.3333 world units (4.00 steps at speed 5 / 60 Hz)** at every start
and every stop, for the first eight seconds of every session. A live measurement read
162 reconciles, 36 corrections, max 4.00 steps, with both sides agreeing on 60 Hz and
every other counter clean — which reads as a tick-rate mismatch and is not one.

The **age**, unlike the rate, does not need a long baseline: over a few seconds the
lower envelope's slope is one to within a few hundred ppm, which is 0.02 base ticks
over ten seconds against the four it replaces. So `StalenessTicks` is also offered
*provisionally*, from `MinimumProvisionalSamples` snapshots (~0.2 s) onward, as the
height above a running unit-rate floor. `HasEstimate` is true for either strength;
`IsUsable` still means only "fitted".

**The provisional reading is trusted downwards only.** An unfitted rate drifts the
residual upward — a 10% client/server clock ratio would read as tens of
ticks of "age" inside the warm-up — so the binder takes `min(provisional, derived)`.
Below the derived figure the reading is evidence; above it, it is drift. That makes
the warm-up lead never worse than the old fallback and, on the measured localhost
case, four ticks better.

**What this does not fix.** Two free-running 60 Hz clocks disagree about which tick a
motion transition lands on by plus or minus one, so a start or a stop still costs a
correction of up to one step (0.0833 units). That is quantisation, not disagreement,
and no lead can remove it. A measurement that expects corrections to be rare across
many start/stop transitions is measuring it.

### The clock runs on the server's timebase

`SteerToServerTick` corrects the base-tick clock's **phase**. Until 0.46.1 it was proportional
only (gain 0.1, called once per snapshot), and a constant **rate** difference is not something a
proportional loop can remove — it settles at a standing offset instead:

```
standing tick error  =  drift / (gain x snapshotHz)
                     =  (clockRatio - 1) x baseHz / (0.1 x snapshotHz)
```

At 60/15 that is `drift / 1.5`, so a client clock 9% fast sits 3.6 base ticks ahead of the
server forever. Because `Reconcile` compares at the snapshot's own tick *number*, an offset
of n ticks makes the two sides label different moments with the same number and the whole of
it is returned as position — a correction at every start and stop.

So the rate is corrected separately, and by feed-forward rather than by an integrator:
`SnapshotStalenessEstimator` already fits it (`SkewPpm`), and `WorldViewBinder` hands it to
`LocalMovePredictor.SetClockRateScale` before each steer. Only when the line is **fitted** —
the provisional warm-up reading carries no rate at all — and only within the reciprocals of
the estimator's own skew bounds, outside which a value is refused rather than clamped and
counted in `RefusedClockRateScales`.

A ratio near 1.10 is not exotic: it is the Windows performance counter against the Linux
clock the server ticks on, and it is what the development machine measures.

**Most sessions never corroborate a rate**, though, and a server running 0.7% slow (59.6 Hz)
left the proportional loop about one tick off for the whole session. Since 0.46.1 the steering
also has an **integral term**: it integrates the same integer tick error the proportional term
acts on (so a clock already in step is left exactly where it is), only while the proportional
term is not saturated and the error is within 8 ticks (anti-windup), with a gain of 0.002 per
call and a contribution clamped to 0.5 ticks per call. The loop's poles are real (z ~ 0.97 and
0.92): overdamped. Every ratio from 1.02 to 1.103 now settles at zero tick error without the
fed-forward rate (`PredictionClockRateTests`), where the proportional loop alone sat 0.8 to 4.1
ticks off. `SteerIntegralTicks` reads what it has learned.

### `PredictionClockSteering`: the same steering outside the binder (0.46.1)

The measuring and steering half of `WorldViewBinder` -- `TickRate`, `Staleness`, `AckLatency`,
`RoundTripMs`, the acknowledgement-floor conversion, the corroborated rate feed-forward and the
measured `TargetLeadTicks` -- now lives in `PredictionClockSteering`, unchanged, and the binder
forwards to it (`WorldViewBinder.ClockSteering`). A consumer that drives a predictor without the
binder (the DOTS `LocalPredictionSystem`) steers with the same code:

```csharp
var steering = new PredictionClockSteering(predictor);

// beside every RecordInput, same tick, same clock as below:
steering.NoteInputSent(inputTick, nowSeconds);

// once per NEW snapshot, before reconciling:
steering.SampleTickRate(world.Tick, nowSeconds);
steering.OnSnapshot(predictor, world.Tick, world.AckTick, nowSeconds);
predictor.Reconcile(position, world.AckTick, world.Tick, world.AckAppliedTick);

// on a session boundary (reconnect, map transfer), with predictor.Reset():
steering.Reset();
```

`Reset()` forgets the session: `TickRate`, `Staleness`, `AckLatency` (its sent-input timestamps
and floor), the advertised tick rate and `RoundTripMs`. Kept, the new session's acknowledgements
are timed against the old session's sends and its lead carries the old route's floor. The
lifetime counter `AckFloorRateFallbacks` is kept. `WorldViewBinder.Reset()` calls it.

### The lead must cover the pipeline, not just the snapshot's age

The client applies an input at its **own** tick T. The server applies it at the tick its
packet is drained on — `InputHandler` uses the stamped tick only for ordering and the ack,
never to place the step in time. So the two label the same input with the same tick number
only if the client's clock leads the server's by the uplink delay. Steering to
`snapshotTick + lead` puts the client `lead - age` ticks ahead of the server, so:

```
required lead  =  uplink  +  snapshot age
residual correction (steps)  =  1  +  (uplink + age - lead)
```

where the 1 is the ±1 base tick two free-running clocks cost at a transition.

**Neither term is visible to `SnapshotStalenessEstimator`.** It fits a *lower envelope*, so
it reports only the variable delay above the floor; the constant part is absorbed into the
fitted offset along with the clocks' origins. `StalenessTicks` reads ~0.02 whether the
pipeline constant is 0 or 2 ticks, and the steering error reads 0 throughout. That is why a
residual here survives with every other counter clean.

`TargetLeadTicks` therefore takes the constant from the caller, as `RoundTripMs * 0.5`. Set
`binder.RoundTripMs` every frame — `DOTSNetworkBridge` does — or that term is zero. Be aware
that the heartbeat round trip measures the **socket**, not the server's staged snapshot write
or the input drain quantisation, so it under-reports the constant: on localhost it is ~1 ms
where the missing term measures ~17 ms.

`AckLatencyEstimator` measures the constant properly. The client knows when it sent input
tick N and when it first saw a snapshot with `ack_tick >= N`; that interval is
`uplink + wait for the next snapshot + age`, the wait is what varies, and its **low quantile**
converges on `uplink + age` — the exact quantity, no new wire traffic.

It is a quantile and not a minimum, and that distinction was bought with a defect. The
minimum-filter argument the staleness estimator makes — a mean would measure the jitter sitting
on top of the floor — holds when the observations are a constant plus a sweeping wait. It does
not hold when the constant itself has a loaded and an unloaded mode, and under load it has
exactly that: a loaded run measured 23 ms typical with a p90 of 32, and an extremum over ~140
observations found the two or three that had caught a gather immediately and reported **0.17
base ticks while the same wire measured 1.54**. A tenth-percentile floor keeps the argument —
still far below the mean, so stalls above it are still ignored — and cannot be defined by one
lucky observation. See `AckLatencyEstimator.FloorPercentile`. Call `WorldViewBinder.NoteInputSent(tick)`
beside `LocalMovePredictor.RecordInput`, or the estimator only has one end of the interval and
offers nothing.

### The lead arithmetic, in full

```
lead = age                                  Staleness: fitted line, provisional, or gap
     + (HasEstimate ? ConservativeFloorTicks : rttTicks * 0.5)
ceiling = SnapshotTickGap * 2 + rttTicks + ceil(ConservativeFloorTicks)
TargetLeadTicks = min(round(lead), ceiling)
```

Three things about that are load-bearing and were each got wrong once.

**The floor displaces the round trip, it is not added to it.** They measure the same pipeline
by different means, so adding them counts it twice. The floor wins because it times the real
path end to end — the input drain, the server's staged snapshot write, the wire, the wait for a
client frame — while the heartbeat round trip sees none of the staging and half of it is not the
quantity anyway. A consumer that supplies `RoundTripMs` and never calls `NoteInputSent` keeps
exactly the behaviour it had before the estimator existed.

**`rttTicks` is computed whether or not there is a floor.** It used to live on the `else`
branch, so a floor appearing removed the round trip from the *ceiling* too. A clamp that
tightens because a measurement arrived is a second, accidental steer — and, with the
truncation below, it is the whole explanation for the clock error moving from −1 to −2/−4 the
first time this estimator was wired in. Nothing was steering on the floor; the round trip had
simply stopped steering.

**The contribution is fractional, biased low by its own measurement uncertainty.** The bias is
not optional: an over-lead pushes the client past the server, which is the original defect
arriving from the other side. But the first attempt produced it with `Math.Floor` on whole base
ticks, and that is a guard which fires as a total loss — the two live readings were 0.14 and
0.68 base ticks and both truncated to zero, so the estimator contributed nothing in exactly the
regime it exists for. A sub-tick deficit is not a sub-tick problem either: the tick *label* is
an integer, so a lead 0.68 ticks short carries the wrong tick number for most of every tick and
the reconcile returns a whole step for it. `ConservativeFloorTicks` keeps the bias and puts it
where the bias actually is — `FloorSeconds - FloorPercentile * slope`, with `slope` the ladder
fitted through six quantiles of the run's own observations.

**The subtracted term is the statistic's construction bias, not the unswept remainder.** One
observation is `constant + wait` and the wait sweeps a snapshot interval, so the quantiles are
affine in `q` and the tenth percentile sits `0.1 · S` above the constant *by construction* — on
every clean run, contamination or not. Live across eight arms at two snapshot rates the reported
floor tracked `intercept + 0.1 × slope` to two decimals (`0.16 + 0.207 = 0.37` against 0.37
measured at 30 Hz), against a true pipeline constant of 0.14–0.28 base ticks. Because the slope
is measured per run rather than assumed from a configured rate, the correction follows the link.

This replaces a subtraction of `UnsweptSeconds` (≈ `S / phases`), which was a different quantity
that merely resembled the bias at the two cadences this package ships; see the CHANGELOG for the
sign-flip arithmetic that retired it. `UnsweptSeconds` remains as a diagnostic.

**When the ladder is not straight the contribution is zero, and the substitution is visible.**
The affine model is what predicts the bias, so a distribution it does not describe is refused
rather than corrected by a slope that means nothing. `FloorCorrectionApplied` carries the state,
`FloorCorrectionRefusals` counts it, `FloorBiasTicks` is what was subtracted and
`LadderSlopeTicks` / `LadderWorstResidualTicks` are the evidence it was fitted from. A silent
zero here reads identically to "the link is instant" in every other counter, which is why none
of it is silent.

### What makes a floor safe to steer on

- **No provisional reading.** This term *adds* lead. Staleness can offer a provisional figure
  because it can be clamped downward onto one already in use; there is no equivalent safe
  direction here, so nothing is offered until `MinimumSamples` observations have been folded in.
- **The sweep is verified, not assumed.** A client sending at the world rate sends at exactly
  the snapshot rate. If the two stay in phase, every observation carries the same fixed wait and
  the minimum reads high by up to a whole interval. A floor is offered only once the
  observations span `MinimumSweepFraction` of a snapshot interval, that interval measured as the
  smallest gap between acknowledgements.
- **Only the newest input an acknowledgement retires is timed.** An older input waited for an
  acknowledgement a *later* one had already earned. Folding those in cannot lower the floor — a
  minimum is monotone — but it stretches the observed span by however far the send cadence runs
  ahead of the acknowledgement cadence, and the span is the entire evidence the sweep check
  rests on. A client sending four inputs per snapshot in phase read "swept" on that alone.
  Superseded observations are drained and counted as `Superseded`.
- **Out-of-band observations are refused, not clamped.** Past `MaximumFloorSeconds` an
  observation is a stall, a reconnect or a suspended process, none of which describe a steady
  pipeline. A clamped bad observation is still wrong and now looks plausible.

### Reading the two ACK FLOOR lines

`PredictionLatencyMeasurement` prints both, and they are **not** the same statistic:

| Line | What it is |
|---|---|
| `ACK FLOOR (harness)` | the smallest input→ack seen across the ~20 *sample* inputs, one per sample iteration. An upper bound on `uplink + age`. |
| `ACK FLOOR (estimator)` | the estimator's tenth-percentile floor over every observation, sample and settle inputs alike — several times as many, at a different phase against the snapshot cadence. |

So the estimator's line is expected to sit **at or a little below** the harness's, in *both* an
idle and a loaded context — and the pair diverging is the signal to read first. Two ways it has
actually diverged, each with its own counter beside it:

- the estimator far **below** the harness (0.17 against 1.54): either a rare best-case defining
  the floor, which `FloorPercentile` now prevents, or acknowledgements from a session the server
  has not reaped, which `ack floor ack-ahead` names;
- the estimator **above** the harness: a phase lock, in which case nothing should be offered at
  all and `ACK FLOOR (estimator) … NOT OFFERED` is what prints.

### Reading the diagnostics: what a zero means here

Several counters in this system return **0** both when the quantity is genuinely zero and when
it was never measured, and every prediction defect found so far has hidden behind one of them
at some point.

| Reading | Means "all is well" | Also means |
|---|---|---|
| `clock rate difference 0 ppm` | the two clocks agree | **no line was ever fitted** — check `staleness fit` |
| `clock error 0` | the clock is in step | **the predictor is off**, so the steer never ran |
| `ACK FLOOR (estimator) 0.00` | — | not offered: too few observations, or the wait never swept |
| `tick rate ... (agrees)` | the rates match | they differ by up to 15%, which is the tolerance |
| `max correction 0.0000` | prediction and server agree | nothing moved, so nothing could disagree |

The rule that follows: **never read a zero as evidence without the counter beside it that says a
measurement happened.** `staleness fit` prints fits/refused/baseline for that reason, the
wire-rate gap prints as a percentage rather than a verdict, and the clock error prints a band
rather than a latched sample. A run that failed to measure and a run that measured agreement
must not print the same thing.

### The fitted rate, and the assumption underneath it

`SnapshotStalenessEstimator` fits the server's clock to the client's — offset *and rate* — by
drawing a line through two anchors, each the lowest sample of its epoch. The rate is fed to the
base-tick clock through `LocalMovePredictor.SetClockRateScale`, which is what stops the
proportional steer drooping against a real clock difference.

**That line is a rate only if the minimum achievable delay is the same at both anchors.** It is
the whole of the envelope argument and it is not free: if the delay floor rises between them — a
starved frame loop, a machine that got busy — the later anchor sits above the true line and the
slope absorbs the displacement as rate. The same machine measured minutes apart read 220 ppm
idle and **90 636 ppm** inside a loaded test suite; over the 4 s minimum baseline that is a floor
step of 362 ms, and the client ran its clock 8.3% slow on the strength of it.

The discriminator is baseline, not magnitude. A rate reads the same over any span; a floor step
fakes `step / baseline` and halves when the baseline doubles. So `RateCorroborated` is true only
once the reading has reproduced over a **doubled** baseline, and only then does the rate reach
the clock. Comparing consecutive fits does not work — a decay's change between neighbours falls
under any fixed tolerance once the baseline is long enough, and a 300 ms step self-corroborates
at about 25 s on a reading still 12 000 ppm wrong.

**One gate, not two, and the first attempt got that wrong.** The rate was gated on
`RateCorroborated` and the age left on `IsUsable`, reasoning that a wrong slope perturbs a
residual only slightly while it perturbs a clock rate forever. That argument is about the
*slope*; the age is the *height above a line the slope tilts*, and the envelope's intercept is
anchored to a single sample — so the same displacement moves both. Live, with the rate correctly
refused, a 51 225 ppm fit over a 6.1 s baseline still drove the age to 5.24 base ticks against a
true idle 0.06 and the lead to 6. An uncorroborated fit now sends the age down the **provisional**
path too: unit rate, a running floor, no slope, and clamped by the caller to the snapshot gap.
`AgeIsFitted` reports which line the age is measured against — `IsUsable` only ever meant "a line
was fitted".

In the measurement report, read `rate corroborated` before `clock rate difference`. `NO` beside a
large ppm is the artefact being caught; `NO` beside a small one, early in a session, is simply a
baseline that has not doubled yet.

The DOTS sample's `[DOTSNet/health]` line follows the same rule. `skew=` is the raw fitted
reading and prints whether or not the estimator applied it, so `skewApplied=` (the rate reached
the clock, i.e. `RateCorroborated`) and `ageFitted=` (`AgeIsFitted`) print beside it, and
`uncorroborated=` / `extraordinary=` at the end of the line say which guard refused a fit. A large `skew=`
beside `skewApplied=0` is a refused fit, not a clock running off-rate (Cuvara/Netcode#174).

### Reading a correction figure

Size a correction by the tick rate **measured off the wire**, never by the one the client
believes it is predicting at: a client on the wrong rate sizes its own yardstick by that
same wrong rate, so four real ticks of error print as "1.00 steps" and look healthy.
`PredictionLatencyMeasurement` exposes both as `ExpectedStepFromWire` and `ExpectedStep`
and prints them on adjacent lines for exactly this reason.

Then read the magnitude, not the count. `LocalMovePredictor.SmoothedCorrections`
increments on *any* nonzero error, so on a stimulus of N start/stop transitions it lands
near N however correct both sides are — it is a floor, not a fault. What separates the
causes is how big each correction is:

| Max correction | Meaning |
|---|---|
| ~1 step | the ±1 base tick two free-running clocks cost at a transition. The floor. |
| ~`SnapshotTickGap` steps (4 at 60/15) | the prediction clock is steered to the wrong offset — compare `TARGET LEAD` against `SNAPSHOT AGE` |
| ~1 + ACK FLOOR steps | the pipeline constant above — the lead is not covering uplink + age |
| a ratio of the two rates | a genuine tick-rate mismatch; `TickRateEstimator.Disagrees` should be true as well |
| `clock error` steps, with `clock rate difference` large | proportional droop against a clock-rate difference — check `clock rate correction` is not 1.0 |

### `replayed steps 0` — what this section used to say, and why it was wrong

It said: *`replayed steps 0` is a **healthy** reading, not an open loop: the history path is
the accurate one and replaying is its fallback, so a client whose clock tracks the server
hits the history every time and replays nothing.* Half of that is still true — a client in
step does hit the history every time — but the conclusion drawn from it was wrong, and wrong
in the direction that hides the worst case.

A reconcile has **three** outcomes, not two:

| Outcome | Counter | What the prediction does |
|---|---|---|
| **hit** | `HistoryHits` | compared at the snapshot's own tick; moved by the disagreement alone |
| **replay** | `ReplayedSteps` | rewound to the server's answer, then rebuilt forward over the ticks it has not seen |
| **adopt** | `Adoptions` | replaced by the server's answer outright — the whole prediction lead discarded |

Replaying is not the only thing a miss can do. When the history misses *and* there is
nothing outstanding to replay — an empty pending buffer, and a snapshot tick that is not
behind the client's clock, so the held-forward path of #53 does not fire either — the
predictor takes the server's position wholesale. That is the largest correction it can make,
and until `LocalMovePredictor.Adoptions` existed it moved **no counter at all**: not
`ReplayedSteps`, not `HistoryHits`, not `Snaps` in any way you could attribute. The only
reading that changed was `HistoryMisses`, documented as "fell back to replaying" — which is
precisely what did not happen.

It was measured. A live run reporting `reconciles from history 115 hit, 34 missed` reported
`replayed steps 2`. Thirty-two corrections had been absorbed silently, under a paragraph
telling the reader the number was fine.

So the corrected rule:

> `replayed steps 0` is healthy **only when `reconciles from history` shows zero misses.**
> With misses present, read `adopted wholesale` before drawing any conclusion from it: that
> line, not this one, says whether the misses rebuilt the lead or threw it away.

A nonzero `Adoptions` is not a disagreement about position — it says the client's clock has
not reached the tick the snapshot describes, so the history cannot answer for a moment the
client has not lived through. Read it against `TARGET LEAD` and `SNAPSHOT AGE`, not against
the correction magnitudes in the table above.

The `[Measure]` block prints `SNAPSHOT AGE measured`, `TARGET LEAD in use`, `snapshot gap
measured` and `clock error (last steer)` for every run, prediction-OFF included, because
the first three are properties of the binder and the link rather than of the predictor —
so the two columns are comparable and a difference between them is itself a finding.

## PredictionSettings

`new PredictionSettings(tickRate, speed, bounds)`, or `PredictionSettings.FromServer(...)`.

| Field | Purpose |
|-------|---------|
| `TickRate` | Base tick rate the predictor integrates at. 0 builds a refusing predictor. `UseServerTickRate` replaces it after the join. |
| `Speed` | Fallback speed until a snapshot carries one (`SetServerSpeed`) |
| `Bounds` | Map bounds, clamped exactly as the server clamps them |
| `TickRateIsFallback` | True when the rate was not the server's own |

The smoothing threshold (0.5 units), the decay (`OffsetDecayPerSecond`) and the input
buffer (`Capacity`, 128 unacknowledged inputs) are constants on `LocalMovePredictor`.

## Debugging

### Replaying a live session: the call trace (0.48.0)

The predictor is deterministic given its calls. The server's half (snapshots and
acknowledgements) does not depend on what the client predicted. A recorded call sequence
therefore replays a live session exactly, and a fix can be judged against what the client really
did, not against a model of its frame order.

```csharp
PredictorTraceSink sink = (in PredictorTraceEvent e) => { sb.Clear(); e.AppendJson(sb); writer.WriteLine(sb); };
predictor.Trace = sink;   // every call, with its arguments, plus each reconcile's outcome
steering.Trace = sink;    // OnSnapshot begin/end, NoteInputSent, SampleTickRate, RoundTripMs, Reset

// Headless, later:
var replayer = new PredictorTraceReplayer(new LocalMovePredictor(sameSettings)) { Geometry = sameMap };
foreach (var line in File.ReadLines(path))
    if (PredictorTraceEvent.TryParseJson(line, out var e)) replayer.Apply(in e);
```

- **What the trace does not hold:**
  - the `PredictionSettings` the predictor was built with (tick rate, speed, bounds);
  - the map geometry, which is recorded only as "a geometry was set".
  - Record both next to the trace.
- **Modes:**
  - `ReplaySteering = false` replays the predictor's own calls, the steering's effects included.
  - `true` replays the steering's inputs and lets the steering decide again.
- **Cost:** off, a null check per call. On, one struct per call, passed by reference: formatting
  and storage are the sink's.
- **Tests:** `PredictorTraceTests` pins the record-then-replay identity, the on-versus-off identity,
  and the zero allocation.

The DOTS sample's HUD shows:
- `Predict … err 0.000` — the reconciliation error (should be near zero)
- `ack` — the server's acknowledged input tick
- `pending` — number of unacknowledged inputs in the replay buffer

A non-zero error that does not decay indicates a determinism divergence between
client and server — usually a float operation that rounds differently under
NativeAOT vs IL2CPP.
