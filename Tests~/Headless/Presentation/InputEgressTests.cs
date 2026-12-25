using System;
using System.Collections.Generic;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using NUnit.Framework;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Tests.Headless.Presentation
{
    /// <summary>
    /// The real <see cref="InputEgress"/> over a scripted input source and port, a manual clock and
    /// a real <see cref="LocalMovePredictor"/>. The predictor's own trace sink is the record of what
    /// it was asked to record, so "sent == recorded" compares two independent logs. Each test names
    /// the production line whose removal it catches.
    /// </summary>
    public sealed class InputEgressTests
    {
        private const double Start = 100.0;
        private const double FrameSeconds = 1.0 / 240.0;

        // ---- the invariant: recorded == sent ---------------------------------------------------

        /// <summary>
        /// Fails if <c>RecordInput</c> is removed (recorded stays empty), if it is given another
        /// tick or value than the message (element comparison), or if a jump latched between sends
        /// is dropped (no sent jump).
        /// </summary>
        [Test]
        public void EverySentInput_IsExactlyWhatThePredictorRecorded_AcrossSeveralPeriods()
        {
            var h = new Harness(sendHz: 20);
            var period = 1.0 / 20;
            h.Source.MoveAt = t => t < period * 2 ? (0.25f, 1f) : t < period * 4 ? (-1f, 0.5f) : (0f, 0f);

            // A jump pressed on a frame that is not a send frame, and then the stick released.
            h.RunFrames(240, onFrame: frame =>
            {
                if (frame == 3)
                {
                    h.Source.PressJump();
                }
            });

            Assert.That(h.Sent.Count, Is.GreaterThanOrEqualTo(6), "several cadence periods were covered");
            Assert.That(h.Recorded.Count, Is.EqualTo(h.Sent.Count));
            for (var i = 0; i < h.Sent.Count; i++)
            {
                Assert.That(h.Recorded[i].Tick, Is.EqualTo(h.Sent[i].Tick), $"tick #{i}");
                Assert.That(h.Recorded[i].MoveX, Is.EqualTo(h.Sent[i].MoveX), $"moveX #{i}");
                Assert.That(h.Recorded[i].MoveY, Is.EqualTo(h.Sent[i].MoveY), $"moveY #{i}");
                Assert.That(h.Recorded[i].Jump, Is.EqualTo(h.Sent[i].Jump), $"jump #{i}");
            }

            Assert.That(h.Sent.Exists(m => m.Jump), Is.True, "the edge-latched jump reached a send");
            Assert.That(h.Sent.Exists(m => m.MoveX == 0.25f && m.MoveY == 1f), Is.True, "a non-zero move was sent");
            Assert.That(h.Egress.InputTick, Is.EqualTo(h.Sent[h.Sent.Count - 1].Tick));
        }

        /// <summary>Fails if the tick counter does not start at 1 and rise by exactly 1 per send.</summary>
        [Test]
        public void SentTicksAreOneBasedAndConsecutive()
        {
            var h = new Harness(sendHz: 20);

            h.RunFrames(120, onFrame: null);

            Assert.That(h.Sent.Count, Is.GreaterThan(2));
            for (var i = 0; i < h.Sent.Count; i++)
            {
                Assert.That(h.Sent[i].Tick, Is.EqualTo(i + 1L), $"tick #{i}");
            }
        }

        /// <summary>Fails if an idle (zero) vector is skipped instead of sent: a release would never reach the server.</summary>
        [Test]
        public void AnIdleZeroVectorIsSentAndRecorded()
        {
            var h = new Harness(sendHz: 20);
            h.Source.MoveAt = t => (0f, 0f);

            h.RunFrames(60, onFrame: null);

            Assert.That(h.Sent.Count, Is.GreaterThan(0));
            Assert.That(h.Sent.TrueForAll(m => m.MoveX == 0f && m.MoveY == 0f && !m.Jump), Is.True);
            Assert.That(h.Recorded.Count, Is.EqualTo(h.Sent.Count));
        }

        /// <summary>Fails if the tick handed to <c>NoteInputSent</c> differs from the sent tick, or the call is removed.</summary>
        [Test]
        public void NoteInputSentIsToldTheSameTickThatWasSent()
        {
            var h = new Harness(sendHz: 20);

            h.RunFrames(90, onFrame: null);

            Assert.That(h.Sent.Count, Is.GreaterThan(0));
            Assert.That(h.Port.NotedTicks, Is.EqualTo(h.Sent.ConvertAll(m => m.Tick)));
        }

        /// <summary>
        /// Fails if the composer, SendInput, RecordInput or NoteInputSent moves out of the order the
        /// contract documents.
        /// </summary>
        [Test]
        public void EachSend_ComposesThenSendsThenRecordsThenNotes_InOrder()
        {
            var h = new Harness(sendHz: 20);
            h.Composer = new ScriptedComposer(h.Log);

            h.RunFrames(40, onFrame: null);

            Assert.That(h.Sent.Count, Is.GreaterThan(0));
            var expected = new List<string>();
            foreach (var message in h.Sent)
            {
                expected.Add("Compose");
                expected.Add($"SendInput:{message.Tick}");
                expected.Add($"RecordInput:{message.Tick}");
                expected.Add($"NoteInputSent:{message.Tick}");
            }

            Assert.That(h.Log, Is.EqualTo(expected));
        }

        /// <summary>Fails if <c>SetRenderTime</c> is removed, reads another source than the port's render tick, or runs before the composer.</summary>
        [Test]
        public void EveryInputCarriesThePortsRenderTick_StampedAfterTheComposer()
        {
            var h = new Harness(sendHz: 20);
            h.Port.RenderTick = 1234.5;
            var composer = new ScriptedComposer(h.Log);
            h.Composer = composer;

            h.RunFrames(40, onFrame: null);

            Assert.That(h.Sent.Count, Is.GreaterThan(0));
            Assert.That(h.Sent.TrueForAll(m => m.RenderTick == 1234UL), Is.True);
            Assert.That(h.Sent.TrueForAll(m => Math.Abs(m.RenderAlpha - 0.5f) < 1e-6f), Is.True);
            Assert.That(composer.RenderTicksSeen.TrueForAll(t => t == 0UL), Is.True, "the composer sees the message before it is stamped");
        }

        // ---- cadence ---------------------------------------------------------------------------

        /// <summary>
        /// Fails if the <c>SecondsUntilDue</c> gate is removed (a send every 1/240 s frame instead
        /// of every period) or the schedule is started at another rate. Expected first: 240 frames
        /// of 1/240 s is one simulated second [0, 0.996); the sends are due at 0, 0.05, ... 0.95,
        /// so exactly 20 at 20 Hz, against 240 frames.
        /// </summary>
        [Test]
        public void SendsArePacedAtSendHzOverASimulatedSecond_NotOncePerFrame()
        {
            var h = new Harness(sendHz: 20);
            const int expectedSends = 20;

            h.RunFrames(240, onFrame: null);

            Assert.That(h.Egress.SendHz, Is.EqualTo(20));
            Assert.That(h.Sent.Count, Is.EqualTo(expectedSends));
            for (var i = 1; i < h.SentAt.Count; i++)
            {
                Assert.That(h.SentAt[i] - h.SentAt[i - 1], Is.EqualTo(1.0 / 20).Within(FrameSeconds + 1e-9));
            }
        }

        /// <summary>Fails if a zero or negative send rate stops meaning the recommended cadence for the default tick rate.</summary>
        [Test]
        public void ANonPositiveSendHz_UsesTheRecommendedCadence()
        {
            var expected = InputCadence.RecommendedSendHz(GameConstants.DefaultTickRate);

            Assert.That(new Harness(sendHz: 0).Egress.SendHz, Is.EqualTo(expected));
            Assert.That(new Harness(sendHz: -3).Egress.SendHz, Is.EqualTo(expected));
            Assert.That(new Harness(sendHz: 30).Egress.SendHz, Is.EqualTo(30));

            var h = new Harness(sendHz: 0);
            h.RunFrames(240, onFrame: null);
            Assert.That(h.Sent.Count, Is.InRange(expected, expected + 1), "one simulated second sends about SendHz inputs");
        }

        /// <summary>Fails if the pending jump is not cleared at a send (it would repeat on every later send) or is lost between sends.</summary>
        [Test]
        public void AJumpPressedBetweenSends_IsLatchedIntoTheNextSendOnly()
        {
            var h = new Harness(sendHz: 10); // 24 frames per period
            h.StepFrame();                   // the first send is due immediately and has gone
            Assert.That(h.Sent.Count, Is.EqualTo(1));
            Assert.That(h.Sent[0].Jump, Is.False);

            h.Source.PressJump();
            h.StepFrame();                   // frame 1: edge seen, not a send frame
            Assert.That(h.Sent.Count, Is.EqualTo(1), "the press alone does not send");

            h.RunFrames(100, onFrame: null);

            var afterEdge = h.Sent.GetRange(1, h.Sent.Count - 1);
            Assert.That(afterEdge.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(afterEdge.FindAll(m => m.Jump).Count, Is.EqualTo(1));
            Assert.That(afterEdge[0].Jump, Is.True, "the very next send carries it");
        }

        /// <summary>Fails if the cast latch is not cleared at a send, or the composer is not handed the latched press.</summary>
        [Test]
        public void ACastPressedBetweenSends_ReachesTheComposerOnTheNextSendOnly()
        {
            var h = new Harness(sendHz: 10);
            h.Composer = new ScriptedComposer(h.Log);
            h.StepFrame(); // first send, no cast
            var composer = (ScriptedComposer)h.Composer;

            h.Source.PressCast();
            h.StepFrame();
            h.RunFrames(100, onFrame: null);

            Assert.That(composer.CastFlags.Count, Is.EqualTo(h.Sent.Count));
            Assert.That(composer.CastFlags[0], Is.False);
            Assert.That(composer.CastFlags[1], Is.True, "the next send gets the press");
            Assert.That(composer.CastFlags.FindAll(c => c).Count, Is.EqualTo(1), "and only that one");
        }

        // ---- composer --------------------------------------------------------------------------

        /// <summary>Fails if the composer runs after the send, so a field it adds never leaves.</summary>
        [Test]
        public void AFieldTheComposerAddsIsOnTheSentMessage_AndTheMoveStillMatchesTheRecord()
        {
            var h = new Harness(sendHz: 20);
            h.Source.MoveAt = t => (1f, 0f);
            h.Composer = new ScriptedComposer(h.Log) { AbilityId = 9u };

            h.RunFrames(40, onFrame: null);

            Assert.That(h.Sent.Count, Is.GreaterThan(0));
            Assert.That(h.Sent.TrueForAll(m => m.AbilityId == 9u), Is.True);
            Assert.That(h.Recorded[0].MoveX, Is.EqualTo(1f));
        }

        // ---- gating ----------------------------------------------------------------------------

        /// <summary>Fails if the in-world or <c>DriveInput</c> condition is removed from <c>Step</c>, or if input is still polled while gated.</summary>
        [Test]
        public void NothingIsSampledOrSent_OutOfWorld_OrWithDriveInputOff()
        {
            var h = new Harness(sendHz: 20);

            h.Port.InWorld = false;
            h.RunFrames(40, onFrame: null);
            h.Port.InWorld = true;
            h.Egress.DriveInput = false;
            h.RunFrames(40, onFrame: null);

            Assert.That(h.Sent, Is.Empty);
            Assert.That(h.Recorded, Is.Empty);
            Assert.That(h.Source.PollCount, Is.EqualTo(0), "no press polled while gated");
            Assert.That(h.Source.ReadCount, Is.EqualTo(0), "no move sampled while gated");
        }

        /// <summary>
        /// Fails if the schedule is not restarted after an out-of-world gap: a stale schedule would
        /// catch up with a burst of sends on consecutive frames.
        /// </summary>
        [Test]
        public void LeavingAndReenteringTheWorld_RestartsTheSchedule_WithNoCatchUpBurst()
        {
            var h = new Harness(sendHz: 10);
            h.StepFrame();
            Assert.That(h.Sent.Count, Is.EqualTo(1));

            h.Port.InWorld = false;
            h.RunFrames(120, onFrame: null); // half a second, five periods of 10 Hz: below the resync bound
            Assert.That(h.Sent.Count, Is.EqualTo(1));

            h.Port.InWorld = true;
            h.StepFrame();
            Assert.That(h.Sent.Count, Is.EqualTo(2), "due immediately after the restart");
            h.StepFrame();
            Assert.That(h.Sent.Count, Is.EqualTo(2), "the next send is a full period away, not a catch-up");
        }

        /// <summary>As above for <c>DriveInput</c> toggled off and on.</summary>
        [Test]
        public void TogglingDriveInputOffAndOn_RestartsTheSchedule_WithNoCatchUpBurst()
        {
            var h = new Harness(sendHz: 10);
            h.StepFrame();

            h.Egress.DriveInput = false;
            h.RunFrames(120, onFrame: null);
            Assert.That(h.Sent.Count, Is.EqualTo(1));

            h.Egress.DriveInput = true;
            h.StepFrame();
            h.StepFrame();

            Assert.That(h.Sent.Count, Is.EqualTo(2));
        }

        /// <summary>Fails if the predictor is required: a null predictor still sends and records nothing.</summary>
        [Test]
        public void ANullPredictor_StillSends()
        {
            var h = new Harness(sendHz: 20, withPredictor: false);

            h.RunFrames(40, onFrame: null);

            Assert.That(h.Sent.Count, Is.GreaterThan(0));
            Assert.That(h.Recorded, Is.Empty);
        }

        /// <summary>Fails if a required constructor argument stops being checked.</summary>
        [Test]
        public void RequiredConstructorArgumentsAreChecked()
        {
            var h = new Harness(sendHz: 20);

            Assert.Throws<ArgumentNullException>(() => new InputEgress(null, h.Predictor, h.Source, () => 0.0));
            Assert.Throws<ArgumentNullException>(() => new InputEgress(h.Port, h.Predictor, null, () => 0.0));
            Assert.Throws<ArgumentNullException>(() => new InputEgress(h.Port, h.Predictor, h.Source, null));
        }

        // ---- harness ---------------------------------------------------------------------------

        private sealed class Harness
        {
            private int _frame;

            public Harness(int sendHz, bool withPredictor = true)
            {
                _sendHz = sendHz;
                if (withPredictor)
                {
                    Predictor = new LocalMovePredictor(new PredictionSettings(
                        GameConstants.DefaultTickRate, 6f, MapBounds.Default));
                    Predictor.Trace = (in PredictorTraceEvent e) =>
                    {
                        if (e.Call == PredictorCall.RecordInput)
                        {
                            Recorded.Add(new RecordedInput { Tick = e.A, MoveX = e.X, MoveY = e.Y, Jump = e.Flag });
                            Log.Add($"RecordInput:{e.A}");
                        }
                    };
                }

                Port = new ScriptedPort(this);
                Egress = new InputEgress(Port, Predictor, Source, () => Now, composer: null, sendHz: sendHz);
            }

            private readonly int _sendHz;
            private IInputComposer _composer;

            public ScriptedSource Source { get; } = new ScriptedSource();

            public ScriptedPort Port { get; }

            public LocalMovePredictor Predictor { get; }

            public InputEgress Egress { get; private set; }

            /// <summary>Setting the composer rebuilds the egress, which has no composer setter by design.</summary>
            public IInputComposer Composer
            {
                get => _composer;
                set
                {
                    _composer = value;
                    Egress = new InputEgress(Port, Predictor, Source, () => Now, value, _sendHz);
                }
            }

            public List<InputMessage> Sent { get; } = new List<InputMessage>();

            public List<double> SentAt { get; } = new List<double>();

            public List<RecordedInput> Recorded { get; } = new List<RecordedInput>();

            public List<string> Log { get; } = new List<string>();

            /// <summary>The manual clock: frame index times the frame length, so no floating drift accumulates.</summary>
            public double Now => Start + _frame * FrameSeconds;

            public double Elapsed => Now - Start;

            public void StepFrame()
            {
                Source.Now = Elapsed;
                Egress.Step();
                _frame++;
            }

            public void RunFrames(int frames, Action<int> onFrame)
            {
                for (var i = 0; i < frames; i++)
                {
                    onFrame?.Invoke(_frame);
                    StepFrame();
                }
            }

            public void NoteSent(InputMessage message)
            {
                Sent.Add(message);
                SentAt.Add(Now);
            }
        }

        private struct RecordedInput
        {
            public long Tick;
            public float MoveX;
            public float MoveY;
            public bool Jump;
        }

        private sealed class ScriptedSource : IGameplayInput
        {
            private bool _jumpEdge;
            private bool _castEdge;

            public double Now;

            public Func<double, (float, float)> MoveAt = t => (0f, 0f);

            /// <summary>Times the press and move reads were polled; zero while the egress is gated.</summary>
            public int PollCount { get; private set; }

            public int ReadCount { get; private set; }

            /// <summary>Reports a press for exactly one read, like a real edge-triggered source.</summary>
            public void PressJump() => _jumpEdge = true;

            public void PressCast() => _castEdge = true;

            public void ReadMove(out float moveX, out float moveY)
            {
                ReadCount++;
                var move = MoveAt(Now);
                moveX = move.Item1;
                moveY = move.Item2;
            }

            public bool JumpPressed()
            {
                PollCount++;
                var pressed = _jumpEdge;
                _jumpEdge = false;
                return pressed;
            }

            public bool CastPressed()
            {
                PollCount++;
                var pressed = _castEdge;
                _castEdge = false;
                return pressed;
            }
        }

        private sealed class ScriptedPort : IInputEgressPort
        {
            private readonly Harness _harness;

            public ScriptedPort(Harness harness) => _harness = harness;

            public bool InWorld { get; set; } = true;

            public double RenderTick { get; set; }

            public List<long> NotedTicks { get; } = new List<long>();

            public void SendInput(InputMessage input)
            {
                _harness.Log.Add($"SendInput:{input.Tick}");
                _harness.NoteSent(input);
            }

            public void NoteInputSent(long tick)
            {
                NotedTicks.Add(tick);
                _harness.Log.Add($"NoteInputSent:{tick}");
            }
        }

        private sealed class ScriptedComposer : IInputComposer
        {
            private readonly List<string> _log;

            public ScriptedComposer(List<string> log) => _log = log;

            /// <summary>When non-zero, written to the message as a field the egress itself never sets.</summary>
            public uint AbilityId { get; set; }

            public List<bool> CastFlags { get; } = new List<bool>();

            public List<ulong> RenderTicksSeen { get; } = new List<ulong>();

            public void Compose(InputMessage message, bool castPressed)
            {
                _log.Add("Compose");
                CastFlags.Add(castPressed);
                RenderTicksSeen.Add(message.RenderTick);
                if (AbilityId != 0u)
                {
                    message.AbilityId = AbilityId;
                }
            }
        }
    }
}
