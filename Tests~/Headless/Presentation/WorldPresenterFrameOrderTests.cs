using System;
using System.Collections.Generic;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.View;
using NUnit.Framework;

namespace Cuvara.Netcode.Tests.Headless.Presentation
{
    /// <summary>
    /// The frame order of <see cref="WorldPresenter"/>, documented in its class remarks: the session
    /// gate runs the reset and the server model selection before the feed; the feed sends input,
    /// sets the round trip, ticks the binder and advances the frame, in that order. Everything is
    /// real except the session, the view, the clock and the input source (see
    /// <see cref="PresenterRig"/>), and every assertion reads one shared call log.
    /// </summary>
    public sealed class WorldPresenterFrameOrderTests
    {
        private static readonly string AdvanceEntry =
            "p.Advance:" + PresenterRig.FrameSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        // ---- the order of the first frame of a session -------------------------------------------

        /// <summary>
        /// Fails if the reset or the model selection moves after the input send, if the send moves
        /// after the binder tick, if the round trip is set after the tick, or if
        /// <c>AdvanceFrame</c> is not last.
        /// </summary>
        [Test]
        public void FirstFrameOfASession_ResetsAndSelectsTheModel_ThenSends_ThenTicks_ThenAdvancesLast()
        {
            var rig = new PresenterRig();
            rig.EnableInput();
            rig.Join(protocol: 2, tickRate: 60, roundTripMs: 80);
            rig.Snapshot(tick: 100);

            rig.Frame();

            var log = rig.Log;
            AssertInOrder(
                log,
                "s.Reset",                 // binder.Reset (its clock steering)
                "p.UseServerProtocol:2",   // the session's protocol
                "p.UseServerTickRate:60",  // the session's tick rate
                "SessionBegan",            // after the reset and the model selection
                "send:1",                  // Input.Step: the send...
                "p.RecordInput:1",         // ...the record of exactly that tick...
                "s.NoteInputSent:1",       // ...and the binder's acknowledgement timing
                "s.RoundTripMs:80",        // binder.RoundTripMs = session.RoundTripMs
                "s.OnSnapshot:100",        // binder.Tick: the snapshot reaches the steering...
                "p.Reconcile");            // ...and the predictor
            Assert.That(log.IndexOf("p.Reset"), Is.LessThan(log.IndexOf("p.UseServerProtocol:2")),
                "the predictor is reset before the model selection");

            // AdvanceFrame is the frame's last call: the predictor advances by the frame delta and
            // the local player's predicted position is written, nothing after it.
            Assert.That(log.GetRange(log.Count - 3, 3), Is.EqualTo(new[]
            {
                AdvanceEntry,
                "view.SetState2:" + PresenterRig.LocalId,
                "view.SetState3:" + PresenterRig.LocalId,
            }));
            Assert.That(log.IndexOf("p.Reconcile"), Is.LessThan(log.LastIndexOf(AdvanceEntry)));
        }

        /// <summary>
        /// Fails if a later session's reset runs after its first feed: the old session's entities
        /// must be despawned and the new model selected before the new session's first send.
        /// </summary>
        [Test]
        public void ANewSessionObject_IsResetBeforeItsFirstFeed_OldEntitiesDespawnedFirst()
        {
            var rig = new PresenterRig();
            rig.EnableInput();
            rig.Join(protocol: 2, tickRate: 60);
            rig.Snapshot(tick: 100);
            rig.Frames(10);
            Assert.That(rig.View.Live, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }),
                "precondition: the first session presents both entities");

            // A new server whose ticks restart far below the old ones; no Reconnected event, so the
            // per-frame check is what begins it.
            rig.Join(protocol: 3, tickRate: 30);
            rig.Snapshot(tick: 40);
            rig.Clock.NowMs += 100.0; // a send is due on the next frame (20 Hz: one per 50 ms)
            rig.Log.Clear();
            rig.Frame();

            var log = rig.Log;
            var firstSend = log.FindIndex(e => e.StartsWith("send:", StringComparison.Ordinal));
            Assert.That(firstSend, Is.GreaterThanOrEqualTo(0), "the new session's first frame sends");
            Assert.That(log.IndexOf("view.Despawn:" + PresenterRig.LocalId), Is.InRange(0, firstSend - 1));
            Assert.That(log.IndexOf("view.Despawn:" + PresenterRig.RemoteId), Is.InRange(0, firstSend - 1));
            AssertInOrder(log, "s.Reset", "p.UseServerProtocol:3", "p.UseServerTickRate:30", "SessionBegan");
            Assert.That(log.IndexOf("SessionBegan"), Is.LessThan(firstSend));
            Assert.That(log.IndexOf("s.OnSnapshot:40"), Is.GreaterThan(firstSend), "the new world is fed after the send");
            Assert.That(rig.View.Live, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }),
                "the same frame respawns both entities from the new world");
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(2));
        }

        // ---- per-join model selection -----------------------------------------------------------

        /// <summary>
        /// Fails if <c>UseServerProtocol</c>/<c>UseServerTickRate</c> run once at construction
        /// rather than per join, or with anything other than the session's own values.
        /// </summary>
        [Test]
        public void ProtocolAndTickRate_AreAppliedPerJoin_WithTheSessionsValues()
        {
            var rig = new PresenterRig();
            Assert.That(rig.Predictor.TickRateHz, Is.EqualTo(15), "precondition: built with the 15 Hz guess");

            rig.Join(protocol: 2, tickRate: 60);
            rig.Frame();
            Assert.That(rig.Predictor.UsesCharacterMotor, Is.False, "protocol 2: planar");
            Assert.That(rig.Predictor.TickRateHz, Is.EqualTo(60));

            rig.Join(protocol: 3, tickRate: 30);
            rig.Frame();
            Assert.That(rig.Predictor.UsesCharacterMotor, Is.True, "protocol 3: the 3D motor");
            Assert.That(rig.Predictor.TickRateHz, Is.EqualTo(30));

            rig.Join(protocol: 2, tickRate: 60);
            rig.Frame();
            Assert.That(rig.Predictor.UsesCharacterMotor, Is.False, "back to a protocol 2 server");
            Assert.That(rig.Predictor.TickRateHz, Is.EqualTo(60));

            Assert.That(rig.Count("p.UseServerProtocol:2"), Is.EqualTo(2));
            Assert.That(rig.Count("p.UseServerProtocol:3"), Is.EqualTo(1));
            Assert.That(rig.Count("p.UseServerTickRate:60"), Is.EqualTo(2));
            Assert.That(rig.Count("p.UseServerTickRate:30"), Is.EqualTo(1));
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(3));
        }

        // ---- once per session object ------------------------------------------------------------

        /// <summary>Fails if the frame check begins the same session object more than once.</summary>
        [Test]
        public void ASessionObject_BeginsExactlyOnce_OverManyFrames()
        {
            var rig = new PresenterRig();
            rig.Join(protocol: 2, tickRate: 60);
            rig.Snapshot(tick: 100);

            rig.Frames(30);

            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(1));
            Assert.That(rig.Count("SessionBegan"), Is.EqualTo(1));
            Assert.That(rig.Count("p.UseServerProtocol:2"), Is.EqualTo(1));
            Assert.That(rig.Count("view.Spawn:" + PresenterRig.LocalId), Is.EqualTo(1), "never reset and respawned");
        }

        /// <summary>
        /// Fails if a cached snapshot spawns views, advances prediction or sends input outside the
        /// world. The first in-world frame begins the session before feeding that snapshot.
        /// </summary>
        [Test]
        public void OutOfTheWorld_NothingBeginsOrSends_TheFrameItEntersBeginsBeforeTheSend()
        {
            var rig = new PresenterRig();
            rig.EnableInput();
            rig.Join(protocol: 2, tickRate: 60);
            rig.Snapshot(tick: 100);
            rig.Session.InWorld = false;

            rig.Frames(5);

            Assert.That(rig.Presenter.SessionsBegun, Is.Zero);
            Assert.That(rig.Count("SessionBegan"), Is.Zero);
            Assert.That(rig.Session.Sent, Is.Empty);
            Assert.That(rig.View.Live, Is.Empty, "a cached snapshot must not spawn views outside the world");
            Assert.That(rig.Count("p.Reconcile"), Is.Zero);
            Assert.That(rig.Count(AdvanceEntry), Is.Zero);
            Assert.That(rig.Count("s.RoundTripMs:80"), Is.Zero, "the binder is not fed outside the world");

            rig.Session.InWorld = true;
            rig.Log.Clear();
            rig.Frame();

            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(1));
            AssertInOrder(rig.Log, "SessionBegan", "send:1");
            Assert.That(rig.View.Live, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }),
                "the first in-world frame presents the cached snapshot");
        }

        [TestCase(7)]
        [TestCase(9)]
        public void LeavingAndReenteringTheWorld_RestartsInputCadenceWithoutACatchUpBurst(int gapFrames)
        {
            var rig = new PresenterRig();
            rig.EnableInput();
            rig.Join(protocol: 2, tickRate: 60);
            rig.Snapshot(tick: 100);
            rig.Frame();
            Assert.That(rig.Session.Sent.Count, Is.EqualTo(1));

            // Two to three 20 Hz send periods, shorter than the stalled-client resync window.
            rig.Session.InWorld = false;
            rig.Log.Clear();
            rig.Frames(gapFrames);
            Assert.That(rig.Session.Sent.Count, Is.EqualTo(1));
            Assert.That(rig.Log, Is.Empty, "the binder and predictor remain idle outside the world");

            rig.Session.InWorld = true;
            var sendsPerFrame = new int[5];
            for (var i = 0; i < sendsPerFrame.Length; i++)
            {
                var before = rig.Session.Sent.Count;
                rig.Frame();
                sendsPerFrame[i] = rig.Session.Sent.Count - before;
            }

            Assert.That(sendsPerFrame, Is.EqualTo(new[] { 1, 0, 0, 0, 1 }),
                "re-entry starts a fresh schedule rather than sending on consecutive frames");
        }

        // ---- the feed ---------------------------------------------------------------------------

        /// <summary>Fails if the binder's round trip is not refreshed from the session every frame.</summary>
        [Test]
        public void RoundTrip_IsCopiedFromTheSession_EveryFrame()
        {
            var rig = new PresenterRig();
            rig.Join(protocol: 2, tickRate: 60, roundTripMs: 80);
            rig.Frame();
            Assert.That(rig.Binder.RoundTripMs, Is.EqualTo(80));

            rig.Session.RoundTripMs = 120;
            rig.Frame();
            Assert.That(rig.Binder.RoundTripMs, Is.EqualTo(120));
        }

        /// <summary>Fails if the presenter's port does not map to the session and the binder.</summary>
        [Test]
        public void EgressPort_MapsToTheSessionAndTheBinder()
        {
            var rig = new PresenterRig();
            IInputEgressPort port = rig.Presenter;
            rig.Join(protocol: 2, tickRate: 60);
            rig.Snapshot(tick: 100);
            rig.Frames(3);

            Assert.That(port.InWorld, Is.True);
            rig.Session.InWorld = false;
            Assert.That(port.InWorld, Is.False);
            Assert.That(port.RenderTick, Is.EqualTo(rig.Binder.RenderTick));

            port.SendInput(new Cuvara.Netcode.Protocol.Messages.InputMessage { Tick = 7 });
            Assert.That(rig.Session.Sent.Count, Is.EqualTo(1));
            Assert.That(rig.Session.Sent[0].Tick, Is.EqualTo(7));

            rig.Log.Clear();
            port.NoteInputSent(7);
            Assert.That(rig.Log, Is.EqualTo(new[] { "s.NoteInputSent:7" }));
        }

        /// <summary>Fails if a presenter without a predictor skips the reset, the event or the feed.</summary>
        [Test]
        public void WithoutAPredictor_TheSessionBeginsAndTheFeedRuns()
        {
            var rig = new PresenterRig(withPredictor: false);
            rig.EnableInput();
            rig.Join(protocol: 3, tickRate: 60);
            rig.Snapshot(tick: 100);

            rig.Frame();

            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(1));
            AssertInOrder(rig.Log, "s.Reset", "SessionBegan", "send:1", "s.RoundTripMs:80");
            Assert.That(rig.View.Live, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }));
        }

        // ---- construction -----------------------------------------------------------------------

        [Test]
        public void Construction_RequiresSessionAndBinder_InputIsNullUntilEnabled()
        {
            var rig = new PresenterRig();
            var binder = new WorldViewBinder(new RecordingEntityView(new List<string>()));

            Assert.Throws<ArgumentNullException>(() => new WorldPresenter(null, binder));
            Assert.Throws<ArgumentNullException>(() => new WorldPresenter(rig.Session, null));
            Assert.That(new WorldPresenter(rig.Session, binder).Input, Is.Null);
            Assert.That(rig.Presenter.Input, Is.Null);

            var egress = rig.EnableInput();
            Assert.That(rig.Presenter.Input, Is.SameAs(egress));
            Assert.That(egress.SendHz, Is.EqualTo(PresenterRig.SendHz));
            Assert.That(rig.Presenter.Binder, Is.SameAs(rig.Binder));
            Assert.That(rig.Presenter.Predictor, Is.SameAs(rig.Predictor));
            Assert.Throws<ArgumentNullException>(() => rig.Presenter.EnableInput(null, () => 0.0));
            Assert.Throws<ArgumentNullException>(() => rig.Presenter.EnableInput(rig.Input, null));
        }

        // ---- helpers ----------------------------------------------------------------------------

        /// <summary>Asserts each entry is in the log, and each first occurrence is after the previous one's.</summary>
        private static void AssertInOrder(List<string> log, params string[] entries)
        {
            var previous = -1;
            var previousEntry = "(start)";
            foreach (var entry in entries)
            {
                var index = log.IndexOf(entry);
                Assert.That(index, Is.GreaterThanOrEqualTo(0), $"'{entry}' is in the log:\n{string.Join("\n", log)}");
                Assert.That(index, Is.GreaterThan(previous),
                    $"'{entry}' comes after '{previousEntry}':\n{string.Join("\n", log)}");
                previous = index;
                previousEntry = entry;
            }
        }
    }
}
