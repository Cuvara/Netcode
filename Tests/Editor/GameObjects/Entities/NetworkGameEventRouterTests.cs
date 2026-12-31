using System;
using System.Collections.Generic;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using Cuvara.Netcode.World;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities.Tests.Editor
{
    /// <summary>
    /// Covers the lifecycle shell only: subscribe, flush once per frame, unsubscribe. Which entity an
    /// event reaches is tested in <see cref="GameEventRouterTests"/>.
    /// </summary>
    /// <remarks>
    /// Unity does not run <c>LateUpdate</c> or <c>OnDestroy</c> on this component in Edit Mode, so the
    /// tests call the internal <c>Step</c> and <c>Shutdown</c>, which those two call. A real
    /// <c>NetworkClient</c> needs a transport stack, so the tests use the internal delegate overload
    /// of <c>Initialize</c> that the public one adapts to.
    /// </remarks>
    public sealed class NetworkGameEventRouterTests : EntityTestRig
    {
        private sealed class FakeSession : IPresentationSession
        {
            public bool InWorld { get; set; } = true;
            public object Session { get; set; } = new object();
            public WorldState World { get; } = new WorldState();
            public string UserId { get; set; } = "local";
            public uint ServerProtocolVersion { get; set; } = 3u;
            public uint TickRate { get; set; } = 30u;
            public long RoundTripMs { get; set; }

            public void SendInput(InputMessage input)
            {
            }

            public event Action Reconnected
            {
                add { }
                remove { }
            }
        }

        private sealed class NullView : IEntityView
        {
            public void Spawn(string id, bool isLocal, string type)
            {
            }

            public void Despawn(string id)
            {
            }

            public void SetState(string id, float x, float y, int hp, int maxHp)
            {
            }
        }

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Action<ResolvedSnapshot>> _subscribed = new List<Action<ResolvedSnapshot>>();
        private int _subscribeCalls;
        private int _unsubscribeCalls;

        [SetUp]
        public void SetUpShell()
        {
            _subscribed.Clear();
            _subscribeCalls = 0;
            _unsubscribeCalls = 0;
        }

        [TearDown]
        public void TearDownShell()
        {
            foreach (var go in _created)
            {
                if (go != null)
                {
                    go.GetComponent<NetworkGameEventRouter>().Shutdown();
                    UnityEngine.Object.DestroyImmediate(go);
                }
            }

            _created.Clear();
            _subscribed.Clear();
        }

        private NetworkGameEventRouter NewShell()
        {
            var go = new GameObject("event-router");
            _created.Add(go);
            return go.AddComponent<NetworkGameEventRouter>();
        }

        private void Subscribe(Action<ResolvedSnapshot> handler)
        {
            _subscribeCalls++;
            _subscribed.Add(handler);
        }

        private void Unsubscribe(Action<ResolvedSnapshot> handler)
        {
            _unsubscribeCalls++;
            _subscribed.Remove(handler);
        }

        private void Initialize(NetworkGameEventRouter shell, GameEventRouter router, WorldPresenter presenter = null) =>
            shell.Initialize(Subscribe, Unsubscribe, router, presenter);

        // What NetworkClient.SnapshotReceived would do: hand every subscriber the snapshot.
        private void Receive(ResolvedSnapshot snapshot)
        {
            foreach (var handler in _subscribed.ToArray())
            {
                handler(snapshot);
            }
        }

        [Test]
        public void StepBeforeInitialize_IsANoOp()
        {
            var shell = NewShell();

            Assert.That(shell.Router, Is.Null);
            Assert.DoesNotThrow(() => shell.Step());
        }

        [Test]
        public void Step_FlushesTheQueuedEvents_OncePerCall()
        {
            // Expected: receiving queues 1 event and delivers 0; the first Step delivers 1 (Target);
            // the second Step delivers nothing more.
            var entity = Spawn("e1");
            var recorder = new EntityRecorder(entity);
            var shell = NewShell();
            Initialize(shell, Router);

            Receive(SnapshotOf(Damage("", "e1", 5)));
            Assert.That(Router.PendingCount, Is.EqualTo(1));
            Assert.That(recorder.Events.Count, Is.EqualTo(0));

            shell.Step();
            Assert.That(recorder.Events.Count, Is.EqualTo(1));
            Assert.That(recorder.Roles[0], Is.EqualTo(GameEventRole.Target));

            shell.Step();
            Assert.That(recorder.Events.Count, Is.EqualTo(1));
            Assert.That(Router.DeliveredCount, Is.EqualTo(1));
        }

        [Test]
        public void Initialize_SubscribesOnce_AndExposesTheRouter()
        {
            // Expected: 1 subscribe call, 0 unsubscribe calls, 1 live handler, Router is the one given.
            var shell = NewShell();

            Initialize(shell, Router);

            Assert.That(shell.Router, Is.SameAs(Router));
            Assert.That(_subscribeCalls, Is.EqualTo(1));
            Assert.That(_unsubscribeCalls, Is.EqualTo(0));
            Assert.That(_subscribed.Count, Is.EqualTo(1));
        }

        [Test]
        public void ReInitialize_UnsubscribesThePreviousBinding_AndFeedsOnlyTheNewRouter()
        {
            // Expected: 2 subscribe calls and 1 unsubscribe call, 1 live handler. A snapshot reaches the
            // second router only: first pending 0, second pending 1.
            var shell = NewShell();
            var first = new GameEventRouter(Registry, 1);
            var second = new GameEventRouter(Registry, 1);
            Initialize(shell, first);

            Initialize(shell, second);
            Receive(SnapshotOf(Damage("", "anyone")));

            Assert.That(_subscribeCalls, Is.EqualTo(2));
            Assert.That(_unsubscribeCalls, Is.EqualTo(1));
            Assert.That(_subscribed.Count, Is.EqualTo(1));
            Assert.That(first.PendingCount, Is.EqualTo(0));
            Assert.That(second.PendingCount, Is.EqualTo(1));
            Assert.That(shell.Router, Is.SameAs(second));
        }

        [Test]
        public void Shutdown_Unsubscribes_AndStopsFlushing()
        {
            // OnDestroy calls Shutdown. Expected: 1 unsubscribe call, 0 live handlers, Router null, and
            // Step delivers nothing even though an event is still queued in the old router.
            var entity = Spawn("e1");
            var recorder = new EntityRecorder(entity);
            var shell = NewShell();
            Initialize(shell, Router);
            Receive(SnapshotOf(Damage("", "e1")));

            shell.Shutdown();
            shell.Step();

            Assert.That(_unsubscribeCalls, Is.EqualTo(1));
            Assert.That(_subscribed.Count, Is.EqualTo(0));
            Assert.That(shell.Router, Is.Null);
            Assert.That(recorder.Events.Count, Is.EqualTo(0));
            Assert.That(Router.PendingCount, Is.EqualTo(1));
        }

        [Test]
        public void SessionBegan_ClearsTheQueue_UntilShutdown()
        {
            // Expected: a new session (a different Session object) clears the queued event: pending 1
            // before the frame, 0 after. After Shutdown another new session leaves the queue alone.
            var session = new FakeSession();
            var presenter = new WorldPresenter(session, new WorldViewBinder(new NullView()), null);
            var shell = NewShell();
            Initialize(shell, Router, presenter);

            Router.Enqueue(Damage("", "nobody"));
            Assert.That(Router.PendingCount, Is.EqualTo(1));
            presenter.Frame(0.016f);
            Assert.That(Router.PendingCount, Is.EqualTo(0));

            shell.Shutdown();
            Router.Enqueue(Damage("", "nobody"));
            session.Session = new object();
            presenter.Frame(0.016f);
            Assert.That(Router.PendingCount, Is.EqualTo(1));

            presenter.Dispose();
        }

        [Test]
        public void Initialize_WithNullRouter_Throws()
        {
            var shell = NewShell();

            Assert.Throws<ArgumentNullException>(() => Initialize(shell, null));
            Assert.That(shell.Router, Is.Null);
        }

        [Test]
        public void Initialize_WithoutAClient_StillBindsTheRouter()
        {
            // The public overload accepts a null client for hosts that call Enqueue themselves.
            var shell = NewShell();

            shell.Initialize((Cuvara.Netcode.Client.NetworkClient)null, Router);

            Assert.That(shell.Router, Is.SameAs(Router));
            Assert.DoesNotThrow(() => shell.Step());
        }
    }
}
