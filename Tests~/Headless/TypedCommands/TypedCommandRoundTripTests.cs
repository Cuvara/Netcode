using System;
using NUnit.Framework;
using Cuvara.Netcode.Commands;
using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Tests.Headless.TypedCommands
{
    /// <summary>
    /// A typed request goes through the real protobuf codec to a fake server and the typed
    /// answer comes back: the sample custom command (opcode 1000) end to end.
    /// </summary>
    public class TypedCommandRoundTripTests
    {
        [Test]
        public void Greet_RoundTripsThroughTheWireAndReturnsTheTypedReply()
        {
            var server = new FakeGameServer();

            CommandOutcome<GreetReply> outcome =
                server.Send(SampleCommands.Greet, new GreetRequest("Ada", 2));

            Assert.IsTrue(outcome.Ok);
            Assert.AreEqual("Hello, Ada! Hello, Ada!", outcome.Value.Text);
            Assert.AreEqual(string.Empty, outcome.Error);
            Assert.AreEqual(1u, outcome.Seq);
            Assert.IsFalse(outcome.IsLocalFailure);
            Assert.IsFalse(outcome.IsDecodeFailure);
        }

        [Test]
        public void Greet_TheServerSeesTheCommandsOpcodeAndTheEncodedRequest()
        {
            var server = new FakeGameServer();

            server.Send(SampleCommands.Greet, new GreetRequest("Bo", 1));

            Assert.AreEqual(1000u, server.LastRequest.Opcode);
            CollectionAssert.AreEqual(
                new GreetRequestCodec().Encode(new GreetRequest("Bo", 1)), server.LastRequest.Payload);
        }

        [Test]
        public void Seq_IsPreservedPerRequest()
        {
            var server = new FakeGameServer();

            var first = server.Send(SampleCommands.Greet, new GreetRequest("A", 1));
            var second = server.Send(SampleCommands.Greet, new GreetRequest("B", 1));

            Assert.AreEqual(1u, first.Seq);
            Assert.AreEqual(2u, second.Seq);
            Assert.AreEqual("Hello, B!", second.Value.Text);
        }

        [Test]
        public void EmptyAndNonAsciiPayloadsSurviveTheRoundTrip()
        {
            var server = new FakeGameServer();

            var empty = server.Send(SampleCommands.Greet, new GreetRequest("x", 0));
            var accented = server.Send(SampleCommands.Greet, new GreetRequest("Zoë 王", 1));

            Assert.IsTrue(empty.Ok);
            Assert.AreEqual(string.Empty, empty.Value.Text);
            Assert.IsTrue(accented.Ok);
            Assert.AreEqual("Hello, Zoë 王!", accented.Value.Text);
        }

        [Test]
        public void EncodeRequest_ANullEncodingIsAnEmptyPayload()
        {
            var command = new CustomCommand<GreetRequest, GreetReply>(
                1001, new NullEncodingCodec(), new GreetReplyCodec());

            byte[] payload = TypedCommandCore.EncodeRequest(command, new GreetRequest("a", 1));

            Assert.IsNotNull(payload);
            Assert.AreEqual(0, payload.Length);
        }

        [Test]
        public void Map_AnOkResultWithANullOrEmptyPayloadReachesTheCodecAsEmpty()
        {
            var codec = new GreetReplyCodec();

            var withNull = TypedCommandCore.Map(new CommandResult { Seq = 4, Ok = true, Payload = null }, codec);
            var withEmpty = TypedCommandCore.Map(new CommandResult { Seq = 5, Ok = true }, codec);

            Assert.IsTrue(withNull.Ok);
            Assert.AreEqual(string.Empty, withNull.Value.Text);
            Assert.IsTrue(withEmpty.Ok);
            Assert.AreEqual(5u, withEmpty.Seq);
        }

        [Test]
        public void TheCoreRejectsNullArguments()
        {
            Assert.Throws<ArgumentNullException>(() =>
                TypedCommandCore.EncodeRequest<GreetRequest, GreetReply>(null, new GreetRequest("a", 1)));
            Assert.Throws<ArgumentNullException>(() =>
                TypedCommandCore.Map<GreetReply>(null, new GreetReplyCodec()));
            Assert.Throws<ArgumentNullException>(() =>
                TypedCommandCore.Map<GreetReply>(new CommandResult(), null));
        }

        private sealed class NullEncodingCodec : ICustomPayloadCodec<GreetRequest>
        {
            public byte[] Encode(GreetRequest value) => null;

            public bool TryDecode(ReadOnlySpan<byte> payload, out GreetRequest value)
            {
                value = default;
                return true;
            }
        }
    }
}
