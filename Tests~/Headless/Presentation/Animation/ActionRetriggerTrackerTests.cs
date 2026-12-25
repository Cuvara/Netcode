using Cuvara.Netcode.Presentation.Animation;
using NUnit.Framework;
using SimAction = Shared.GameLogic.Components.EntityAction;

namespace Cuvara.Netcode.Tests.Headless.Presentation.Animation
{
    /// <summary>
    /// The once-per-occurrence rule of <see cref="ActionRetriggerTracker"/>. Each test states its
    /// expected counts first, then drives frames and compares.
    /// </summary>
    public sealed class ActionRetriggerTrackerTests
    {
        /// <summary>Feeds one frame; returns the reports it produced as (reported, retriggered).</summary>
        private static (bool reported, bool retriggered) Frame(ActionRetriggerTracker t, SimAction a, uint seq)
        {
            bool reported = t.Observe(a, seq, out bool retriggered);
            return (reported, retriggered);
        }

        [Test]
        public void FirstObserve_Reports_WithoutRetrigger()
        {
            // Expected: reported true, retriggered false, state recorded.
            var t = new ActionRetriggerTracker();
            Assert.That(t.IsInitialised, Is.False);

            var (reported, retriggered) = Frame(t, SimAction.Attacking, 5);

            Assert.That(reported, Is.True);
            Assert.That(retriggered, Is.False);
            Assert.That(t.IsInitialised, Is.True);
            Assert.That(t.ShownAction, Is.EqualTo(SimAction.Attacking));
            Assert.That(t.ShownActionSeq, Is.EqualTo(5u));
        }

        [Test]
        public void SameActionSameSeq_ManyFrames_ReportsOnlyOnce()
        {
            // Expected: 1 report in total (the first frame), 0 retriggers over 100 frames.
            var t = new ActionRetriggerTracker();
            int reports = 0, retriggers = 0;

            for (int i = 0; i < 100; i++)
            {
                var (reported, retriggered) = Frame(t, SimAction.Idle, 7);
                if (reported) reports++;
                if (retriggered) retriggers++;
            }

            Assert.That(reports, Is.EqualTo(1));
            Assert.That(retriggers, Is.EqualTo(0));
        }

        [Test]
        public void OneAttack_SeqChangesWhileAttacking_GivesExactlyOneRetrigger()
        {
            // Frames: Attacking seq 5 x3, then Attacking seq 6 x3.
            // Expected: reports = 2 (first frame, then the seq change); retriggers = 1.
            var t = new ActionRetriggerTracker();
            int reports = 0, retriggers = 0;

            for (int i = 0; i < 3; i++) Count(Frame(t, SimAction.Attacking, 5), ref reports, ref retriggers);
            for (int i = 0; i < 3; i++) Count(Frame(t, SimAction.Attacking, 6), ref reports, ref retriggers);

            Assert.That(reports, Is.EqualTo(2));
            Assert.That(retriggers, Is.EqualTo(1));
        }

        [Test]
        public void Transition_IdleToAttacking_IsNotARetrigger()
        {
            // Expected: the transition reports once with retriggered false, even though seq changed.
            var t = new ActionRetriggerTracker();
            Frame(t, SimAction.Idle, 0);

            var (reported, retriggered) = Frame(t, SimAction.Attacking, 1);

            Assert.That(reported, Is.True);
            Assert.That(retriggered, Is.False);
            Assert.That(t.ShownAction, Is.EqualTo(SimAction.Attacking));
        }

        [Test]
        public void SeqZero_NeverRetriggers()
        {
            // Expected: after the first report, 50 frames of Attacking seq 0 give 0 retriggers and no more reports.
            var t = new ActionRetriggerTracker();
            int reports = 0, retriggers = 0;

            for (int i = 0; i < 50; i++) Count(Frame(t, SimAction.Attacking, 0), ref reports, ref retriggers);

            Assert.That(reports, Is.EqualTo(1));
            Assert.That(retriggers, Is.EqualTo(0));
        }

        [Test]
        public void SeqWrap_MaxValueToZeroToOne_RetriggersOnSeqOne()
        {
            // Expected: MaxValue -> 0 gives no retrigger (zero is "no counter"); then seq 1 differs from the
            // recorded MaxValue and the action is the same: exactly 1 retrigger. Inequality, not greater-than.
            var t = new ActionRetriggerTracker();
            Frame(t, SimAction.Attacking, uint.MaxValue);

            var (reportedZero, retriggeredZero) = Frame(t, SimAction.Attacking, 0);
            var (reportedOne, retriggeredOne) = Frame(t, SimAction.Attacking, 1);

            Assert.That(reportedZero, Is.False);
            Assert.That(retriggeredZero, Is.False);
            Assert.That(reportedOne, Is.True);
            Assert.That(retriggeredOne, Is.True);
        }

        [Test]
        public void SeqGoingBackwards_StillRetriggers()
        {
            // Expected: 9 -> 3 on the same action retriggers (respawn or server restart reset the counter).
            var t = new ActionRetriggerTracker();
            Frame(t, SimAction.Attacking, 9);

            var (reported, retriggered) = Frame(t, SimAction.Attacking, 3);

            Assert.That(reported, Is.True);
            Assert.That(retriggered, Is.True);
        }

        [Test]
        public void Reset_NextObserveIsAChangeNotARetrigger()
        {
            // Expected: after Reset the tracker is uninitialised; the next Observe of the SAME action with a
            // different seq reports with retriggered false.
            var t = new ActionRetriggerTracker();
            Frame(t, SimAction.Attacking, 5);

            t.Reset();
            Assert.That(t.IsInitialised, Is.False);
            var (reported, retriggered) = Frame(t, SimAction.Attacking, 6);

            Assert.That(reported, Is.True);
            Assert.That(retriggered, Is.False);
        }

        [Test]
        public void TenAttacks_GiveExactlyTenRetriggers()
        {
            // Expected: an opening frame (seq 100) then ten more seq values, 3 frames each:
            // 11 reports, 10 retriggers. The count proves the tracker is not silently reporting zero.
            var t = new ActionRetriggerTracker();
            int reports = 0, retriggers = 0;

            for (int f = 0; f < 3; f++) Count(Frame(t, SimAction.Attacking, 100), ref reports, ref retriggers);
            for (uint attack = 1; attack <= 10; attack++)
            {
                for (int f = 0; f < 3; f++) Count(Frame(t, SimAction.Attacking, 100 + attack), ref reports, ref retriggers);
            }

            Assert.That(retriggers, Is.EqualTo(10));
            Assert.That(retriggers, Is.GreaterThan(0));
            Assert.That(reports, Is.EqualTo(11));
        }

        private static void Count((bool reported, bool retriggered) r, ref int reports, ref int retriggers)
        {
            if (r.reported) reports++;
            if (r.retriggered) retriggers++;
        }
    }
}
