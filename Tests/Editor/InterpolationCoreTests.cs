using NUnit.Framework;
using Cuvara.Netcode.Interpolation;
using Cuvara.Netcode.View;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// Pins the edges of the interpolation core — the clock, the bracketing evaluator and
    /// the ring — that <see cref="RemoteInterpolationContinuityTests"/> cannot reach.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Those four tests are integration-level: they drive a whole
    /// <see cref="WorldViewBinder"/> over a realistic stream and assert on what a player
    /// would see. That is the right shape for "is the motion smooth", and the wrong shape
    /// for "what happens when the buffer holds one sample", "what happens on the frame the
    /// ring wraps", or "can the render clock ever run backwards". Those are single-call
    /// questions about a pure function, and a stream test that happened to cover one of
    /// them would cover it by accident and stop covering it the day the stream changed.
    /// </para>
    /// <para>
    /// <b>Everything here is a direct call.</b> No binder, no view, no clock reading, no
    /// timeline — the core takes its time as a parameter, which is the whole reason it was
    /// extracted.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class InterpolationCoreTests
    {
        /// <summary>Minimal <see cref="ISampleBuffer"/> over a plain array, for direct calls.</summary>
        private readonly struct ArrayBuffer : ISampleBuffer
        {
            private readonly InterpolationSample[] _samples;

            public ArrayBuffer(params InterpolationSample[] samples)
            {
                _samples = samples;
            }

            public int Length => _samples == null ? 0 : _samples.Length;

            public InterpolationSample this[int index] => _samples[index];
        }

        private static InterpolationSample Sample(long tick, float x, float y = 0f, double receive = 0.0) =>
            new InterpolationSample { Tick = tick, X = x, Y = y, ReceiveTime = receive };

        private static InterpolationConfig Config => InterpolationConfig.Default;

        private const double Nominal = 1.0 / 15.0;

        // ---------------------------------------------------------------- the clock

        [Test]
        public void ClockStartsAFullTargetDelayBehindTheFirstTick()
        {
            var config = Config;
            var clock = new InterpolationClock();
            clock.NoteSnapshot(100, 10.0, 1, config);

            Assert.That(clock.SecondsPerTick, Is.EqualTo(Nominal).Within(1e-9),
                "with a confirmed snapshot tick gap of 1, one tick must be seeded at the " +
                "nominal snapshot interval");
            Assert.That(clock.RenderTick, Is.EqualTo(100.0 - config.TargetDelay / Nominal).Within(1e-9),
                $"the render clock must start {config.TargetDelay * 1000.0:F0} ms behind the " +
                "first tick, so the jitter buffer has something to fill; starting at the tick " +
                "would leave nothing to interpolate toward and force extrapolation from frame one");
        }

        [Test]
        public void ClockSeedsSecondsPerTickFromTheConfirmedSnapshotTickGap()
        {
            var clock = new InterpolationClock();

            // The real deployment: 60 Hz base ticks, a world snapshot every 4 of them.
            clock.NoteSnapshot(1000, 0.0, 4, Config);

            Assert.That(clock.SecondsPerTick, Is.EqualTo(Nominal / 4.0).Within(1e-9),
                "a snapshot every 4 base ticks at the nominal 15 Hz world rate means one " +
                "base tick takes a quarter of the interval; ignoring the gap — which is what " +
                "the interpolator used to do while the predictor was handed it two lines away — " +
                "makes the very first frames render at four times the right rate");
        }

        [Test]
        public void ASkippedTickDoesNotChangeTheSecondsPerTickEstimate()
        {
            var clock = new InterpolationClock();

            // Settled first: the first measurement spans InterpolationClock.FirstMeasurementSeconds.
            long tick = 1;
            for (; tick <= 8; tick++) clock.NoteSnapshot(tick, (tick - 1) * Nominal, 1, Config);
            var settled = clock.SecondsPerTick;
            Assume.That(settled, Is.EqualTo(Nominal).Within(1e-9), "precondition: measured");

            // The next snapshot never arrives; the one after turns up at its own natural time.
            clock.NoteSnapshot(tick + 1, tick * Nominal, 1, Config);

            Assert.That(clock.SecondsPerTick, Is.EqualTo(settled).Within(1e-9),
                $"the estimate moved from {settled * 1000.0:F2} ms to " +
                $"{clock.SecondsPerTick * 1000.0:F2} ms per tick because a snapshot was " +
                "dropped. It must not: the measurement is arrivalGap / tickGap, and a " +
                "doubled gap carries a doubled tick delta, so the ratio is unchanged. " +
                "Averaging arrival intervals instead is what made a dropped packet render " +
                "at 1.54x speed and then freeze");
        }

        [Test]
        public void TheFirstMeasurementReplacesTheSeedRatherThanBeingSmoothedIntoIt()
        {
            var config = Config;
            var clock = new InterpolationClock();

            // Seeded at the nominal rate, but the server is actually running at half of it. The
            // first measurement waits for InterpolationClock.FirstMeasurementSeconds, so it is
            // taken over the span from the first snapshot (here 0.27 s, two ticks).
            clock.NoteSnapshot(1, 0.0, 1, config);
            Assume.That(Nominal * 2.0 * 2.0, Is.GreaterThanOrEqualTo(InterpolationClock.FirstMeasurementSeconds));
            clock.NoteSnapshot(2, Nominal * 2.0, 1, config);
            clock.NoteSnapshot(3, Nominal * 2.0 * 2.0, 1, config);

            Assert.That(clock.SecondsPerTick, Is.EqualTo(Nominal * 2.0).Within(1e-9),
                "the seed is a guess from a nominal rate and a tick gap that may not be " +
                "confirmed yet; letting an EMA crawl away from a wrong guess means rendering " +
                "at a wrong rate for seconds after every join");

            // And thereafter it smooths.
            // 1.5x nominal: inside the band the estimate (2x nominal) accepts, not on its edge.
            clock.NoteSnapshot(4, Nominal * 2.0 * 2.0 + Nominal * 1.5, 1, config);
            var expected = Nominal * 2.0 * (1.0 - config.IntervalSmoothing) + Nominal * 1.5 * config.IntervalSmoothing;
            Assert.That(clock.SecondsPerTick, Is.EqualTo(expected).Within(1e-9),
                "after the first measurement the estimate must be smoothed, not replaced, " +
                "or one jittery arrival would set the whole render rate");
        }

        [Test]
        public void AnOutOfOrderSnapshotIsIgnored()
        {
            var clock = new InterpolationClock();
            clock.NoteSnapshot(10, 0.0, 1, Config);
            clock.NoteSnapshot(20, Nominal * 10.0, 1, Config);
            var newest = clock.NewestTick;
            var perTick = clock.SecondsPerTick;

            clock.NoteSnapshot(15, Nominal * 11.0, 1, Config);

            Assert.That(clock.NewestTick, Is.EqualTo(newest),
                "a reordered snapshot must not drag the timeline backwards — its state is " +
                "already superseded, so dropping it costs nothing and honouring it would " +
                "rewind every entity at once");
            Assert.That(clock.SecondsPerTick, Is.EqualTo(perTick).Within(1e-12),
                "and it must not be allowed to poison the rate estimate with a negative gap");
        }

        [Test]
        public void TheRenderClockNeverGoesBackwardsHoweverFarAheadItIs()
        {
            var config = Config;
            var clock = new InterpolationClock();
            clock.NoteSnapshot(1, 0.0, 1, config);

            // Drive it a long way past its target with no new snapshots at all, then keep
            // advancing. This is the pathological case: maximum negative error, sustained.
            var previous = clock.RenderTick;
            for (var i = 0; i < 400; i++)
            {
                clock.Advance(1.0 / 60.0, config);
                Assert.That(clock.RenderTick, Is.GreaterThan(previous),
                    $"the render clock stalled or reversed at frame {i} " +
                    $"({previous:F4} -> {clock.RenderTick:F4} ticks) while {previous - clock.TargetTick(config):F2} " +
                    "ticks ahead of its target. Strict monotonicity is the invariant the " +
                    "whole continuity argument rests on: the rendered position is a monotonic " +
                    "function of this clock along a fixed path, so a clock that can stop can " +
                    "stall the render and a clock that can reverse can pop it");
                previous = clock.RenderTick;
            }
        }

        [Test]
        public void TheRenderClockRateStaysInsideTheConfiguredCap()
        {
            var config = Config;
            var clock = new InterpolationClock();
            clock.NoteSnapshot(1, 0.0, 1, config);

            // Far behind its target: a big positive error asking for a big speed-up.
            clock.RenderTick -= 100.0;

            var before = clock.RenderTick;
            const double dt = 1.0 / 60.0;
            clock.Advance(dt, config);
            var ticks = clock.RenderTick - before;
            var rate = ticks / (dt / clock.SecondsPerTick);

            Assert.That(rate, Is.LessThanOrEqualTo(1.0 + config.MaxClockRateAdjust + 1e-9),
                $"the clock caught up at {rate:F3}x nominal, past the " +
                $"{1.0 + config.MaxClockRateAdjust:F2}x cap. Time dilation above about 10 % " +
                "is visible as another avatar moving unnaturally, and an uncapped catch-up " +
                "is a snap wearing a different name");
        }

        [Test]
        public void AdvanceIgnoresNonPositiveDeltasAndAnEmptyClock()
        {
            var config = Config;
            var empty = new InterpolationClock();
            empty.Advance(1.0, config);
            Assert.That(empty.RenderTick, Is.EqualTo(0.0),
                "nothing may be rendered before a single snapshot has been seen; advancing " +
                "an unseeded clock would invent a timeline out of nothing");

            var clock = new InterpolationClock();
            clock.NoteSnapshot(5, 0.0, 1, config);
            var seeded = clock.RenderTick;
            clock.Advance(0.0, config);
            clock.Advance(-1.0, config);
            Assert.That(clock.RenderTick, Is.EqualTo(seeded),
                "a zero or negative frame delta must be a no-op, not a rewind");
        }

        [Test]
        public void ResetReturnsTheClockToItsUnseededState()
        {
            var clock = new InterpolationClock();
            clock.NoteSnapshot(42, 1.0, 1, Config);
            clock.Advance(0.5, Config);
            clock.Reset();

            Assert.That(clock.HasSamples, Is.False, "a reset clock must not claim to have seen a snapshot");
            Assert.That(clock.NewestTick, Is.EqualTo(0L));
            Assert.That(clock.RenderTick, Is.EqualTo(0.0),
                "a session boundary must not leave the previous session's timeline behind — " +
                "the new session's ticks start somewhere unrelated");
        }

        // ------------------------------------------------------------- the evaluator

        [Test]
        public void AnEmptyBufferRendersNothing()
        {
            var ok = SnapshotInterpolation.EvaluateAt(new ArrayBuffer(), 10.0, Nominal, Config, out _, out _);

            Assert.That(ok, Is.False,
                "with no samples there is no honest position to draw, and returning a " +
                "default of (0, 0) would put the entity at the world origin — a teleport to " +
                "the map corner is worse than not moving it");
        }

        [Test]
        public void ASingleSampleRendersAtThatSample()
        {
            var ok = SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 3f, 4f)), 999.0, Nominal, Config, out var x, out var y);

            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(3f), "one sample is a position, not a direction — there is nothing to extrapolate along");
            Assert.That(y, Is.EqualTo(4f));
        }

        [Test]
        public void ARenderTickBeforeTheOldestSampleHoldsAtTheOldest()
        {
            var ok = SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 100f), Sample(11, 200f)), 5.0, Nominal, Config, out var x, out _);

            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(100f),
                "this is the jitter buffer filling after a join or an area-of-interest " +
                "entry: the entity has no history to have come from, so it holds at its " +
                "first known position rather than being extrapolated backwards into one it " +
                "was never in");
        }

        [Test]
        public void ARenderTickInsideASegmentLerpsByTheTickFraction()
        {
            var ok = SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 0f, 0f), Sample(11, 10f, 20f)),
                10.25, Nominal, Config, out var x, out var y);

            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(2.5f).Within(1e-4f), "a quarter of the way through the tick is a quarter of the way along the segment");
            Assert.That(y, Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void ASegmentSpanningTwoTicksIsCoveredInTwoTicksWorthOfTime()
        {
            // Tick 11's snapshot was dropped; tick 12 carries twice the distance.
            var buffer = new ArrayBuffer(Sample(10, 0f), Sample(12, 20f));

            SnapshotInterpolation.EvaluateAt(buffer, 11.0, Nominal, Config, out var half, out _);
            SnapshotInterpolation.EvaluateAt(buffer, 12.0, Nominal, Config, out var full, out _);

            Assert.That(half, Is.EqualTo(10f).Within(1e-4f),
                $"one tick into a two-tick segment must be half way along it, and it rendered " +
                $"at {half:F2} of 20. Bracketing by tick is the whole reason a skipped server " +
                "tick no longer doubles the rendered speed: the distance doubled and so did " +
                "the time allowed for it");
            Assert.That(full, Is.EqualTo(20f).Within(1e-4f));
        }

        [Test]
        public void PastTheNewestSampleMotionIsCarriedThenCapped()
        {
            var config = Config;
            var buffer = new ArrayBuffer(Sample(10, 0f), Sample(11, 10f));

            // MaxExtrapolation is 50 ms against a 66.7 ms tick: 0.75 of a tick, 7.5 units. The
            // cap is held for ExtrapolationHold (150 ms, 2.25 ticks) before it eases back, so
            // tick 13 (2 ticks past the newest) is still at the cap.
            SnapshotInterpolation.EvaluateAt(buffer, 11.5, Nominal, config, out var carried, out _);
            SnapshotInterpolation.EvaluateAt(buffer, 13.0, Nominal, config, out var capped, out _);

            Assert.That(carried, Is.EqualTo(15f).Within(1e-3f),
                "half a tick past the newest sample must carry half a segment, so a single " +
                "dropped packet does not read as a freeze");
            Assert.That(capped, Is.EqualTo(10f + 10f * (config.MaxExtrapolation / Nominal)).Within(1e-3f),
                $"extrapolation ran to {capped:F2} instead of stopping at the " +
                $"{config.MaxExtrapolation * 1000.0:F0} ms cap. Past the cap the client is " +
                "inventing motion the server never confirmed, and the further it invents the " +
                "more there is to take back");
        }

        /// <summary>
        /// Long past the newest sample the entity is back on it. An entity that stopped gets no
        /// new samples (the binder pushes none for an unchanged position), so holding at the cap
        /// forever drew every stopped entity permanently past where it stopped.
        /// </summary>
        [Test]
        public void LongPastTheNewestSample_TheExtrapolationSettlesBackOntoIt()
        {
            var config = Config;
            var buffer = new ArrayBuffer(Sample(10, 0f), Sample(11, 10f));

            SnapshotInterpolation.EvaluateAt(buffer, 99.0, Nominal, config, out var settled, out _);
            Assert.That(settled, Is.EqualTo(10f).Within(1e-4f),
                $"88 ticks past the newest sample the entity is drawn at {settled:F2}, not at the " +
                "10 the server last confirmed; a stopped entity would be drawn there forever");

            // Monotonic: from the cap back to the newest sample, never past either end.
            float previous = float.MaxValue;
            for (double tick = 11.75; tick <= 16.0; tick += 0.05)
            {
                SnapshotInterpolation.EvaluateAt(buffer, tick, Nominal, config, out var x, out _);
                Assert.That(x, Is.LessThanOrEqualTo(previous + 1e-4f), $"moved forward again at tick {tick:F2}");
                Assert.That(x, Is.InRange(10f - 1e-4f, 17.5f + 1e-4f));
                previous = x;
            }
        }

        [Test]
        public void InfiniteHold_KeepsTheOldHoldAtTheCapBehaviour()
        {
            var config = Config;
            config.ExtrapolationHold = double.PositiveInfinity;
            SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 0f), Sample(11, 10f)), 99.0, Nominal, config, out var x, out _);
            Assert.That(x, Is.EqualTo(17.5f).Within(1e-3f));
        }

        [Test]
        public void ASegmentFasterThanTheSpeedGuard_IsATeleport_AndIsNotCarried()
        {
            var config = Config;
            config.MaxExtrapolationSpeed = 100.0; // the segment below is 150 u/s
            SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 0f), Sample(11, 10f)), 11.5, Nominal, config, out var guarded, out _);
            Assert.That(guarded, Is.EqualTo(10f), "a teleport has no velocity to carry past the destination");

            config.MaxExtrapolationSpeed = 200.0;
            SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 0f), Sample(11, 10f)), 11.5, Nominal, config, out var carried, out _);
            Assert.That(carried, Is.EqualTo(15f).Within(1e-3f), "motion under the guard is carried as before");
        }

        [Test]
        public void AStaleLastSegment_IsNotCarried_ItsEntityStoodStillInBetween()
        {
            // 20 ticks (1.33 s) between the two samples: the entity stood still, then moved.
            var config = Config;
            SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 0f), Sample(30, 10f)), 30.5, Nominal, config, out var x, out _);
            Assert.That(x, Is.EqualTo(10f), "a segment longer than MaxExtrapolationSpan is not a velocity");

            config.MaxExtrapolationSpan = 0.0; // disabled: the old carry
            SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 0f), Sample(30, 10f)), 30.5, Nominal, config, out var carried, out _);
            Assert.That(carried, Is.EqualTo(10.25f).Within(1e-3f));
        }

        [Test]
        public void ExtrapolationCanBeDisabledOutright()
        {
            var config = Config;
            config.MaxExtrapolation = 0.0;

            SnapshotInterpolation.EvaluateAt(
                new ArrayBuffer(Sample(10, 0f), Sample(11, 10f)), 20.0, Nominal, config, out var x, out _);

            Assert.That(x, Is.EqualTo(10f),
                "zero must mean never extrapolate — hold at the newest confirmed state. " +
                "A deployment that would rather see an entity freeze than see it guess must " +
                "be able to say so without editing the algorithm");
        }

        [Test]
        public void TheEvaluatorFindsTheRightSegmentInADeepBuffer()
        {
            var buffer = new ArrayBuffer(
                Sample(10, 0f), Sample(11, 10f), Sample(12, 20f),
                Sample(13, 30f), Sample(14, 40f), Sample(15, 50f));

            SnapshotInterpolation.EvaluateAt(buffer, 11.5, Nominal, Config, out var x, out _);

            Assert.That(x, Is.EqualTo(15f).Within(1e-4f),
                "with several buffered snapshots the render clock is working through the " +
                "earlier ones — the case a batched TCP read produces — and it must bracket " +
                "the segment the clock is actually in, not the newest pair");
        }

        // ------------------------------------------------------------------ height (Z)

        private static InterpolationSample SampleXYZ(long tick, float x, float y, float z) =>
            new InterpolationSample { Tick = tick, X = x, Y = y, Z = z };

        [Test]
        public void Z_RoundTripsThroughASample()
        {
            // Expected first: a quarter of the way from Z 2 to Z 6 is 3.
            const float expectedZ = 3f;

            var ok = SnapshotInterpolation.EvaluateAt3D(
                new ArrayBuffer(SampleXYZ(10, 0f, 0f, 2f), SampleXYZ(11, 10f, 20f, 6f)),
                10.25, Nominal, Config, out var x, out var y, out float z);

            Assert.That(ok, Is.True);
            Assert.That(z, Is.EqualTo(expectedZ).Within(1e-4f), "a bracketed render tick must return the lerped Z");
            Assert.That(x, Is.EqualTo(2.5f).Within(1e-4f), "Z must not disturb X");
            Assert.That(y, Is.EqualTo(5f).Within(1e-4f), "Z must not disturb Y");
        }

        [Test]
        public void ASamplePushedThroughTheRing_KeepsItsZ()
        {
            var ring = new EntitySampleRing(4);
            ring.TryPush(SampleXYZ(1, 0f, 0f, 1.5f));
            ring.TryPush(SampleXYZ(2, 0f, 0f, 3.5f));

            SnapshotInterpolation.EvaluateAt3D(
                new EntitySampleBuffer(ring), 1.5, Nominal, Config, out _, out _, out float z);

            Assert.That(z, Is.EqualTo(2.5f).Within(1e-4f), "the ring must carry Z with the rest of the sample");
        }

        [Test]
        public void APlanarEntityKeepsZeroZ()
        {
            SnapshotInterpolation.EvaluateAt3D(
                new ArrayBuffer(Sample(10, 0f, 0f), Sample(11, 10f, 20f)),
                10.5, Nominal, Config, out _, out _, out float z);

            Assert.That(z, Is.EqualTo(0f), "samples that never set Z must stay at Z 0, as before Z existed");
        }

        [Test]
        public void AJumpArc_ReturnsTheLerpedZAtEveryRenderTickBetweenSamples()
        {
            // Server Z over six ticks: up, apex plateau, down. X advances 10 per tick so the
            // test would notice Z being read from the wrong segment.
            var buffer = new ArrayBuffer(
                SampleXYZ(10, 0f, 0f, 0f),
                SampleXYZ(11, 10f, 0f, 4f),
                SampleXYZ(12, 20f, 0f, 6f),
                SampleXYZ(13, 30f, 0f, 6f),
                SampleXYZ(14, 40f, 0f, 4f),
                SampleXYZ(15, 50f, 0f, 0f));

            // (render tick, expected Z) written out by hand, not computed.
            (double Tick, float Z)[] expected =
            {
                (10.0, 0f),
                (10.25, 1f),
                (10.5, 2f),
                (11.0, 4f),
                (11.25, 4.5f),
                (11.5, 5f),
                (12.0, 6f),
                (12.5, 6f),
                (13.0, 6f),
                (13.5, 5f),
                (13.75, 4.5f),
                (14.0, 4f),
                (14.5, 2f),
                (14.75, 1f),
                (15.0, 0f),
            };

            foreach (var (tick, expectedZ) in expected)
            {
                SnapshotInterpolation.EvaluateAt3D(buffer, tick, Nominal, Config, out var x, out _, out float z);

                Assert.That(z, Is.EqualTo(expectedZ).Within(1e-4f),
                    $"at render tick {tick:F2} the jump arc must read Z {expectedZ:F2}, got {z:F4}");
                Assert.That(x, Is.EqualTo((float)((tick - 10.0) * 10.0)).Within(1e-3f),
                    $"X at render tick {tick:F2} must keep following its own segment");
            }
        }

        [Test]
        public void ZIsHeldWhileTheBufferCannotBracket()
        {
            SnapshotInterpolation.EvaluateAt3D(
                new ArrayBuffer(SampleXYZ(10, 1f, 2f, 7f)), 99.0, Nominal, Config,
                out _, out _, out var single, out var singleHolding);
            SnapshotInterpolation.EvaluateAt3D(
                new ArrayBuffer(SampleXYZ(10, 1f, 2f, 7f), SampleXYZ(11, 3f, 4f, 9f)), 5.0, Nominal, Config,
                out _, out _, out var before, out var beforeHolding);

            Assert.That(single, Is.EqualTo(7f), "one sample is a height, not a direction");
            Assert.That(singleHolding, Is.True);
            Assert.That(before, Is.EqualTo(7f), "before the oldest sample Z holds at the oldest, like X and Y");
            Assert.That(beforeHolding, Is.True);
        }

        [Test]
        public void PastTheNewestSample_ZIsCarriedAndCappedLikeXAndY()
        {
            var config = Config;
            var buffer = new ArrayBuffer(SampleXYZ(10, 0f, 0f, 0f), SampleXYZ(11, 10f, 0f, 10f));

            SnapshotInterpolation.EvaluateAt3D(buffer, 11.5, Nominal, config, out var carriedX, out _, out float carriedZ);
            SnapshotInterpolation.EvaluateAt3D(buffer, 13.0, Nominal, config, out var cappedX, out _, out float cappedZ);

            Assert.That(carriedZ, Is.EqualTo(15f).Within(1e-3f), "half a tick past the newest carries half a segment of Z");
            Assert.That(carriedZ, Is.EqualTo(carriedX).Within(1e-4f), "Z and X share one rule, so equal deltas give equal results");
            Assert.That(cappedZ, Is.EqualTo(10f + 10f * (config.MaxExtrapolation / Nominal)).Within(1e-3f),
                "Z extrapolation must stop at the same cap as X");
            Assert.That(cappedZ, Is.EqualTo(cappedX).Within(1e-4f));
        }

        [Test]
        public void TheSpeedGuardIgnoresZ_ASteepFallIsNotATeleport()
        {
            var config = Config;
            config.MaxExtrapolationSpeed = 100.0;

            // Planar speed 0, vertical speed 150 u/s. A fall, not a teleport: Z is carried.
            SnapshotInterpolation.EvaluateAt3D(
                new ArrayBuffer(SampleXYZ(10, 5f, 5f, 0f), SampleXYZ(11, 5f, 5f, 10f)), 11.5, Nominal, config,
                out var x, out var y, out float z);

            Assert.That(z, Is.EqualTo(15f).Within(1e-3f), "vertical motion must not trip the planar teleport guard");
            Assert.That(x, Is.EqualTo(5f));
            Assert.That(y, Is.EqualTo(5f));

            // A planar teleport still holds every axis, Z included.
            SnapshotInterpolation.EvaluateAt3D(
                new ArrayBuffer(SampleXYZ(10, 0f, 0f, 0f), SampleXYZ(11, 10f, 0f, 10f)), 11.5, Nominal, config,
                out var tx, out _, out float tz);

            Assert.That(tx, Is.EqualTo(10f), "a planar teleport has no velocity to carry");
            Assert.That(tz, Is.EqualTo(10f), "and Z is held with X and Y, not carried alone");
        }

        [Test]
        public void TheXyOverloadsMatchTheZOverloadExactly()
        {
            var config = Config;
            var buffer = new ArrayBuffer(
                SampleXYZ(10, 0f, 1f, 0f),
                SampleXYZ(11, 10f, 3f, 4f),
                SampleXYZ(12, 20f, 6f, 6f));

            // Before the buffer, on a sample, inside segments, and past the newest (carried,
            // capped and settled): every branch of the core.
            double[] ticks = { 5.0, 10.0, 10.3, 11.0, 11.7, 12.0, 12.4, 13.0, 15.0, 99.0 };

            foreach (var tick in ticks)
            {
                var okXyz = SnapshotInterpolation.EvaluateAt3D(
                    buffer, tick, Nominal, config, out var x3, out var y3, out float zUnused);
                var okXy = SnapshotInterpolation.EvaluateAt(buffer, tick, Nominal, config, out var x, out var y);
                var okHold = SnapshotInterpolation.EvaluateAt(
                    buffer, tick, Nominal, config, out var xh, out var yh, out bool holding);
                var okFull = SnapshotInterpolation.EvaluateAt3D(
                    buffer, tick, Nominal, config, out var xf, out var yf, out _, out bool holdingFull);

                Assert.That(okXy, Is.EqualTo(okXyz), $"result flag at tick {tick}");
                Assert.That(okHold, Is.EqualTo(okXyz));
                Assert.That(okFull, Is.EqualTo(okXyz));
                Assert.That(x, Is.EqualTo(x3), $"X at tick {tick}");
                Assert.That(y, Is.EqualTo(y3), $"Y at tick {tick}");
                Assert.That(xh, Is.EqualTo(x3));
                Assert.That(yh, Is.EqualTo(y3));
                Assert.That(xf, Is.EqualTo(x3));
                Assert.That(yf, Is.EqualTo(y3));
                Assert.That(holdingFull, Is.EqualTo(holding), $"hold flag at tick {tick}");
                Assert.That(holding, Is.EqualTo(tick <= 10.0), $"hold flag at tick {tick}: only before or on the oldest sample");
            }
        }

        [Test]
        public void TheClockOverloadsMatchTheZOverload()
        {
            var config = Config;
            var buffer = new ArrayBuffer(SampleXYZ(10, 0f, 0f, 0f), SampleXYZ(11, 10f, 2f, 8f));
            var clock = new InterpolationClock();
            clock.NoteSnapshot(11, 1.0, 1, config);
            clock.RenderTick = 10.5;

            var ok3 = SnapshotInterpolation.Evaluate3D(buffer, clock, config, out var x3, out var y3, out float z3);
            var ok2 = SnapshotInterpolation.Evaluate(buffer, clock, config, out var x, out var y);
            var okH = SnapshotInterpolation.Evaluate(buffer, clock, config, out var xh, out var yh, out bool holding);
            var okF = SnapshotInterpolation.Evaluate3D(
                buffer, clock, config, out var xf, out var yf, out var zf, out bool holdingFull);

            Assert.That(ok3 && ok2 && okH && okF, Is.True);
            Assert.That(z3, Is.EqualTo(4f).Within(1e-4f), "half way from Z 0 to Z 8");
            Assert.That(zf, Is.EqualTo(z3));
            Assert.That((x, y), Is.EqualTo((x3, y3)));
            Assert.That((xh, yh), Is.EqualTo((x3, y3)));
            Assert.That((xf, yf), Is.EqualTo((x3, y3)));
            Assert.That(holding, Is.False);
            Assert.That(holdingFull, Is.False);
        }

        // ------------------------------------------------------------------ the ring

        [Test]
        public void TheRingKeepsTheNewestSamplesAndDropsTheOldest()
        {
            var ring = new EntitySampleRing(4);
            for (var tick = 1L; tick <= 6L; tick++)
            {
                ring.TryPush(Sample(tick, tick * 10f));
            }

            Assert.That(ring.Length, Is.EqualTo(4), "capacity must be a hard limit, not a hint");
            Assert.That(ring[0].Tick, Is.EqualTo(3L),
                "the oldest retained sample must be the oldest still needed; after six " +
                "arrivals into four slots the first two are gone and index 0 is tick 3");
            Assert.That(ring[3].Tick, Is.EqualTo(6L), "and the newest must still be at the end after wrapping");
            Assert.That(ring[3].X, Is.EqualTo(60f), "wrapping must move the payload with the tick, not just the index");
        }

        [Test]
        public void TheRingStaysOrderedAcrossSeveralWraps()
        {
            var ring = new EntitySampleRing(3);
            for (var tick = 1L; tick <= 20L; tick++)
            {
                ring.TryPush(Sample(tick, tick));
            }

            for (var i = 1; i < ring.Length; i++)
            {
                Assert.That(ring[i].Tick, Is.GreaterThan(ring[i - 1].Tick),
                    $"index {i} holds tick {ring[i].Tick} after index {i - 1} holds " +
                    $"{ring[i - 1].Tick}. The evaluator's bracketing assumes strictly " +
                    "increasing ticks; an out-of-order slot makes it pick a pair spanning no " +
                    "time and render the wrong endpoint, silently");
            }
        }

        [Test]
        public void TheRingRejectsADuplicateOrReorderedTick()
        {
            var ring = new EntitySampleRing(8);
            ring.TryPush(Sample(5, 50f));

            Assert.That(ring.TryPush(Sample(5, 999f)), Is.False, "a duplicate tick must be refused");
            Assert.That(ring.TryPush(Sample(4, 999f)), Is.False, "an older tick must be refused");
            Assert.That(ring.Length, Is.EqualTo(1));
            Assert.That(ring[0].X, Is.EqualTo(50f),
                "and the refusal must leave the held sample alone rather than overwriting it " +
                "with the superseded state");
        }

        [Test]
        public void ClearingARingEmptiesItForReuse()
        {
            var ring = new EntitySampleRing(4);
            ring.TryPush(Sample(1, 1f));
            ring.TryPush(Sample(2, 2f));
            ring.Clear();

            Assert.That(ring.Length, Is.EqualTo(0));
            Assert.That(ring.TryPush(Sample(1, 7f)), Is.True,
                "a pooled ring handed to a new entity must accept that entity's ticks; if " +
                "the previous occupant's newest tick survived Clear, a lower-tick session " +
                "would be silently refused and the entity would never move");
            Assert.That(ring[0].X, Is.EqualTo(7f),
                "and it must not interpolate the new entity from wherever the previous one stood");
        }

        [Test]
        public void ABufferOverAnEmptyRingIsSafeToEvaluate()
        {
            var ok = SnapshotInterpolation.EvaluateAt(
                new EntitySampleBuffer(new EntitySampleRing(4)), 1.0, Nominal, Config, out _, out _);

            Assert.That(ok, Is.False,
                "an entity that has been spawned but whose first snapshot has not been " +
                "pushed yet must report 'nothing to draw', not throw inside a render loop");
        }

        // ---------------------------------------------------------------- the config

        [Test]
        public void ADefaultConstructedConfigIsNormalisedToUsableNumbers()
        {
            var normalised = default(InterpolationConfig).Normalized();
            var defaults = InterpolationConfig.Default;

            Assert.That(normalised.DefaultInterval, Is.EqualTo(defaults.DefaultInterval),
                "a zero interval would divide by zero on the first snapshot");
            Assert.That(normalised.RingCapacity, Is.EqualTo(defaults.RingCapacity),
                "a zero ring capacity would buffer nothing and render every entity at its " +
                "first known position forever");
            Assert.That(normalised.TargetDelay, Is.EqualTo(defaults.TargetDelay));
            Assert.That(normalised.MaxClockRateAdjust, Is.EqualTo(defaults.MaxClockRateAdjust));
        }

        [Test]
        public void NormalisationLeavesADeliberateZeroExtrapolationAlone()
        {
            var config = InterpolationConfig.Default;
            config.MaxExtrapolation = 0.0;

            Assert.That(config.Normalized().MaxExtrapolation, Is.EqualTo(0.0),
                "zero extrapolation is a choice, not an omission — unlike every other field " +
                "here, it has a meaning at zero, and defaulting it would silently overrule a " +
                "deployment that asked for no guessing");
        }
    }
}
