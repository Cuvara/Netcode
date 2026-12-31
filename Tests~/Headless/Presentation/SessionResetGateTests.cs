using System.Collections.Generic;
using Cuvara.Netcode.Presentation;
using NUnit.Framework;

namespace Cuvara.Netcode.Tests.Headless.Presentation
{
    /// <summary>
    /// The routing of the session-start reset: the per-frame identity check and the
    /// <c>Reconnected</c> event share one once-per-session boundary, and the reset runs before the
    /// feed of the frame a session appears in.
    /// </summary>
    public sealed class SessionResetGateTests
    {
        // ---- SessionBoundary ------------------------------------------------------------------

        [Test]
        public void Boundary_TryBegin_TrueOncePerObject()
        {
            var boundary = new SessionBoundary();
            var a = new FakeSession();
            var b = new FakeSession();

            Assert.That(boundary.TryBegin(a), Is.True);
            Assert.That(boundary.TryBegin(a), Is.False);
            Assert.That(boundary.TryBegin(b), Is.True);
            Assert.That(boundary.TryBegin(b), Is.False);
            Assert.That(boundary.Count, Is.EqualTo(2));
        }

        [Test]
        public void Boundary_NullNeverBegins()
        {
            var boundary = new SessionBoundary();

            Assert.That(boundary.TryBegin(null), Is.False);
            Assert.That(boundary.Count, Is.EqualTo(0));
        }

        // ---- Tick: the reset precedes the feed ------------------------------------------------

        [Test]
        public void Tick_NewSessionWhileInWorld_BeginsBeforeTheSameFramesFeed()
        {
            var h = new Harness();

            h.Frame(true, new FakeSession());

            Assert.That(h.Log, Is.EqualTo(new[] { "begin", "feed" }));
        }

        [Test]
        public void Tick_NotInWorld_NeverBegins_ButStillFeeds()
        {
            var h = new Harness();

            h.Frame(false, new FakeSession());

            Assert.That(h.Log, Is.EqualTo(new[] { "feed" }));
            Assert.That(h.Gate.Count, Is.EqualTo(0));
        }

        [Test]
        public void Tick_SameObjectManyFrames_BeginsOnce_FeedsEveryFrame()
        {
            var h = new Harness();
            var session = new FakeSession();

            for (int frame = 0; frame < 5; frame++)
            {
                h.Frame(true, session);
            }

            Assert.That(h.Gate.Count, Is.EqualTo(1));
            Assert.That(h.Log, Is.EqualTo(new[] { "begin", "feed", "feed", "feed", "feed", "feed" }));
        }

        [Test]
        public void Tick_NewObject_BeginsAgainBeforeItsFeed()
        {
            var h = new Harness();
            h.Frame(true, new FakeSession());

            h.Frame(true, new FakeSession());

            Assert.That(h.Gate.Count, Is.EqualTo(2));
            Assert.That(h.Log, Is.EqualTo(new[] { "begin", "feed", "begin", "feed" }));
        }

        [Test]
        public void Tick_NullSession_NeverBegins_ButStillFeeds()
        {
            var h = new Harness();

            h.Frame(true, null);

            Assert.That(h.Gate.Count, Is.EqualTo(0));
            Assert.That(h.Log, Is.EqualTo(new[] { "feed" }));
        }

        // ---- OnReconnected: the event and the identity check see the same session ------------

        [Test]
        public void OnReconnected_AfterTickOnSameObject_IsAlreadyBegun_AndDoesNotResetTwice()
        {
            var h = new Harness();
            var session = new FakeSession();
            h.Frame(true, session);

            var outcome = h.Reconnected(session);

            Assert.That(outcome, Is.EqualTo(ReconnectOutcome.AlreadyBegun));
            Assert.That(h.Gate.Count, Is.EqualTo(1));
            Assert.That(h.Begins, Is.EqualTo(1));
        }

        [Test]
        public void OnReconnected_Null_IsNoSession_AndResetsNothing()
        {
            var h = new Harness();
            h.Frame(true, new FakeSession());

            var outcome = h.Reconnected(null);

            Assert.That(outcome, Is.EqualTo(ReconnectOutcome.NoSession));
            Assert.That(h.Begins, Is.EqualTo(1), "nothing reset by the event");

            h.Frame(true, new FakeSession());

            Assert.That(h.Begins, Is.EqualTo(2), "the per-frame check picked the new session up");
        }

        [Test]
        public void OnReconnected_BeforeTick_Began_AndTheFollowingTickDoesNotResetAgain()
        {
            var h = new Harness();
            var reconnected = new FakeSession();

            var outcome = h.Reconnected(reconnected);
            h.Frame(true, reconnected);

            Assert.That(outcome, Is.EqualTo(ReconnectOutcome.Began));
            Assert.That(h.Gate.Count, Is.EqualTo(1));
            Assert.That(h.Log, Is.EqualTo(new[] { "begin", "feed" }));
        }

        private sealed class Harness
        {
            public SessionResetGate<FakeSession> Gate { get; } = new SessionResetGate<FakeSession>();

            public List<string> Log { get; } = new List<string>();

            public int Begins { get; private set; }

            public void Frame(bool inWorld, FakeSession session) =>
                this.Gate.Tick(inWorld, session, this.Begin, () => this.Log.Add("feed"));

            public ReconnectOutcome Reconnected(FakeSession session) => this.Gate.OnReconnected(session, this.Begin);

            private void Begin(FakeSession session)
            {
                this.Log.Add("begin");
                this.Begins++;
            }
        }

        private sealed class FakeSession
        {
        }
    }
}
