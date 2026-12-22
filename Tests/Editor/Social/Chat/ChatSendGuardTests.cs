using System;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class ChatSendGuardTests
    {
        private sealed class FakeClock
        {
            public double Seconds;
            public double Read() => Seconds;
        }

        private sealed class MaskingFilter : IChatFilter
        {
            public int Calls;

            public ChatFilterResult Filter(string text)
            {
                Calls++;
                int at = text.IndexOf("bad", StringComparison.Ordinal);
                if (at < 0) return new ChatFilterResult(ChatFilterVerdict.Allowed, text);
                char[] chars = text.ToCharArray();
                for (int i = 0; i < 3; i++) chars[at + i] = ChatLimits.MaskChar;
                return new ChatFilterResult(ChatFilterVerdict.Masked, new string(chars));
            }
        }

        private sealed class RejectingFilter : IChatFilter
        {
            public int Calls;

            public ChatFilterResult Filter(string text)
            {
                Calls++;
                return new ChatFilterResult(ChatFilterVerdict.Rejected, null);
            }
        }

        private static ChatSendRateLimiter FrozenLimiter(int burst) =>
            new ChatSendRateLimiter(1.0, burst, new FakeClock().Read);

        [Test]
        public void PassThroughFilter_AllowsTextUnchanged()
        {
            ChatFilterResult result = PassThroughChatFilter.Instance.Filter("hello bad world");

            Assert.AreEqual(ChatFilterVerdict.Allowed, result.Verdict);
            Assert.AreEqual("hello bad world", result.Text);
            Assert.AreSame(PassThroughChatFilter.Instance, PassThroughChatFilter.Instance);
        }

        [Test]
        public void DefaultGuard_SendsTextUnchanged()
        {
            var guard = new ChatSendGuard();

            ChatSendCheck check = guard.Check("hello");

            Assert.AreEqual(ChatSendStatus.Ok, check.Status);
            Assert.AreEqual("hello", check.Text);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("\t\n")]
        public void EmptyText_IsRefused_WithoutFilterOrToken(string text)
        {
            var filter = new MaskingFilter();
            var limiter = FrozenLimiter(1);
            var guard = new ChatSendGuard(filter, limiter);

            Assert.AreEqual(ChatSendStatus.Empty, guard.Check(text).Status);

            Assert.AreEqual(0, filter.Calls);
            Assert.IsTrue(limiter.TryAcquire(), "token untouched");
        }

        [Test]
        public void Length200_IsAccepted_And201_IsRefusedNotTruncated()
        {
            var filter = new MaskingFilter();
            var limiter = FrozenLimiter(5);
            var guard = new ChatSendGuard(filter, limiter);

            ChatSendCheck ok = guard.Check(new string('a', 200));
            Assert.AreEqual(ChatSendStatus.Ok, ok.Status);
            Assert.AreEqual(200, ok.Text.Length);

            ChatSendCheck tooLong = guard.Check(new string('a', 201));
            Assert.AreEqual(ChatSendStatus.TooLong, tooLong.Status);
            Assert.IsNull(tooLong.Text);
        }

        [Test]
        public void TooLong_ConsumesNoToken_AndSkipsFilter()
        {
            var filter = new MaskingFilter();
            var limiter = FrozenLimiter(1);
            var guard = new ChatSendGuard(filter, limiter);

            Assert.AreEqual(ChatSendStatus.TooLong, guard.Check(new string('a', 201)).Status);

            Assert.AreEqual(0, filter.Calls);
            Assert.AreEqual(ChatSendStatus.Ok, guard.Check("hi").Status, "the single token was still there");
        }

        [Test]
        public void Length_CountsUtf16CodeUnits()
        {
            var guard = new ChatSendGuard(null, FrozenLimiter(5));
            string emoji100 = new string('a', 100) + string.Concat(System.Linq.Enumerable.Repeat("\U0001F600", 51)); // 100 + 102 code units

            Assert.AreEqual(202, emoji100.Length);
            Assert.AreEqual(ChatSendStatus.TooLong, guard.Check(emoji100).Status);
        }

        [Test]
        public void RejectedByFilter_ConsumesNoToken()
        {
            var filter = new RejectingFilter();
            var limiter = FrozenLimiter(1);
            var guard = new ChatSendGuard(filter, limiter);

            ChatSendCheck check = guard.Check("anything");

            Assert.AreEqual(ChatSendStatus.Filtered, check.Status);
            Assert.IsNull(check.Text);
            Assert.AreEqual(1, filter.Calls);
            Assert.IsTrue(limiter.TryAcquire(), "token untouched");
        }

        [Test]
        public void MaskedText_IsReturned_WithSameLength()
        {
            var guard = new ChatSendGuard(new MaskingFilter(), FrozenLimiter(5));

            ChatSendCheck check = guard.Check("you bad one");

            Assert.AreEqual(ChatSendStatus.Ok, check.Status);
            Assert.AreEqual("you *** one", check.Text);
            Assert.AreEqual("you bad one".Length, check.Text.Length);
        }

        [Test]
        public void RateLimit_IsCheckedLast_AndOnlyOkConsumesATokenEach()
        {
            var clock = new FakeClock();
            var limiter = new ChatSendRateLimiter(1.0, 2, clock.Read);
            var guard = new ChatSendGuard(new MaskingFilter(), limiter);

            Assert.AreEqual(ChatSendStatus.Ok, guard.Check("one").Status);
            Assert.AreEqual(ChatSendStatus.Ok, guard.Check("two").Status);
            Assert.AreEqual(ChatSendStatus.RateLimited, guard.Check("three").Status);
            Assert.Greater(guard.Limiter.SecondsUntilNextToken, 0.0);

            clock.Seconds = 1.0;
            Assert.AreEqual(ChatSendStatus.Ok, guard.Check("four").Status);
        }

        [Test]
        public void EarlierFailures_WinOverRateLimit()
        {
            var limiter = FrozenLimiter(1);
            var guard = new ChatSendGuard(new RejectingFilter(), limiter);
            Assert.IsTrue(limiter.TryAcquire()); // bucket empty

            Assert.AreEqual(ChatSendStatus.Empty, guard.Check(" ").Status);
            Assert.AreEqual(ChatSendStatus.TooLong, guard.Check(new string('a', 201)).Status);
            Assert.AreEqual(ChatSendStatus.Filtered, guard.Check("x").Status);
        }

        [Test]
        public void FilterReturningNullText_FallsBackToInput()
        {
            var guard = new ChatSendGuard(new NullTextFilter(), FrozenLimiter(1));

            ChatSendCheck check = guard.Check("keep");

            Assert.AreEqual(ChatSendStatus.Ok, check.Status);
            Assert.AreEqual("keep", check.Text);
        }

        private sealed class FixedTextFilter : IChatFilter
        {
            private readonly string _text;
            public FixedTextFilter(string text) => _text = text;
            public ChatFilterResult Filter(string text) => new ChatFilterResult(ChatFilterVerdict.Masked, _text);
        }

        [TestCase("")]
        [TestCase("sh")]
        [TestCase("a much longer masked text than the input")]
        public void MaskedTextOfAnotherLength_IsTreatedAsTheInput(string masked)
        {
            var guard = new ChatSendGuard(new FixedTextFilter(masked), FrozenLimiter(1));

            ChatSendCheck check = guard.Check("input");

            Assert.AreEqual(ChatSendStatus.Ok, check.Status);
            Assert.AreEqual("input", check.Text);
        }

        [Test]
        public void MaskedTextOfTheSameLength_IsUsed()
        {
            var guard = new ChatSendGuard(new FixedTextFilter("*****"), FrozenLimiter(1));

            ChatSendCheck check = guard.Check("input");

            Assert.AreEqual(ChatSendStatus.Ok, check.Status);
            Assert.AreEqual("*****", check.Text);
        }

        private sealed class NullTextFilter : IChatFilter
        {
            public ChatFilterResult Filter(string text) => new ChatFilterResult(ChatFilterVerdict.Allowed, null);
        }

        [TestCase(ChatSendStatus.RateLimited, SocialErrorCode.RateLimited)]
        [TestCase(ChatSendStatus.Empty, SocialErrorCode.InvalidArgument)]
        [TestCase(ChatSendStatus.TooLong, SocialErrorCode.InvalidArgument)]
        [TestCase(ChatSendStatus.Filtered, SocialErrorCode.InvalidArgument)]
        public void ToException_MapsStatusToErrorCode(ChatSendStatus status, SocialErrorCode code)
        {
            Assert.AreEqual(code, ChatSendGuard.ToException(status).Code);
        }

        [Test]
        public void ToException_OkIsNotAnError()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => ChatSendGuard.ToException(ChatSendStatus.Ok));
        }
    }
}
