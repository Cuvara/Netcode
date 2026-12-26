using System;
using System.Text.RegularExpressions;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.GameObjects.Entities.Tests.Editor
{
    public sealed class GameEventRouterTests : EntityTestRig
    {
        [Test]
        public void DamageEvent_ReachesTargetExactlyOnce_AsTarget()
        {
            // Expected: e1 gets 1 delivery (Target) with amount 7; e2 gets 1 (Source); e3 gets 0.
            // Router: DeliveredCount 2, PendingCount 0, DroppedCount 0, over three Flush calls.
            var e1 = Spawn("e1");
            var e2 = Spawn("e2");
            var e3 = Spawn("e3");
            var r1 = new EntityRecorder(e1);
            var r2 = new EntityRecorder(e2);
            var r3 = new EntityRecorder(e3);

            Router.Enqueue(SnapshotOf(Damage("e2", "e1", 7)));
            int first = Router.Flush();
            int second = Router.Flush();
            int third = Router.Flush();

            Assert.That(first, Is.EqualTo(2));
            Assert.That(second, Is.EqualTo(0));
            Assert.That(third, Is.EqualTo(0));
            Assert.That(r1.Events.Count, Is.EqualTo(1));
            Assert.That(r1.Roles[0], Is.EqualTo(GameEventRole.Target));
            Assert.That(r1.Events[0].Type, Is.EqualTo(GameEventType.Damage));
            Assert.That(r1.Events[0].Amount, Is.EqualTo(7));
            Assert.That(r2.Events.Count, Is.EqualTo(1));
            Assert.That(r2.Roles[0], Is.EqualTo(GameEventRole.Source));
            Assert.That(r3.Events.Count, Is.EqualTo(0));
            Assert.That(Router.DeliveredCount, Is.EqualTo(2));
            Assert.That(Router.PendingCount, Is.EqualTo(0));
            Assert.That(Router.DroppedCount, Is.EqualTo(0));
        }

        [Test]
        public void EventForTargetSpawnedBeforeNextFlush_IsDeliveredOnce()
        {
            // Expected: first Flush delivers 0 and keeps the event pending (1). The target spawns.
            // Second Flush delivers 1 (Target). Third delivers 0. Dropped stays 0.
            Router.Enqueue(Damage(null, "late", 3));

            Assert.That(Router.Flush(), Is.EqualTo(0));
            Assert.That(Router.PendingCount, Is.EqualTo(1));

            var late = Spawn("late");
            var recorder = new EntityRecorder(late);

            Assert.That(Router.Flush(), Is.EqualTo(1));
            Assert.That(Router.Flush(), Is.EqualTo(0));
            Assert.That(recorder.Events.Count, Is.EqualTo(1));
            Assert.That(recorder.Roles[0], Is.EqualTo(GameEventRole.Target));
            Assert.That(Router.PendingCount, Is.EqualTo(0));
            Assert.That(Router.DroppedCount, Is.EqualTo(0));
        }

        [Test]
        public void EventForNeverSpawnedTarget_IsDroppedAfterRetryFlushes()
        {
            // retryFlushes = 1. Expected: Flush 1 keeps it (pending 1, dropped 0). Flush 2 drops it
            // (pending 0, dropped 1). Delivered stays 0. A later spawn of the id receives nothing.
            Router.Enqueue(Damage("ghost-a", "ghost-b"));

            Router.Flush();
            Assert.That(Router.PendingCount, Is.EqualTo(1));
            Assert.That(Router.DroppedCount, Is.EqualTo(0));

            Router.Flush();
            Assert.That(Router.PendingCount, Is.EqualTo(0));
            Assert.That(Router.DroppedCount, Is.EqualTo(1));
            Assert.That(Router.DeliveredCount, Is.EqualTo(0));

            var recorder = new EntityRecorder(Spawn("ghost-b"));
            Router.Flush();
            Assert.That(recorder.Events.Count, Is.EqualTo(0));
        }

        [Test]
        public void PartiallyDeliveredEvent_DoesNotRepeatTheReachedParty()
        {
            // Target present, source arrives one flush later. Expected: target once (flush 1),
            // source once (flush 2); nothing in flush 3; dropped 0.
            var target = new EntityRecorder(Spawn("t"));
            Router.Enqueue(Damage("s", "t"));

            Assert.That(Router.Flush(), Is.EqualTo(1));
            var source = new EntityRecorder(Spawn("s"));
            Assert.That(Router.Flush(), Is.EqualTo(1));
            Assert.That(Router.Flush(), Is.EqualTo(0));

            Assert.That(target.Events.Count, Is.EqualTo(1));
            Assert.That(source.Events.Count, Is.EqualTo(1));
            Assert.That(Router.DroppedCount, Is.EqualTo(0));
        }

        [Test]
        public void SelfInflictedEvent_ReachesTheEntityOnlyOnce_AsTarget()
        {
            // Source == target. Expected: one delivery, role Target.
            var recorder = new EntityRecorder(Spawn("solo"));

            Router.Enqueue(Damage("solo", "solo"));

            Assert.That(Router.Flush(), Is.EqualTo(1));
            Assert.That(recorder.Roles.Count, Is.EqualTo(1));
            Assert.That(recorder.Roles[0], Is.EqualTo(GameEventRole.Target));
        }

        [Test]
        public void EventWithoutSource_StillReachesTheTarget()
        {
            // Source empty (not visible to this client). Expected: target gets it, nothing else.
            var recorder = new EntityRecorder(Spawn("victim"));

            Router.Enqueue(Damage("", "victim"));

            Assert.That(Router.Flush(), Is.EqualTo(1));
            Assert.That(recorder.Events.Count, Is.EqualTo(1));
            Assert.That(Router.PendingCount, Is.EqualTo(0));
        }

        [Test]
        public void UnspecifiedEvent_IsIgnored()
        {
            // Expected: not queued (pending 0), nothing delivered, nothing dropped.
            var recorder = new EntityRecorder(Spawn("a"));

            Router.Enqueue(new ResolvedGameEvent(
                GameEventType.Unspecified, "b", "a", 1, 0u, GameEventFlags.None));

            Assert.That(Router.PendingCount, Is.EqualTo(0));
            Assert.That(Router.Flush(), Is.EqualTo(0));
            Assert.That(recorder.Events.Count, Is.EqualTo(0));
            Assert.That(Router.DroppedCount, Is.EqualTo(0));
        }

        [Test]
        public void Clear_DropsPendingEvents_AndKeepsCounters()
        {
            // Expected: after Clear pending is 0, the earlier delivery count (1) is kept, and the
            // cleared event is never delivered, not even to an entity that spawns afterwards.
            var a = new EntityRecorder(Spawn("a"));
            Router.Enqueue(Damage("", "a"));
            Router.Flush();
            Assert.That(Router.DeliveredCount, Is.EqualTo(1));

            Router.Enqueue(Damage("", "later"));
            Assert.That(Router.PendingCount, Is.EqualTo(1));

            Router.Clear();
            Assert.That(Router.PendingCount, Is.EqualTo(0));
            Assert.That(Router.DeliveredCount, Is.EqualTo(1));

            var later = new EntityRecorder(Spawn("later"));
            Router.Flush();
            Assert.That(later.Events.Count, Is.EqualTo(0));
            Assert.That(a.Events.Count, Is.EqualTo(1));
        }

        [Test]
        public void ThrowingHandler_DoesNotStopDeliveryToAnotherSubscriber()
        {
            // Expected: the first subscriber throws and is logged; the second still gets the event
            // once; Flush itself does not throw.
            var entity = Spawn("e1");
            int secondCalls = 0;
            entity.GameEventReceived += (_, __, ___) => throw new InvalidOperationException("boom");
            entity.GameEventReceived += (_, __, ___) => secondCalls++;
            LogAssert.Expect(LogType.Exception, new Regex("boom"));

            Router.Enqueue(Damage("", "e1"));

            Assert.DoesNotThrow(() => Router.Flush());
            Assert.That(secondCalls, Is.EqualTo(1));
        }

        [Test]
        public void EventEnqueuedByAHandler_WaitsForTheNextFlush()
        {
            // Expected: Flush 1 delivers the first event (1) and not the one its handler enqueues;
            // Flush 2 delivers that one (1).
            var entity = Spawn("e1");
            int received = 0;
            entity.GameEventReceived += (_, e, __) =>
            {
                received++;
                if (e.Amount == 1)
                {
                    Router.Enqueue(Damage("", "e1", 2));
                }
            };

            Router.Enqueue(Damage("", "e1", 1));

            Assert.That(Router.Flush(), Is.EqualTo(1));
            Assert.That(received, Is.EqualTo(1));
            Assert.That(Router.PendingCount, Is.EqualTo(1));
            Assert.That(Router.Flush(), Is.EqualTo(1));
            Assert.That(received, Is.EqualTo(2));
        }

        [Test]
        public void ClearInsideHandler_DropsTheRest_WithoutThrowing()
        {
            // Expected: the handler of the first event clears the router; the second queued event is
            // not delivered, pending ends at 0.
            var entity = Spawn("e1");
            int received = 0;
            entity.GameEventReceived += (_, __, ___) =>
            {
                received++;
                Router.Clear();
            };

            Router.Enqueue(Damage("", "e1", 1));
            Router.Enqueue(Damage("", "e1", 2));

            Assert.DoesNotThrow(() => Router.Flush());
            Assert.That(received, Is.EqualTo(1));
            Assert.That(Router.PendingCount, Is.EqualTo(0));
        }

        [Test]
        public void Registry_IsKeyedByServerId_AndSurvivesPoolReuse()
        {
            // The pool hands the same GameObject to a second entity after a despawn. Expected: an
            // event for the old id reaches nobody, an event for the new id reaches the reused
            // object exactly once.
            var first = Spawn("old");
            var instance = first.gameObject;
            Views.Despawn("old");
            var second = Spawn("new");
            Assert.That(second.gameObject, Is.SameAs(instance), "test premise: the pool reused the object");

            var recorder = new EntityRecorder(second);
            Router.Enqueue(Damage("", "old"));
            Router.Enqueue(Damage("", "new"));
            Router.Flush();
            Router.Flush();

            Assert.That(recorder.Events.Count, Is.EqualTo(1));
            Assert.That(recorder.Events[0].TargetId, Is.EqualTo("new"));
            Assert.That(Router.DroppedCount, Is.EqualTo(1));
        }
    }
}
