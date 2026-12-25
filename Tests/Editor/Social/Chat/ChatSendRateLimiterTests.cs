using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class ChatSendRateLimiterTests
    {
        private sealed class FakeClock
        {
            public double Seconds;
            public double Read() => Seconds;
        }

        [Test]
        public void Defaults_AreOnePerSecondBurstFive()
        {
            Assert.AreEqual(1.0, ChatLimits.DefaultMessagesPerSecond);
            Assert.AreEqual(5, ChatLimits.DefaultBurst);
            Assert.AreEqual(200, ChatLimits.MaxMessageLength);
            Assert.AreEqual('*', ChatLimits.MaskChar);
        }

        [Test]
        public void Burst_IsGranted_ThenRefused()
        {
            var clock = new FakeClock();
            var limiter = new ChatSendRateLimiter(1.0, 5, clock.Read);

            for (int i = 0; i < 5; i++)
                Assert.IsTrue(limiter.TryAcquire(), "token " + i);

            Assert.IsFalse(limiter.TryAcquire());
            Assert.IsFalse(limiter.TryAcquire());
        }

        [Test]
        public void Refills_AtTheRate()
        {
            var clock = new FakeClock();
            var limiter = new ChatSendRateLimiter(2.0, 3, clock.Read);
            for (int i = 0; i < 3; i++) Assert.IsTrue(limiter.TryAcquire());
            Assert.IsFalse(limiter.TryAcquire());

            clock.Seconds = 0.4; // 0.8 token: not enough
            Assert.IsFalse(limiter.TryAcquire());

            clock.Seconds = 0.5; // 1.0 token
            Assert.IsTrue(limiter.TryAcquire());
            Assert.IsFalse(limiter.TryAcquire());

            clock.Seconds = 100.0; // refill is capped at the burst
            for (int i = 0; i < 3; i++) Assert.IsTrue(limiter.TryAcquire());
            Assert.IsFalse(limiter.TryAcquire());
        }

        [Test]
        public void SecondsUntilNextToken_IsZeroWhenAvailable_ThenCountsDown()
        {
            var clock = new FakeClock();
            var limiter = new ChatSendRateLimiter(1.0, 2, clock.Read);
            Assert.AreEqual(0.0, limiter.SecondsUntilNextToken);

            Assert.IsTrue(limiter.TryAcquire());
            Assert.IsTrue(limiter.TryAcquire());
            Assert.AreEqual(1.0, limiter.SecondsUntilNextToken, 1e-9);

            clock.Seconds = 0.25;
            Assert.AreEqual(0.75, limiter.SecondsUntilNextToken, 1e-9);

            clock.Seconds = 1.0;
            Assert.AreEqual(0.0, limiter.SecondsUntilNextToken);
            Assert.IsTrue(limiter.TryAcquire());
        }

        [Test]
        public void RefusedCall_TakesNothing()
        {
            var clock = new FakeClock();
            var limiter = new ChatSendRateLimiter(1.0, 1, clock.Read);
            Assert.IsTrue(limiter.TryAcquire());
            Assert.IsFalse(limiter.TryAcquire());

            clock.Seconds = 1.0;
            Assert.IsTrue(limiter.TryAcquire());
        }

        [Test]
        public void ClockStepBack_AddsNoTokens()
        {
            var clock = new FakeClock { Seconds = 10.0 };
            var limiter = new ChatSendRateLimiter(1.0, 1, clock.Read);
            Assert.IsTrue(limiter.TryAcquire());

            clock.Seconds = 5.0;
            Assert.IsFalse(limiter.TryAcquire());

            clock.Seconds = 10.5;
            Assert.IsFalse(limiter.TryAcquire());
            clock.Seconds = 11.0;
            Assert.IsTrue(limiter.TryAcquire());
        }

        [TestCase(0.0, 5)]
        [TestCase(-1.0, 5)]
        [TestCase(double.NaN, 5)]
        [TestCase(double.PositiveInfinity, 5)]
        [TestCase(1.0, 0)]
        [TestCase(1.0, -3)]
        public void InvalidArguments_Throw(double rate, int burst)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ChatSendRateLimiter(rate, burst));
        }

        [Test]
        public void DefaultClock_GrantsBurstWithoutRefillInstantly()
        {
            var limiter = new ChatSendRateLimiter(0.001, 3);
            for (int i = 0; i < 3; i++) Assert.IsTrue(limiter.TryAcquire());
            Assert.IsFalse(limiter.TryAcquire());
            Assert.Greater(limiter.SecondsUntilNextToken, 0.0);
        }

        [Test]
        public void ParameterlessConstructor_UsesDefaults()
        {
            var limiter = new ChatSendRateLimiter();
            for (int i = 0; i < ChatLimits.DefaultBurst; i++) Assert.IsTrue(limiter.TryAcquire());
            Assert.IsFalse(limiter.TryAcquire());
        }

        [Test]
        public void ConcurrentTryAcquire_NeverGrantsMoreThanBurst()
        {
            const int burst = 5;
            const int threads = 8;
            const int attemptsPerThread = 500;
            var clock = new FakeClock(); // frozen: no refill
            var limiter = new ChatSendRateLimiter(1.0, burst, clock.Read);
            int granted = 0;
            using (var start = new ManualResetEventSlim(false))
            {
                var tasks = new Task[threads];
                for (int t = 0; t < threads; t++)
                {
                    tasks[t] = Task.Run(() =>
                    {
                        start.Wait();
                        for (int i = 0; i < attemptsPerThread; i++)
                        {
                            if (limiter.TryAcquire()) Interlocked.Increment(ref granted);
                        }
                    });
                }

                start.Set();
                Task.WaitAll(tasks);
            }

            Assert.AreEqual(burst, granted);
        }
    }
}
