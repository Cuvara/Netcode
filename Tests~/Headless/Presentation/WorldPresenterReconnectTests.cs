using Cuvara.Netcode.Presentation;
using NUnit.Framework;

namespace Cuvara.Netcode.Tests.Headless.Presentation
{
    /// <summary>
    /// The reset on <c>Reconnected</c>: the event begins the new session object at once (binder and
    /// predictor state cleared, the new server's model selected), shares the once-per-object
    /// boundary with the frame check, and stops after <see cref="WorldPresenter.Dispose"/>.
    /// </summary>
    public sealed class WorldPresenterReconnectTests
    {
        /// <summary>
        /// A first session with the local player and a remote presented, a reconcile done and
        /// inputs recorded and still pending.
        /// </summary>
        private static PresenterRig PlayedSession()
        {
            var rig = new PresenterRig();
            rig.EnableInput();
            rig.Join(protocol: 2, tickRate: 60);
            rig.Snapshot(tick: 100);
            rig.Frames(20);

            Assert.That(rig.View.Live, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }),
                "precondition: both entities presented");
            Assert.That(rig.Binder.LiveCount, Is.EqualTo(2), "precondition: the binder holds both");
            Assert.That(rig.Count("p.Reconcile"), Is.EqualTo(1), "precondition: the snapshot reached the predictor");
            Assert.That(rig.Predictor.PendingCount, Is.GreaterThan(0), "precondition: recorded inputs pending");
            Assert.That(rig.Predictor.BaseTicksAdvanced, Is.GreaterThan(0), "precondition: the predictor stepped");
            Assert.That(rig.Session.Sent.Count, Is.GreaterThan(1), "precondition: inputs were sent");
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(1));
            return rig;
        }

        // ---- acceptance: reset on Reconnected clears predictor and binder state -------------------

        /// <summary>
        /// Fails if <c>Reconnected</c> does not run the session reset (entities stay presented, the
        /// binder keeps its live set, the predictor keeps its history), or does not select the new
        /// server's model.
        /// </summary>
        [Test]
        public void Reconnected_WithANewSessionObject_ClearsBinderAndPredictorState()
        {
            var rig = PlayedSession();

            rig.Join(protocol: 3, tickRate: 30);
            rig.Session.RaiseReconnected();

            Assert.That(rig.View.Live, Is.Empty, "every entity despawned from the view");
            Assert.That(rig.View.Despawned, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }));
            Assert.That(rig.Binder.LiveCount, Is.Zero);
            Assert.That(rig.Predictor.PendingCount, Is.Zero, "the old session's pending inputs are gone");
            Assert.That(rig.Predictor.Reconciles, Is.Zero);
            Assert.That(rig.Predictor.BaseTicksAdvanced, Is.Zero);

            // Unseeded: until the new session's first reconcile, a recorded input is ignored.
            rig.Predictor.RecordInput(10_000, 1f, 0f, false);
            Assert.That(rig.Predictor.PendingCount, Is.Zero, "the old session's seed is gone");
            Assert.That(rig.Predictor.UsesCharacterMotor, Is.True, "the new server's protocol 3 model");
            Assert.That(rig.Predictor.TickRateHz, Is.EqualTo(30), "the new server's tick rate");
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(2));
            Assert.That(rig.Presenter.ReconnectsHandled, Is.EqualTo(1));
            Assert.That(rig.Presenter.LastReconnectOutcome, Is.EqualTo(ReconnectOutcome.Began));
            Assert.That(rig.Count("SessionBegan"), Is.EqualTo(2));
        }

        /// <summary>
        /// Fails if the frame after the event begins the same session object a second time (a
        /// second reset would drop the new session's first reconcile).
        /// </summary>
        [Test]
        public void Reconnected_ThenFramesWithTheSameObject_BeginsItOnce()
        {
            var rig = PlayedSession();
            rig.Join(protocol: 3, tickRate: 30);
            rig.Session.RaiseReconnected();
            rig.Snapshot(tick: 40);
            var despawnsBefore = rig.View.Despawned.Count;

            rig.Frames(10);

            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(2));
            Assert.That(rig.Count("SessionBegan"), Is.EqualTo(2));
            Assert.That(rig.View.Despawned.Count, Is.EqualTo(despawnsBefore), "no second reset");
            Assert.That(rig.View.Live, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }),
                "the new world is presented");
            Assert.That(rig.Count("p.Reconcile"), Is.EqualTo(2), "one reconcile per session's snapshot");
            Assert.That(rig.Predictor.PendingCount, Is.GreaterThan(0),
                "seeded by the new session's snapshot and recording again: no reset after the seed");
        }

        /// <summary>
        /// Fails if the event resets a session the frame check already began, or does not count it
        /// as handled.
        /// </summary>
        [Test]
        public void Reconnected_AfterTheFrameCheckBeganTheObject_IsAlreadyBegun_NoSecondReset()
        {
            var rig = PlayedSession();
            rig.Join(protocol: 2, tickRate: 60);
            rig.Snapshot(tick: 40);
            rig.Frames(5);
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(2), "precondition: the frame check began it");
            var despawnsBefore = rig.View.Despawned.Count;
            var ticksBefore = rig.Predictor.BaseTicksAdvanced;
            Assert.That(ticksBefore, Is.GreaterThan(0), "precondition: the new session stepped");

            rig.Session.RaiseReconnected();

            Assert.That(rig.Presenter.LastReconnectOutcome, Is.EqualTo(ReconnectOutcome.AlreadyBegun));
            Assert.That(rig.Presenter.ReconnectsHandled, Is.EqualTo(1));
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(2));
            Assert.That(rig.Count("SessionBegan"), Is.EqualTo(2));
            Assert.That(rig.View.Despawned.Count, Is.EqualTo(despawnsBefore));
            Assert.That(rig.Predictor.BaseTicksAdvanced, Is.EqualTo(ticksBefore), "the predictor was not reset");

            rig.Session.RaiseReconnected();
            Assert.That(rig.Presenter.ReconnectsHandled, Is.EqualTo(2), "every handled event counts");
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(2));
        }

        /// <summary>
        /// Fails if the event resets anything without a session object, or counts itself handled.
        /// The per-frame check begins the session once an object appears.
        /// </summary>
        [Test]
        public void Reconnected_WithNoSessionObject_ResetsNothing_TheFrameCheckBeginsItLater()
        {
            var rig = PlayedSession();
            rig.Session.Session = null;

            rig.Session.RaiseReconnected();

            Assert.That(rig.Presenter.LastReconnectOutcome, Is.EqualTo(ReconnectOutcome.NoSession));
            Assert.That(rig.Presenter.ReconnectsHandled, Is.Zero);
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(1));
            Assert.That(rig.View.Despawned, Is.Empty);
            Assert.That(rig.Binder.LiveCount, Is.EqualTo(2));
            Assert.That(rig.Predictor.PendingCount, Is.GreaterThan(0));

            rig.Join(protocol: 2, tickRate: 60);
            rig.Frame();

            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(2));
            Assert.That(rig.View.Despawned, Is.EquivalentTo(new[] { PresenterRig.LocalId, PresenterRig.RemoteId }));
        }

        // ---- Dispose ----------------------------------------------------------------------------

        /// <summary>
        /// Fails if <c>Dispose</c> leaves the handler subscribed, if a later event still resets, or
        /// if a frame after it still feeds.
        /// </summary>
        [Test]
        public void Dispose_UnsubscribesReconnected_AndStopsFrames_Idempotently()
        {
            var rig = PlayedSession();
            Assert.That(rig.Session.ReconnectedSubscribers, Is.EqualTo(1), "precondition: subscribed once");

            rig.Presenter.Dispose();
            rig.Presenter.Dispose();

            Assert.That(rig.Session.ReconnectedSubscribers, Is.Zero, "unsubscribed exactly once");
            Assert.That(rig.Presenter.IsDisposed, Is.True);

            rig.Join(protocol: 3, tickRate: 30);
            rig.Session.RaiseReconnected();
            var sent = rig.Session.Sent.Count;
            rig.Log.Clear();
            rig.Clock.NowMs += 100.0;
            rig.Frame();

            Assert.That(rig.Log, Is.Empty, "nothing runs after Dispose");
            Assert.That(rig.Session.Sent.Count, Is.EqualTo(sent));
            Assert.That(rig.Presenter.SessionsBegun, Is.EqualTo(1));
            Assert.That(rig.Presenter.ReconnectsHandled, Is.Zero);
            Assert.That(rig.Binder.LiveCount, Is.EqualTo(2), "the binder was not reset");
        }
    }
}
