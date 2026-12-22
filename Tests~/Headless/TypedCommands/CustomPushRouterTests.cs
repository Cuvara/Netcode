using System;
using System.Collections.Generic;
using NUnit.Framework;
using Cuvara.Netcode.Commands;
using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Tests.Headless.TypedCommands
{
    /// <summary>Typed push subscription by opcode, fed with pushes that crossed the real wire codec.</summary>
    public class CustomPushRouterTests
    {
        private const uint NoticeOpcode = 2000;
        private const uint ScoreOpcode = 2001;

        private static byte[] Text(string text) => new GreetReplyCodec().Encode(new GreetReply(text));

        [Test]
        public void TwoOpcodesReachTwoTypedHandlers()
        {
            var server = new FakeGameServer();
            var log = new RecordingLog();
            var router = new CustomPushRouter(log);
            var notices = new List<string>();
            var scores = new List<int>();
            router.Subscribe(NoticeOpcode, new GreetReplyCodec(), reply => notices.Add(reply.Text));
            router.Subscribe(ScoreOpcode, new NumberCodec(), scores.Add);

            Assert.IsTrue(router.Dispatch(server.Push(NoticeOpcode, Text("welcome"))));
            Assert.IsTrue(router.Dispatch(server.Push(ScoreOpcode, new NumberCodec().Encode(4200))));
            Assert.IsTrue(router.Dispatch(server.Push(NoticeOpcode, Text("bye"))));

            CollectionAssert.AreEqual(new[] { "welcome", "bye" }, notices);
            CollectionAssert.AreEqual(new[] { 4200 }, scores);
            Assert.AreEqual(0, router.DecodeFailures);
            Assert.IsEmpty(log.Warnings);
        }

        [Test]
        public void AnUnsubscribedOrNonCustomerOpcodeIsIgnored()
        {
            var server = new FakeGameServer();
            var router = new CustomPushRouter(new RecordingLog());
            int calls = 0;
            router.Subscribe(NoticeOpcode, new GreetReplyCodec(), _ => calls++);

            Assert.IsFalse(router.Dispatch(server.Push(ScoreOpcode, Text("x"))), "customer opcode, no subscriber");
            Assert.IsFalse(router.Dispatch(server.Push(5, Text("x"))), "platform opcode");
            Assert.IsFalse(router.Dispatch(server.Push(1000, Text("x"))), "request range");
            Assert.IsFalse(router.Dispatch(server.Push(3000, Text("x"))), "above the push range");

            Assert.AreEqual(0, calls);
            Assert.AreEqual(0, router.DecodeFailures);
        }

        [Test]
        public void DisposeUnsubscribes()
        {
            var server = new FakeGameServer();
            var router = new CustomPushRouter(new RecordingLog());
            int calls = 0;
            IDisposable subscription = router.Subscribe(NoticeOpcode, new GreetReplyCodec(), _ => calls++);

            Assert.IsTrue(router.Dispatch(server.Push(NoticeOpcode, Text("a"))));
            subscription.Dispose();
            subscription.Dispose();

            Assert.IsFalse(router.Dispatch(server.Push(NoticeOpcode, Text("b"))));
            Assert.AreEqual(1, calls);
        }

        [Test]
        public void DisposingOneSubscriberKeepsTheOtherOnTheSameOpcode()
        {
            var server = new FakeGameServer();
            var router = new CustomPushRouter(new RecordingLog());
            var codec = new GreetReplyCodec();
            var first = new List<string>();
            var second = new List<string>();
            IDisposable a = router.Subscribe(NoticeOpcode, codec, r => first.Add(r.Text));
            router.Subscribe(NoticeOpcode, codec, r => second.Add(r.Text));

            a.Dispose();
            Assert.IsTrue(router.Dispatch(server.Push(NoticeOpcode, Text("x"))));

            CollectionAssert.IsEmpty(first);
            CollectionAssert.AreEqual(new[] { "x" }, second);
        }

        [Test]
        public void AThrowingHandlerIsIsolatedAndLogged()
        {
            var server = new FakeGameServer();
            var log = new RecordingLog();
            var router = new CustomPushRouter(log);
            var codec = new GreetReplyCodec();
            var reached = new List<string>();
            router.Subscribe(NoticeOpcode, codec, _ => throw new InvalidOperationException("boom"));
            router.Subscribe(NoticeOpcode, codec, r => reached.Add(r.Text));

            bool routed = false;
            Assert.DoesNotThrow(() => routed = router.Dispatch(server.Push(NoticeOpcode, Text("still delivered"))));

            Assert.IsTrue(routed);
            CollectionAssert.AreEqual(new[] { "still delivered" }, reached);
            Assert.AreEqual(1, log.Warnings.Count);
            StringAssert.Contains("boom", log.Warnings[0]);
            StringAssert.Contains("2000", log.Warnings[0]);
        }

        [Test]
        public void ARefusedPayloadIsCountedAndNoHandlerRuns()
        {
            var server = new FakeGameServer();
            var log = new RecordingLog();
            var router = new CustomPushRouter(log);
            int calls = 0;
            router.Subscribe(NoticeOpcode, new GreetReplyCodec(), _ => calls++);

            bool routed = router.Dispatch(server.Push(NoticeOpcode, new byte[] { 0xFF, 0xFE }));

            Assert.IsTrue(routed, "the opcode has subscribers; the failure is counted, not hidden as unsubscribed");
            Assert.AreEqual(0, calls);
            Assert.AreEqual(1, router.DecodeFailures);
            Assert.AreEqual(1, log.Warnings.Count);

            router.Dispatch(server.Push(NoticeOpcode, Text("fine")));
            Assert.AreEqual(1, calls);
            Assert.AreEqual(1, router.DecodeFailures);
        }

        [Test]
        public void ACodecThatThrowsCountsAsADecodeFailure()
        {
            var server = new FakeGameServer();
            var router = new CustomPushRouter(new RecordingLog());
            int calls = 0;
            router.Subscribe(NoticeOpcode, new ThrowingReplyCodec(), _ => calls++);

            Assert.DoesNotThrow(() => router.Dispatch(server.Push(NoticeOpcode, Text("x"))));

            Assert.AreEqual(0, calls);
            Assert.AreEqual(1, router.DecodeFailures);
        }

        [Test]
        public void APushIsDecodedOnceHoweverManyHandlersListen()
        {
            var server = new FakeGameServer();
            var router = new CustomPushRouter(new RecordingLog());
            var codec = new CountingReplyCodec();
            int calls = 0;
            router.Subscribe(NoticeOpcode, codec, _ => calls++);
            router.Subscribe(NoticeOpcode, codec, _ => calls++);
            router.Subscribe(NoticeOpcode, codec, _ => calls++);

            router.Dispatch(server.Push(NoticeOpcode, Text("x")));

            Assert.AreEqual(3, calls);
            Assert.AreEqual(1, codec.Decodes);
        }

        [Test]
        public void AnOpcodeCannotBeSubscribedWithTwoPayloadTypesOrCodecs()
        {
            var router = new CustomPushRouter(new RecordingLog());
            router.Subscribe(NoticeOpcode, new GreetReplyCodec(), _ => { });

            Assert.Throws<InvalidOperationException>(() => router.Subscribe(NoticeOpcode, new NumberCodec(), _ => { }));
            Assert.Throws<InvalidOperationException>(() =>
                router.Subscribe(NoticeOpcode, new GreetReplyCodec(), _ => { }));
        }

        [Test]
        public void ASubscriberAddedWhileDispatchingJoinsTheNextPush()
        {
            var server = new FakeGameServer();
            var router = new CustomPushRouter(new RecordingLog());
            var codec = new GreetReplyCodec();
            int late = 0;
            bool added = false;
            router.Subscribe(NoticeOpcode, codec, _ =>
            {
                if (added) return;
                added = true;
                router.Subscribe(NoticeOpcode, codec, __ => late++);
            });

            router.Dispatch(server.Push(NoticeOpcode, Text("1")));
            Assert.AreEqual(0, late, "not part of the dispatch in progress");

            router.Dispatch(server.Push(NoticeOpcode, Text("2")));
            Assert.AreEqual(1, late);
        }

        [Test]
        public void ADisposeInsideAHandlerDoesNotDisturbTheDispatchInProgress()
        {
            var server = new FakeGameServer();
            var router = new CustomPushRouter(new RecordingLog());
            var codec = new GreetReplyCodec();
            IDisposable first = null;
            int secondCalls = 0;
            first = router.Subscribe(NoticeOpcode, codec, _ => first.Dispose());
            router.Subscribe(NoticeOpcode, codec, _ => secondCalls++);

            router.Dispatch(server.Push(NoticeOpcode, Text("1")));
            router.Dispatch(server.Push(NoticeOpcode, Text("2")));

            Assert.AreEqual(2, secondCalls);
        }

        [Test]
        public void ARouterRejectsNullArguments()
        {
            Assert.Throws<ArgumentNullException>(() => new CustomPushRouter(null));

            var router = new CustomPushRouter(new RecordingLog());
            Assert.Throws<ArgumentNullException>(() => router.Subscribe<GreetReply>(NoticeOpcode, null, _ => { }));
            Assert.Throws<ArgumentNullException>(() =>
                router.Subscribe(NoticeOpcode, new GreetReplyCodec(), (Action<GreetReply>)null));
            Assert.Throws<ArgumentNullException>(() => router.Dispatch((ServerPush)null));
        }

        [Test]
        public void DispatchAllocatesNothingBeyondTheCodec()
        {
            var router = new CustomPushRouter(new RecordingLog());
            long sum = 0;
            var codec = new AllocationFreeCodec();
            router.Subscribe(ScoreOpcode, codec, value => sum += value);
            router.Subscribe(ScoreOpcode, codec, value => sum += value);
            byte[] payload = { 1, 0, 0, 0 };

            for (int i = 0; i < 2000; i++) router.Dispatch(ScoreOpcode, payload);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) router.Dispatch(ScoreOpcode, payload);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // 10000 dispatches; a single allocation per dispatch would be hundreds of KB.
            Assert.LessOrEqual(allocated, 4096, "bytes allocated by 10000 dispatches");
            Assert.Greater(sum, 0);
        }

        private sealed class AllocationFreeCodec : ICustomPayloadCodec<int>
        {
            public byte[] Encode(int value) => throw new NotSupportedException();

            public bool TryDecode(ReadOnlySpan<byte> payload, out int value)
            {
                value = payload.Length > 0 ? payload[0] : 0;
                return true;
            }
        }
    }
}
