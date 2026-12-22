using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Nakama.Tests.Editor.Connection
{
    /// <summary>Deterministic lifecycle coverage using the shared fake socket and injected scheduling.</summary>
    public sealed class NakamaSocialConnectionTests
    {
        /// <summary>The initial connect has two transitions and never reports a reconnect.</summary>
        [Test]
        public void FirstConnect_RaisesConnectingThenConnected()
        {
            var socket = new FakeSocialSocket();
            var states = new List<SocialConnectionState>();
            using var connection = new NakamaSocialConnection(socket);
            int reconnected = 0;
            connection.StateChanged += states.Add;
            connection.Reconnected += () => reconnected++;
            Assert.AreEqual(SocialConnectionState.Disconnected, connection.State);

            Complete(connection.ConnectAsync(CancellationToken.None));
            Complete(connection.ConnectAsync(CancellationToken.None));

            CollectionAssert.AreEqual(new[] { SocialConnectionState.Connecting, SocialConnectionState.Connected }, states);
            Assert.AreEqual(SocialConnectionState.Connected, connection.State);
            Assert.AreEqual(1, socket.CountCalls("Connect"));
            Assert.AreEqual(0, reconnected);
        }

        /// <summary>Initial transport failures preserve the mapped code and original exception.</summary>
        [TestCase(7, "banned by operator", SocialErrorCode.Banned)]
        [TestCase(8, "slow down", SocialErrorCode.RateLimited)]
        [TestCase(16, "unauthenticated", SocialErrorCode.NotConnected)]
        [TestCase(3, "bad session", SocialErrorCode.InvalidArgument)]
        public void FirstConnect_MapsTransportFailure(int code, string message, SocialErrorCode expected)
        {
            var original = new SocialTransportException(code, message);
            var socket = new FakeSocialSocket { OnConnect = _ => throw original };
            var states = new List<SocialConnectionState>();
            using var connection = new NakamaSocialConnection(socket);
            connection.StateChanged += states.Add;

            SocialException failure = Assert.Throws<SocialException>(() => Complete(connection.ConnectAsync(CancellationToken.None)));

            Assert.AreEqual(expected, failure.Code);
            Assert.AreSame(original, failure.InnerException);
            Assert.AreEqual(message, failure.Message);
            Assert.AreEqual(SocialConnectionState.Disconnected, connection.State);
            CollectionAssert.AreEqual(new[] { SocialConnectionState.Connecting, SocialConnectionState.Disconnected }, states);
        }

        /// <summary>A concurrent initial call is rejected while the original attempt retains its token.</summary>
        [Test]
        public void ConcurrentConnect_IsRejectedWithoutASecondSocketAttempt()
        {
            var pending = new UniTaskCompletionSource();
            var socket = new FakeSocialSocket { OnConnect = _ => pending.Task };
            using var connection = new NakamaSocialConnection(socket);
            UniTask first = connection.ConnectAsync(CancellationToken.None);

            Assert.Throws<InvalidOperationException>(() => Complete(connection.ConnectAsync(CancellationToken.None)));
            Assert.AreEqual(1, socket.CountCalls("Connect"));
            pending.TrySetResult();
            Complete(first);
            Assert.AreEqual(SocialConnectionState.Connected, connection.State);
        }

        /// <summary>An explicitly canceled initial attempt returns to Disconnected and can be retried.</summary>
        [Test]
        public void CanceledInitialConnect_ReturnsToDisconnected()
        {
            var pending = new UniTaskCompletionSource();
            var socket = new FakeSocialSocket { OnConnect = _ => pending.Task };
            using var cancellation = new CancellationTokenSource();
            using var connection = new NakamaSocialConnection(socket);
            var states = new List<SocialConnectionState>();
            connection.StateChanged += states.Add;
            UniTask first = connection.ConnectAsync(cancellation.Token);

            cancellation.Cancel();
            pending.TrySetCanceled(cancellation.Token);
            Assert.Catch<OperationCanceledException>(() => Complete(first));
            Assert.AreEqual(SocialConnectionState.Disconnected, connection.State);
            CollectionAssert.AreEqual(new[] { SocialConnectionState.Connecting, SocialConnectionState.Disconnected }, states);

            socket.OnConnect = null;
            Complete(connection.ConnectAsync(CancellationToken.None));
            Assert.AreEqual(SocialConnectionState.Connected, connection.State);
        }

        /// <summary>Retries wait before every attempt, apply deterministic jitter, and cap the delay.</summary>
        [TestCase(0.0, 80, 160, 240, 240)]
        [TestCase(0.5, 100, 200, 300, 300)]
        [TestCase(1.0, 120, 240, 300, 300)]
        public void Drop_ReconnectsWithBackoffAndJitter(double random, int first, int second, int third, int fourth)
        {
            var socket = new FakeSocialSocket();
            int connects = 0;
            socket.OnConnect = _ =>
            {
                connects++;
                if (connects >= 2 && connects <= 4)
                    throw new SocialTransportException(connects == 2 ? SocialTransportException.NotConnectedCode : 13, "temporary");
                return UniTask.CompletedTask;
            };
            var options = new SocialReconnectOptions
            {
                InitialDelay = TimeSpan.FromMilliseconds(100),
                MaxDelay = TimeSpan.FromMilliseconds(300),
                JitterFraction = 0.2,
                MaxAttempts = 5,
            };
            var delays = new List<TimeSpan>();
            var states = new List<SocialConnectionState>();
            using var connection = new NakamaSocialConnection(socket, options,
                (delay, token) => { token.ThrowIfCancellationRequested(); delays.Add(delay); return UniTask.CompletedTask; },
                () => random);
            int reconnected = 0;
            int failures = 0;
            connection.StateChanged += states.Add;
            connection.Reconnected += () => reconnected++;
            connection.ReconnectFailed += _ => failures++;

            Complete(connection.ConnectAsync(CancellationToken.None));
            socket.Drop();

            int[] expected = { first, second, third, fourth };
            Assert.AreEqual(expected.Length, delays.Count);
            for (int i = 0; i < expected.Length; i++)
                Assert.That(delays[i].TotalMilliseconds, Is.EqualTo(expected[i]).Within(0.001));
            CollectionAssert.AreEqual(new[]
            {
                SocialConnectionState.Connecting, SocialConnectionState.Connected,
                SocialConnectionState.Reconnecting, SocialConnectionState.Connected,
            }, states);
            Assert.AreEqual(5, socket.CountCalls("Connect"));
            Assert.AreEqual(1, reconnected);
            Assert.AreEqual(0, failures);
        }

        /// <summary>A ban or an unauthenticated result after binding refresh stops on the first retry.</summary>
        [TestCase(7, "banned by operator", SocialErrorCode.Banned)]
        [TestCase(16, "unauthenticated after refresh", SocialErrorCode.NotConnected)]
        public void PermanentFailure_StopsAndReportsOnce(int code, string message, SocialErrorCode expected)
        {
            var socket = new FakeSocialSocket();
            var delays = new List<TimeSpan>();
            using var connection = new NakamaSocialConnection(socket, FastOptions(),
                (delay, _) => { delays.Add(delay); return UniTask.CompletedTask; });
            var failures = new List<SocialException>();
            connection.ReconnectFailed += failures.Add;
            Complete(connection.ConnectAsync(CancellationToken.None));
            socket.OnConnect = _ => throw new SocialTransportException(code, message);

            socket.Drop();
            socket.Drop();

            Assert.AreEqual(1, failures.Count);
            Assert.AreEqual(expected, failures[0].Code);
            Assert.AreEqual(1, delays.Count);
            Assert.AreEqual(2, socket.CountCalls("Connect"));
            Assert.AreEqual(SocialConnectionState.Disconnected, connection.State);
        }

        /// <summary>The attempt limit counts socket calls and reports the last mapped failure once.</summary>
        [Test]
        public void MaxAttempts_ReportsOneFailure()
        {
            var socket = new FakeSocialSocket();
            using var connection = new NakamaSocialConnection(socket, FastOptions(3), (_, _) => UniTask.CompletedTask);
            var failures = new List<SocialException>();
            connection.ReconnectFailed += failures.Add;
            Complete(connection.ConnectAsync(CancellationToken.None));
            int retries = 0;
            socket.OnConnect = _ => throw new SocialTransportException(13, "temporary " + (++retries));

            socket.Drop();
            socket.Drop();

            Assert.AreEqual(3, retries);
            Assert.AreEqual(4, socket.CountCalls("Connect"));
            Assert.AreEqual(1, failures.Count);
            Assert.AreEqual(SocialErrorCode.Unknown, failures[0].Code);
            Assert.AreEqual("temporary 3", failures[0].Message);
            Assert.AreEqual(SocialConnectionState.Disconnected, connection.State);
        }

        /// <summary>A user close remains terminal even if more Closed events arrive.</summary>
        [Test]
        public void UserClose_NeverReconnectsAndIsIdempotent()
        {
            var socket = new FakeSocialSocket();
            int delays = 0;
            using var connection = new NakamaSocialConnection(socket, FastOptions(),
                (_, _) => { delays++; return UniTask.CompletedTask; });
            Complete(connection.ConnectAsync(CancellationToken.None));

            Complete(connection.CloseAsync());
            Complete(connection.CloseAsync());
            socket.Drop();

            Assert.AreEqual(0, delays);
            Assert.AreEqual(1, socket.CountCalls("Connect"));
            Assert.AreEqual(1, socket.CountCalls("Close"));
            Assert.AreEqual(SocialConnectionState.Closed, connection.State);
            Assert.Throws<InvalidOperationException>(() => Complete(connection.ConnectAsync(CancellationToken.None)));
        }

        /// <summary>A close or dispose cancels a pending delay without reporting recovery or failure.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void PendingRetryDelay_CloseOrDisposeCancels(bool dispose)
        {
            var socket = new FakeSocialSocket();
            using var delay = new PendingDelay();
            using var connection = new NakamaSocialConnection(socket, FastOptions(), delay.Wait);
            int reconnected = 0;
            int failed = 0;
            connection.Reconnected += () => reconnected++;
            connection.ReconnectFailed += _ => failed++;
            Complete(connection.ConnectAsync(CancellationToken.None));
            socket.Drop();
            Assert.AreEqual(SocialConnectionState.Reconnecting, connection.State);
            Assert.AreEqual(1, delay.Delays.Count);

            if (dispose) connection.Dispose();
            else Complete(connection.CloseAsync());
            socket.Drop();

            Assert.IsTrue(delay.LastToken.IsCancellationRequested);
            Assert.AreEqual(1, socket.CountCalls("Connect"));
            Assert.AreEqual(1, delay.Delays.Count);
            Assert.AreEqual(0, reconnected);
            Assert.AreEqual(0, failed);
            Assert.AreEqual(SocialConnectionState.Closed, connection.State);
        }

        /// <summary>A retry that completes despite cancellation cannot reopen a user-closed socket.</summary>
        [Test]
        public void UserClose_CancelsPendingSocketAttemptAndClosesLateSuccess()
        {
            var socket = new FakeSocialSocket();
            using var connection = new NakamaSocialConnection(socket, FastOptions(), (_, _) => UniTask.CompletedTask);
            Complete(connection.ConnectAsync(CancellationToken.None));
            var pending = new UniTaskCompletionSource();
            CancellationToken retryToken = default;
            socket.OnConnect = token => { retryToken = token; return pending.Task; };
            int reconnected = 0;
            connection.Reconnected += () => reconnected++;
            socket.Drop();

            Complete(connection.CloseAsync());
            Assert.IsTrue(retryToken.IsCancellationRequested);
            pending.TrySetResult();

            Assert.IsFalse(socket.IsConnected);
            Assert.AreEqual(0, reconnected);
            Assert.AreEqual(SocialConnectionState.Closed, connection.State);
            Assert.AreEqual(2, socket.CountCalls("Connect"));
        }

        /// <summary>A close from a state callback cancels recovery before its first delay.</summary>
        [Test]
        public void ReentrantClose_FromReconnectingStateStopsLoop()
        {
            var socket = new FakeSocialSocket();
            int delays = 0;
            using var connection = new NakamaSocialConnection(socket, FastOptions(),
                (_, _) => { delays++; return UniTask.CompletedTask; });
            var states = new List<SocialConnectionState>();
            connection.StateChanged += state =>
            {
                states.Add(state);
                if (state == SocialConnectionState.Reconnecting) Complete(connection.CloseAsync());
            };
            Complete(connection.ConnectAsync(CancellationToken.None));

            socket.Drop();

            CollectionAssert.AreEqual(new[]
            {
                SocialConnectionState.Connecting, SocialConnectionState.Connected,
                SocialConnectionState.Reconnecting, SocialConnectionState.Closed,
            }, states);
            Assert.AreEqual(0, delays);
            Assert.AreEqual(1, socket.CountCalls("Connect"));
        }

        /// <summary>A drop during the socket's Connected callback is not reported as a successful reconnect.</summary>
        [Test]
        public void CloseDuringSocketConnect_ConsumesTheRetryBudget()
        {
            var socket = new FakeSocialSocket();
            using var connection = new NakamaSocialConnection(socket, FastOptions(2), (_, _) => UniTask.CompletedTask);
            Complete(connection.ConnectAsync(CancellationToken.None));
            socket.Connected += socket.Drop;
            int failures = 0;
            int reconnected = 0;
            connection.ReconnectFailed += _ => failures++;
            connection.Reconnected += () => reconnected++;

            socket.Drop();

            Assert.AreEqual(0, reconnected);
            Assert.AreEqual(1, failures);
            Assert.AreEqual(3, socket.CountCalls("Connect"));
            Assert.AreEqual(SocialConnectionState.Disconnected, connection.State);
        }

        /// <summary>Options reject invalid ranges and non-finite floating point values.</summary>
        [Test]
        public void Options_ValidateAllProperties()
        {
            var options = new SocialReconnectOptions();
            Assert.Throws<ArgumentOutOfRangeException>(() => options.InitialDelay = TimeSpan.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => options.InitialDelay = options.MaxDelay + TimeSpan.FromTicks(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxDelay = TimeSpan.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxDelay = options.InitialDelay - TimeSpan.FromTicks(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxAttempts = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxAttempts = -1);
            foreach (double invalid in new[] { 0.0, 0.9, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => options.Multiplier = invalid);
            foreach (double invalid in new[] { -0.1, 1.1, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => options.JitterFraction = invalid);
        }

        /// <summary>The owner copies its options, keeping later caller changes out of a running policy.</summary>
        [Test]
        public void Options_AreCopiedAtConstruction()
        {
            var options = FastOptions(2);
            var socket = new FakeSocialSocket();
            using var connection = new NakamaSocialConnection(socket, options, (_, _) => UniTask.CompletedTask);
            options.MaxAttempts = 1;
            Complete(connection.ConnectAsync(CancellationToken.None));
            socket.OnConnect = _ => throw new SocialTransportException(13, "temporary");

            socket.Drop();

            Assert.AreEqual(3, socket.CountCalls("Connect"));
        }

        private static SocialReconnectOptions FastOptions(int maxAttempts = 5) => new SocialReconnectOptions
        {
            InitialDelay = TimeSpan.FromMilliseconds(1),
            MaxDelay = TimeSpan.FromMilliseconds(10),
            JitterFraction = 0,
            MaxAttempts = maxAttempts,
        };

        private static void Complete(UniTask task)
        {
            Assert.That(task.Status, Is.Not.EqualTo(UniTaskStatus.Pending), "This test must complete without pumping the Unity player loop.");
            task.GetAwaiter().GetResult();
        }

        private sealed class PendingDelay : IDisposable
        {
            private readonly List<CancellationTokenRegistration> _registrations = new List<CancellationTokenRegistration>();

            internal readonly List<TimeSpan> Delays = new List<TimeSpan>();
            internal CancellationToken LastToken;

            internal UniTask Wait(TimeSpan delay, CancellationToken token)
            {
                Delays.Add(delay);
                LastToken = token;
                var pending = new UniTaskCompletionSource();
                _registrations.Add(token.Register(() => pending.TrySetCanceled(token)));
                return pending.Task;
            }

            /// <summary>Releases the cancellation registrations held by this test delay.</summary>
            public void Dispose()
            {
                foreach (CancellationTokenRegistration registration in _registrations) registration.Dispose();
            }
        }
    }
}
