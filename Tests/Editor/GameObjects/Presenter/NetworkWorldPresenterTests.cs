using System;
using System.Collections.Generic;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using Cuvara.Netcode.World;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Presenter.Tests.Editor
{
    /// <summary>
    /// Covers the MonoBehaviour wiring: <see cref="NetworkWorldPresenter"/> and
    /// <see cref="NetworkInputSender"/> own the lifecycle and forward to the shared core.
    /// The frame order and the reset logic are tested headless, not here.
    /// </summary>
    /// <remarks>
    /// Unity does not run <c>Update</c> or <c>OnDestroy</c> on these components in Edit Mode, so
    /// the tests drive frames through the internal <c>Step</c> and teardown through the internal
    /// <c>Shutdown</c>, which <c>OnDestroy</c> calls.
    /// </remarks>
    [TestFixture]
    public sealed class NetworkWorldPresenterTests
    {
        private const string LocalId = "local-user";

        private sealed class FakeSession : IPresentationSession
        {
            private Action _reconnected;

            public int ReconnectedSubscribers { get; private set; }
            public bool InWorld { get; set; } = true;
            public object Session { get; set; } = new object();
            public WorldState World { get; } = new WorldState();
            public string UserId { get; set; } = LocalId;
            public uint ServerProtocolVersion { get; set; } = 3u;
            public uint TickRate { get; set; } = 30u;
            public long RoundTripMs { get; set; }
            public readonly List<InputMessage> Sent = new List<InputMessage>();

            public void SendInput(InputMessage input) => Sent.Add(input);

            public event Action Reconnected
            {
                add { ReconnectedSubscribers++; _reconnected += value; }
                remove { ReconnectedSubscribers--; _reconnected -= value; }
            }
        }

        private sealed class RecordingView : IEntityView
        {
            public readonly List<string> Spawned = new List<string>();

            public void Spawn(string id, bool isLocal, string type) => Spawned.Add(id);

            public void Despawn(string id) => Spawned.Remove(id);

            public void SetState(string id, float x, float y, int hp, int maxHp)
            {
            }
        }

        private sealed class FakeInput : IGameplayInput
        {
            public void ReadMove(out float moveX, out float moveY)
            {
                moveX = 1f;
                moveY = 0f;
            }

            public bool JumpPressed() => false;

            public bool CastPressed() => false;
        }

        private readonly List<GameObject> _created = new List<GameObject>();
        private FakeSession _session;
        private RecordingView _view;
        private WorldViewBinder _binder;
        private GameObject _go;
        private NetworkWorldPresenter _presenter;

        [SetUp]
        public void SetUp()
        {
            _session = new FakeSession();
            _view = new RecordingView();
            _binder = new WorldViewBinder(_view);
            _go = NewObject("presenter");
            _presenter = _go.AddComponent<NetworkWorldPresenter>();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _created)
            {
                if (go != null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                }
            }

            _created.Clear();
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        private void ApplyLocalEntity()
        {
            _session.World.Apply(new ResolvedSnapshot(
                1, 0L, true, new[] { new ResolvedEntity(LocalId, "player", 0f, 0f, 100, 100) }, new string[0]));
        }

        [Test]
        public void StepBeforeInitializeIsANoOp()
        {
            Assert.That(_presenter.Core, Is.Null);

            Assert.DoesNotThrow(() => _presenter.Step(0.016f));

            Assert.That(_presenter.Core, Is.Null);
        }

        [Test]
        public void InitializeSubscribesToReconnectedOnce()
        {
            _presenter.Initialize(_session, _binder);

            Assert.That(_presenter.Core, Is.Not.Null);
            Assert.That(_session.ReconnectedSubscribers, Is.EqualTo(1));
        }

        [Test]
        public void ReinitializeReleasesThePreviousSubscription()
        {
            _presenter.Initialize(_session, _binder);
            var first = _presenter.Core;

            _presenter.Initialize(_session, _binder);

            Assert.That(_presenter.Core, Is.Not.SameAs(first));
            Assert.That(_session.ReconnectedSubscribers, Is.EqualTo(1),
                "re-initialising must dispose the old core, not stack a second subscription");
        }

        [Test]
        public void ShutdownReleasesTheSubscriptionAndTheCore()
        {
            _presenter.Initialize(_session, _binder);

            _presenter.Shutdown();

            Assert.That(_presenter.Core, Is.Null);
            Assert.That(_session.ReconnectedSubscribers, Is.EqualTo(0));
            Assert.DoesNotThrow(() => _presenter.Step(0.016f), "a frame after shutdown is a no-op");
        }

        [Test]
        public void DestroyingTheObjectLeavesNoSubscription()
        {
            _presenter.Initialize(_session, _binder);

            // OnDestroy only runs in Edit Mode on ExecuteAlways components; Shutdown is what it calls.
            _presenter.Shutdown();
            UnityEngine.Object.DestroyImmediate(_go);

            Assert.That(_session.ReconnectedSubscribers, Is.EqualTo(0));
        }

        [Test]
        public void AFrameInWorldSpawnsTheLocalEntityThroughTheBinder()
        {
            ApplyLocalEntity();
            _presenter.Initialize(_session, _binder);

            _presenter.Step(0.016f);

            Assert.That(_view.Spawned, Is.EqualTo(new[] { LocalId }));
        }

        [Test]
        public void AFrameOutsideTheWorldSpawnsNothing()
        {
            ApplyLocalEntity();
            _session.InWorld = false;
            _presenter.Initialize(_session, _binder);

            _presenter.Step(0.016f);

            Assert.That(_view.Spawned, Is.Empty);
        }

        [Test]
        public void InputSenderEgressSendsThroughTheSessionAfterBind()
        {
            var sender = _go.AddComponent<NetworkInputSender>();
            sender.Source = new FakeInput();
            _presenter.InputSender = sender;
            Assert.That(sender.Egress, Is.Null, "no egress before the presenter binds it");

            _presenter.Initialize(_session, _binder);

            Assert.That(sender.Egress, Is.Not.Null);
            Assert.That(_session.Sent, Is.Empty, "binding sends nothing by itself");

            _presenter.Step(0.016f);

            Assert.That(_session.Sent, Has.Count.GreaterThanOrEqualTo(1),
                "the first frame in world is due at once and must send through the session");
            Assert.That(_session.Sent[0].MoveX, Is.EqualTo(1f));
            Assert.That(_session.Sent[0].Tick, Is.EqualTo(1L));
        }

        [Test]
        public void InputSenderWithoutASourceBindsNoEgress()
        {
            var sender = _go.AddComponent<NetworkInputSender>();
            _presenter.InputSender = sender;

            _presenter.Initialize(_session, _binder);
            _presenter.Step(0.016f);

            Assert.That(sender.Egress, Is.Null);
            Assert.That(_session.Sent, Is.Empty);
        }

        [Test]
        public void ThePresenterWorksWithoutAnInputSender()
        {
            ApplyLocalEntity();

            _presenter.Initialize(_session, _binder);

            Assert.DoesNotThrow(() => _presenter.Step(0.016f));
            Assert.That(_session.Sent, Is.Empty);
        }
    }
}
