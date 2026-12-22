using System;
using NUnit.Framework;
using Cuvara.Netcode.Commands;

namespace Cuvara.Netcode.Tests.Headless.TypedCommands
{
    /// <summary>ADR-36: customer requests 1000-1999, customer pushes 2000-2999, enforced on the client.</summary>
    public class CustomCommandRangeTests
    {
        [Test]
        public void TheRangesMatchAdr36()
        {
            Assert.AreEqual(1000u, CustomCommandRange.FirstCustomerRequest);
            Assert.AreEqual(1999u, CustomCommandRange.LastCustomerRequest);
            Assert.AreEqual(2000u, CustomCommandRange.FirstCustomerPush);
            Assert.AreEqual(2999u, CustomCommandRange.LastCustomerPush);
        }

        [TestCase(0u, false, false)]
        [TestCase(1u, false, false)]
        [TestCase(999u, false, false)]
        [TestCase(1000u, true, false)]
        [TestCase(1500u, true, false)]
        [TestCase(1999u, true, false)]
        [TestCase(2000u, false, true)]
        [TestCase(2999u, false, true)]
        [TestCase(3000u, false, false)]
        [TestCase(uint.MaxValue, false, false)]
        public void TheBoundariesAreInclusive(uint opcode, bool request, bool push)
        {
            Assert.AreEqual(request, CustomCommandRange.IsCustomerRequest(opcode));
            Assert.AreEqual(push, CustomCommandRange.IsCustomerPush(opcode));
        }

        [TestCase(0u)]
        [TestCase(999u)]
        [TestCase(2000u)]
        [TestCase(2999u)]
        [TestCase(uint.MaxValue)]
        public void ACommandOutsideTheRequestRangeIsRejected(uint opcode)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new CustomCommand<GreetRequest, GreetReply>(opcode, new GreetRequestCodec(), new GreetReplyCodec()));
        }

        [TestCase(1000u)]
        [TestCase(1999u)]
        public void ACommandAtTheEdgesOfTheRequestRangeIsAccepted(uint opcode)
        {
            var command = new CustomCommand<GreetRequest, GreetReply>(
                opcode, new GreetRequestCodec(), new GreetReplyCodec());

            Assert.AreEqual(opcode, command.Opcode);
            Assert.IsNotNull(command.RequestCodec);
            Assert.IsNotNull(command.ResponseCodec);
        }

        [Test]
        public void ACommandRejectsANullCodec()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new CustomCommand<GreetRequest, GreetReply>(1000, null, new GreetReplyCodec()));
            Assert.Throws<ArgumentNullException>(() =>
                new CustomCommand<GreetRequest, GreetReply>(1000, new GreetRequestCodec(), null));
        }

        [TestCase(0u)]
        [TestCase(1000u)]
        [TestCase(1999u)]
        [TestCase(3000u)]
        public void ASubscriptionOutsideThePushRangeIsRejected(uint opcode)
        {
            var router = new CustomPushRouter(new RecordingLog());

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                router.Subscribe(opcode, new GreetReplyCodec(), _ => { }));
        }

        [TestCase(2000u)]
        [TestCase(2999u)]
        public void ASubscriptionAtTheEdgesOfThePushRangeIsAccepted(uint opcode)
        {
            var router = new CustomPushRouter(new RecordingLog());

            using (router.Subscribe(opcode, new GreetReplyCodec(), _ => { }))
            {
            }
        }
    }
}
