using System.Collections;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.GameObjects.Entities;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.GameObjects.Tests.PlayMode
{
    /// <summary>
    /// Covers <see cref="NetworkGameEventRouter"/> flushing <see cref="GameEventRouter"/> from
    /// <c>LateUpdate</c>: game events reach the entity their id names, across frames, and ids no
    /// entity owns are ignored. No client is needed: the shell is initialized with a null client
    /// and the tests enqueue snapshots on the router, which is what a client's
    /// <c>SnapshotReceived</c> subscription does.
    /// </summary>
    public sealed class NetworkGameEventRouterPlayModeTests : EntityRig
    {
        private const int SettleFrames = 4;

        private static ResolvedGameEvent Damage(string sourceId, string targetId, int amount = 7) =>
            new ResolvedGameEvent(GameEventType.Damage, sourceId, targetId, amount, 0u, GameEventFlags.None);

        private static ResolvedSnapshot SnapshotOf(params ResolvedGameEvent[] events) =>
            new ResolvedSnapshot(1L, 0L, false, null, null, events);

        private NetworkGameEventRouter NewShell(GameEventRouter router, WorldPresenter presenter = null)
        {
            var shell = Track(new GameObject("event-router")).AddComponent<NetworkGameEventRouter>();
            shell.Initialize((NetworkClient)null, router, presenter);
            return shell;
        }

        [UnityTest]
        public IEnumerator Damage_ReachesOnlyTheTargetEntity_AcrossFrames()
        {
            var router = new GameEventRouter(Registry, 1);
            var e1 = Spawn("e1");
            var e2 = Spawn("e2");
            var recorder1 = new EntityRecorder(e1);
            var recorder2 = new EntityRecorder(e2);
            NewShell(router);

            router.Enqueue(SnapshotOf(Damage("", "e1", 5)));
            Assert.That(router.PendingCount, Is.EqualTo(1), "enqueue only queues; the flush is LateUpdate's");

            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(recorder1.Events.Count, Is.EqualTo(1));
            Assert.That(recorder1.Roles[0], Is.EqualTo(GameEventRole.Target));
            Assert.That(recorder1.Events[0].Amount, Is.EqualTo(5));
            Assert.That(recorder2.Events, Is.Empty, "an event for e1 must not reach e2");
            Assert.That(router.DeliveredCount, Is.EqualTo(1));
            Assert.That(router.PendingCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator SourceAndTarget_AreBothNotified_EachWithItsRole()
        {
            var router = new GameEventRouter(Registry, 1);
            var attacker = Spawn("attacker");
            var victim = Spawn("victim", "mob");
            var attackerRecorder = new EntityRecorder(attacker);
            var victimRecorder = new EntityRecorder(victim);
            NewShell(router);

            router.Enqueue(SnapshotOf(Damage("attacker", "victim", 9)));
            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(victimRecorder.Roles, Is.EqualTo(new[] { GameEventRole.Target }));
            Assert.That(attackerRecorder.Roles, Is.EqualTo(new[] { GameEventRole.Source }));
            Assert.That(router.DeliveredCount, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator EventsForUnknownIds_AreIgnored_ThenDropped()
        {
            var router = new GameEventRouter(Registry, 1);
            var bystander = Spawn("e1");
            var recorder = new EntityRecorder(bystander);
            NewShell(router);

            router.Enqueue(SnapshotOf(Damage("ghost-a", "ghost-b", 3)));
            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(recorder.Events, Is.Empty, "an unknown id must not be redirected to another entity");
            Assert.That(router.DeliveredCount, Is.EqualTo(0));
            Assert.That(router.DroppedCount, Is.EqualTo(1), "the event is dropped once its retry flushes pass");
            Assert.That(router.PendingCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator AnEventForAnEntityThatSpawnsALaterFrame_IsDeliveredOnceItExists()
        {
            var router = new GameEventRouter(Registry, 3);
            NewShell(router);

            router.Enqueue(SnapshotOf(Damage("", "late", 4)));
            yield return null;
            Assert.That(router.DeliveredCount, Is.EqualTo(0), "nobody owns the id yet");

            var late = Spawn("late");
            var recorder = new EntityRecorder(late);
            for (int i = 0; i < 2; i++) yield return null;

            Assert.That(recorder.Events.Count, Is.EqualTo(1));
            Assert.That(recorder.Roles[0], Is.EqualTo(GameEventRole.Target));
            Assert.That(router.DeliveredCount, Is.EqualTo(1));
            Assert.That(router.DroppedCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ADestroyedShell_StopsFlushing()
        {
            var router = new GameEventRouter(Registry, 1);
            var e1 = Spawn("e1");
            var recorder = new EntityRecorder(e1);
            var shell = NewShell(router);
            yield return null;

            Object.Destroy(shell.gameObject);
            for (int i = 0; i < 2; i++) yield return null;

            router.Enqueue(SnapshotOf(Damage("", "e1", 5)));
            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(recorder.Events, Is.Empty, "no LateUpdate flush once the shell is gone");
            Assert.That(router.PendingCount, Is.EqualTo(1));
        }

        [Test]
        public void ABeginningSession_ClearsTheEventsStillPending()
        {
            var session = new FakePresentationSession("local-user");
            var presenter = new WorldPresenter(session, new WorldViewBinder(Views));
            var router = new GameEventRouter(Registry, 3);
            NewShell(router, presenter);

            router.Enqueue(SnapshotOf(Damage("", "ghost", 5)));
            Assert.That(router.PendingCount, Is.EqualTo(1));

            presenter.Frame(0.016f);

            Assert.That(presenter.SessionsBegun, Is.EqualTo(1));
            Assert.That(router.PendingCount, Is.EqualTo(0),
                "events of the previous session must not reach entities of the next one");
            presenter.Dispose();
        }
    }
}
