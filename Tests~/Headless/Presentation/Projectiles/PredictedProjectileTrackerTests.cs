using System;
using System.Collections.Generic;
using Cuvara.Netcode.Presentation.Projectiles;
using NUnit.Framework;

namespace Cuvara.Netcode.Tests.Headless.Presentation.Projectiles
{
    /// <summary>
    /// Begin / Update / End derivation and end reasons of <see cref="PredictedProjectileTracker"/>.
    /// Each test states its expected callbacks first, then drives frames and compares.
    /// </summary>
    public sealed class PredictedProjectileTrackerTests
    {
        private sealed class RecordingSink : IPredictedProjectileSink
        {
            public readonly List<string> Log = new List<string>();
            public int Begins, Updates, Ends;

            public void OnBegin(uint spawnSeq) { Begins++; Log.Add("B" + spawnSeq); }
            public void OnUpdate(uint spawnSeq) { Updates++; Log.Add("U" + spawnSeq); }
            public void OnEnd(uint spawnSeq, PredictedProjectileEndReason reason, string entityId)
            {
                Ends++;
                Log.Add("E" + spawnSeq + ":" + reason + (entityId != null ? ":" + entityId : ""));
            }
        }

        private static void Frame(PredictedProjectileTracker t, params uint[] held)
        {
            t.BeginFrame();
            foreach (var s in held) t.Hold(s);
            t.EndFrame();
        }

        [Test]
        public void NullSink_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new PredictedProjectileTracker(null));
        }

        [Test]
        public void NewThenHeld_BeginsThenUpdates()
        {
            // Expected: frame 1 begin, frame 2 update, count 1.
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);

            t.BeginFrame();
            bool first = t.Hold(7);
            t.EndFrame();
            t.BeginFrame();
            bool second = t.Hold(7);
            t.EndFrame();

            Assert.That(first, Is.True);
            Assert.That(second, Is.False);
            Assert.That(sink.Log, Is.EqualTo(new[] { "B7", "U7" }));
            Assert.That(t.Count, Is.EqualTo(1));
        }

        [Test]
        public void HandedOver_EndsWithEntityId()
        {
            // Expected: begin, then on the frame it leaves the held set, end HandedOver "ent_9".
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 3);

            t.BeginFrame();
            Assert.That(t.MarkHandedOver(3, "ent_9"), Is.True);
            t.EndFrame();

            Assert.That(sink.Log, Is.EqualTo(new[] { "B3", "E3:HandedOver:ent_9" }));
            Assert.That(t.Count, Is.EqualTo(0));
            Assert.That(t.IsTracked(3), Is.False);
        }

        [Test]
        public void Unconfirmed_EndsWithoutEntityId()
        {
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 4);

            t.BeginFrame();
            Assert.That(t.MarkUnconfirmed(4), Is.True);
            t.EndFrame();

            Assert.That(sink.Log, Is.EqualTo(new[] { "B4", "E4:Unconfirmed" }));
        }

        [Test]
        public void NoMark_EndsAsRemoved()
        {
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 5);

            Frame(t);

            Assert.That(sink.Log, Is.EqualTo(new[] { "B5", "E5:Removed" }));
        }

        [Test]
        public void Clear_EndsAllWithReset()
        {
            // Expected: three begins, then three Reset ends, empty afterwards.
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 1, 2, 3);

            t.Clear();

            Assert.That(sink.Begins, Is.EqualTo(3));
            Assert.That(sink.Ends, Is.EqualTo(3));
            Assert.That(sink.Log.FindAll(s => s.StartsWith("E")), Is.EquivalentTo(new[] { "E1:Reset", "E2:Reset", "E3:Reset" }));
            Assert.That(t.Count, Is.EqualTo(0));
        }

        [Test]
        public void ReHoldOfMarkedSeq_WithdrawsMark()
        {
            // Expected: marked then held again the same frame -> update, no end; a later
            // unmarked drop ends as Removed, not HandedOver.
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 6);

            t.BeginFrame();
            t.MarkHandedOver(6, "ent_1");
            bool isNew = t.Hold(6);
            t.EndFrame();
            Frame(t);

            Assert.That(isNew, Is.False);
            Assert.That(sink.Log, Is.EqualTo(new[] { "B6", "U6", "E6:Removed" }));
        }

        [Test]
        public void LaterMark_Wins()
        {
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 8);

            t.BeginFrame();
            t.MarkHandedOver(8, "ent_2");
            t.MarkUnconfirmed(8);
            t.EndFrame();

            Assert.That(sink.Log[sink.Log.Count - 1], Is.EqualTo("E8:Unconfirmed"));
        }

        [Test]
        public void MarkForUntrackedSeq_IsIgnored()
        {
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);

            Assert.That(t.MarkHandedOver(99, "ent"), Is.False);
            Assert.That(t.MarkUnconfirmed(99), Is.False);
            Frame(t);

            Assert.That(sink.Log, Is.Empty);
        }

        [Test]
        public void SeqHeldAfterEnd_BeginsAgain()
        {
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 2);
            Frame(t);

            t.BeginFrame();
            bool isNew = t.Hold(2);
            t.EndFrame();

            Assert.That(isNew, Is.True);
            Assert.That(sink.Log, Is.EqualTo(new[] { "B2", "E2:Removed", "B2" }));
        }

        [Test]
        public void MixedFrame_EndsOnlyDroppedSeqs_KeepsOthers()
        {
            // Expected: seqs 1,2,3 begin; frame 2 holds only 2 -> 1 and 3 end Removed; 2 updates.
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            Frame(t, 1, 2, 3);

            Frame(t, 2);

            Assert.That(sink.Updates, Is.EqualTo(1));
            Assert.That(sink.Log.FindAll(s => s.StartsWith("E")), Is.EquivalentTo(new[] { "E1:Removed", "E3:Removed" }));
            Assert.That(t.IsTracked(2), Is.True);
            Assert.That(t.Count, Is.EqualTo(1));
        }

        [Test]
        public void GrowsPastInitialCapacity()
        {
            var sink = new RecordingSink();
            var t = new PredictedProjectileTracker(sink);
            var seqs = new uint[100];
            for (uint i = 0; i < 100; i++) seqs[i] = i + 1;

            Frame(t, seqs);
            Frame(t, seqs);

            Assert.That(t.Count, Is.EqualTo(100));
            Assert.That(sink.Begins, Is.EqualTo(100));
            Assert.That(sink.Updates, Is.EqualTo(100));
        }

        private sealed class ClearingSink : IPredictedProjectileSink
        {
            public PredictedProjectileTracker Tracker;
            public bool ClearOnEnd;
            public bool EndFrameOnEnd;
            public readonly List<uint> Ended = new List<uint>();

            public void OnBegin(uint spawnSeq) { }
            public void OnUpdate(uint spawnSeq) { }
            public void OnEnd(uint spawnSeq, PredictedProjectileEndReason reason, string entityId)
            {
                Ended.Add(spawnSeq);
                if (ClearOnEnd) Tracker.Clear();
                if (EndFrameOnEnd) Tracker.EndFrame();
            }
        }

        [Test]
        public void ClearCalledFromOnEnd_DuringEndFrame_EndsEachSeqExactlyOnce()
        {
            // Expected: seqs 1,2,3 dropped; the first OnEnd calls Clear, which ends the other two;
            // the outer EndFrame then finds nothing left. No exception, three ends, empty tracker.
            var sink = new ClearingSink();
            var t = new PredictedProjectileTracker(sink);
            sink.Tracker = t;
            Frame(t, 1, 2, 3);
            sink.ClearOnEnd = true;

            t.BeginFrame();
            Assert.DoesNotThrow(() => t.EndFrame());

            Assert.That(sink.Ended, Is.EquivalentTo(new uint[] { 1, 2, 3 }));
            Assert.That(sink.Ended.Count, Is.EqualTo(3));
            Assert.That(t.Count, Is.EqualTo(0));
        }

        [Test]
        public void ClearCalledFromOnEnd_DuringClear_EndsEachSeqExactlyOnce()
        {
            var sink = new ClearingSink();
            var t = new PredictedProjectileTracker(sink);
            sink.Tracker = t;
            Frame(t, 1, 2, 3, 4);
            sink.ClearOnEnd = true;

            Assert.DoesNotThrow(() => t.Clear());

            Assert.That(sink.Ended, Is.EquivalentTo(new uint[] { 1, 2, 3, 4 }));
            Assert.That(sink.Ended.Count, Is.EqualTo(4));
            Assert.That(t.Count, Is.EqualTo(0));
        }

        [Test]
        public void EndFrameCalledFromOnEnd_DuringEndFrame_EndsEachSeqExactlyOnce()
        {
            // Seq 4 stays held; 1,2,3 drop. The nested EndFrame ends the remaining dropped ones.
            var sink = new ClearingSink();
            var t = new PredictedProjectileTracker(sink);
            sink.Tracker = t;
            Frame(t, 1, 2, 3, 4);
            sink.EndFrameOnEnd = true;

            t.BeginFrame();
            t.Hold(4);
            Assert.DoesNotThrow(() => t.EndFrame());

            Assert.That(sink.Ended, Is.EquivalentTo(new uint[] { 1, 2, 3 }));
            Assert.That(sink.Ended.Count, Is.EqualTo(3));
            Assert.That(t.IsTracked(4), Is.True);
            Assert.That(t.Count, Is.EqualTo(1));
        }

        private sealed class CountingSink : IPredictedProjectileSink
        {
            public int Calls;
            public void OnBegin(uint spawnSeq) { Calls++; }
            public void OnUpdate(uint spawnSeq) { Calls++; }
            public void OnEnd(uint spawnSeq, PredictedProjectileEndReason reason, string entityId) { Calls++; }
        }

        [Test]
        public void SteadyState_DoesNotAllocate()
        {
            // Expected: after warming up to the peak of 8 live shots, a churn of fire / hand over /
            // expire frames allocates zero bytes on this thread.
            var sink = new CountingSink();
            var t = new PredictedProjectileTracker(sink);
            const string entityId = "ent_1";

            uint next = 1;
            void Churn(int frames)
            {
                for (int f = 0; f < frames; f++)
                {
                    t.BeginFrame();
                    for (uint s = next > 6 ? next - 6 : 1; s < next; s++) t.Hold(s);
                    t.Hold(next);
                    if (next > 7) t.MarkHandedOver(next - 7, entityId);
                    t.EndFrame();
                    next++;
                }
            }

            Churn(200);
            GC.Collect();
            GC.WaitForPendingFinalizers();

            long before = GC.GetAllocatedBytesForCurrentThread();
            Churn(500);
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(sink.Calls, Is.GreaterThan(0));
            Assert.That(after - before, Is.EqualTo(0));
        }
    }
}
