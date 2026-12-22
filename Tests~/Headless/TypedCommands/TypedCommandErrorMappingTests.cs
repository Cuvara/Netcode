using System;
using NUnit.Framework;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Commands;
using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Tests.Headless.TypedCommands
{
    /// <summary>
    /// Every error a command can end with reaches the caller as a code in the outcome, unchanged,
    /// with the seq of the request it answers.
    /// </summary>
    public class TypedCommandErrorMappingTests
    {
        [TestCase("unknown_opcode")]
        [TestCase("invalid_payload")]
        [TestCase("rate_limited")]
        [TestCase("unavailable")]
        [TestCase("greet_name_too_long")]
        public void ServerCodes_PassThroughUnchangedOverTheWire(string code)
        {
            var server = new FakeGameServer { Handler = (op, payload) => (false, code, null) };

            var outcome = server.Send(SampleCommands.Greet, new GreetRequest("Ada", 1));

            Assert.IsFalse(outcome.Ok);
            Assert.AreEqual(code, outcome.Error);
            Assert.AreEqual(1u, outcome.Seq);
            Assert.IsNull(outcome.Value.Text);
            Assert.IsFalse(outcome.IsLocalFailure, "the server answered");
            Assert.IsFalse(outcome.IsDecodeFailure);
        }

        [Test]
        public void TheServersOwnUnknownOpcodeAndInvalidPayloadAnswersAreMapped()
        {
            // The sample server refuses an opcode it does not know and a payload it cannot read.
            var server = new FakeGameServer();
            var unknown = new CustomCommand<GreetRequest, GreetReply>(
                1500, SampleCommands.Greet.RequestCodec, SampleCommands.Greet.ResponseCodec);
            var garbled = new CustomCommand<byte[], GreetReply>(
                SampleCommands.GreetOpcode, new RawBytesCodec(), SampleCommands.Greet.ResponseCodec);

            Assert.AreEqual("unknown_opcode", server.Send(unknown, new GreetRequest("a", 1)).Error);
            Assert.AreEqual("invalid_payload", server.Send(garbled, Array.Empty<byte>()).Error);
        }

        [TestCase(CommandChannelErrors.NotConnected)]
        [TestCase(CommandChannelErrors.ProtocolTooOld)]
        [TestCase(CommandChannelErrors.ConnectionClosed)]
        public void ChannelErrors_PassThroughAndAreLocalFailures(string code)
        {
            var local = new CommandResult { Seq = 0, Ok = false, Error = code };

            var outcome = TypedCommandCore.Map(local, SampleCommands.Greet.ResponseCodec);

            Assert.IsFalse(outcome.Ok);
            Assert.AreEqual(code, outcome.Error);
            Assert.AreEqual(0u, outcome.Seq);
            Assert.IsTrue(outcome.IsLocalFailure);
            Assert.IsFalse(outcome.IsDecodeFailure);
        }

        [Test]
        public void AnOkResultTheResponseCodecRefusesBecomesDecodeFailed()
        {
            var server = new FakeGameServer
            {
                Handler = (op, payload) => (true, string.Empty, new byte[] { 0xFF, 0xFE, 0xFD }),
            };

            var outcome = server.Send(SampleCommands.Greet, new GreetRequest("Ada", 1));

            Assert.IsFalse(outcome.Ok);
            Assert.AreEqual("client_decode_failed", outcome.Error);
            Assert.AreEqual(CustomCommandErrors.DecodeFailed, outcome.Error);
            Assert.AreEqual(1u, outcome.Seq, "the seq of the request is kept");
            Assert.IsTrue(outcome.IsDecodeFailure);
            Assert.IsFalse(outcome.IsLocalFailure, "the server did answer, and executed the command");
        }

        [Test]
        public void ACodecThatThrowsIsADecodeFailureNotAnException()
        {
            var result = new CommandResult { Seq = 9, Ok = true, Payload = new byte[] { 1 } };

            var outcome = TypedCommandCore.Map(result, new ThrowingReplyCodec());

            Assert.IsFalse(outcome.Ok);
            Assert.AreEqual(CustomCommandErrors.DecodeFailed, outcome.Error);
            Assert.AreEqual(9u, outcome.Seq);
        }

        [Test]
        public void ANotOkResultIsNeverDecoded()
        {
            var counting = new CountingReplyCodec();

            TypedCommandCore.Map(new CommandResult { Seq = 3, Ok = false, Error = "rate_limited" }, counting);

            Assert.AreEqual(0, counting.Decodes);
        }

        [Test]
        public void DecodeFailedIsDistinctFromEveryServerAndChannelCode()
        {
            string[] others =
            {
                "unknown_opcode", "invalid_payload", "rate_limited", "unavailable",
                CommandChannelErrors.NotConnected, CommandChannelErrors.ProtocolTooOld,
                CommandChannelErrors.ConnectionClosed,
            };

            CollectionAssert.DoesNotContain(others, CustomCommandErrors.DecodeFailed);
            Assert.IsFalse(CommandChannelErrors.IsLocal(CustomCommandErrors.DecodeFailed));
        }

        [Test]
        public void SuccessAndFailureHelpersBuildTheExpectedOutcomes()
        {
            var ok = CommandOutcome<int>.Success(7, 3);
            var failed = CommandOutcome<int>.Failure("rate_limited", 4);
            var nullError = new CommandOutcome<int>(false, 0, null, 5);

            Assert.IsTrue(ok.Ok);
            Assert.AreEqual(7, ok.Value);
            Assert.AreEqual(string.Empty, ok.Error);
            Assert.AreEqual(3u, ok.Seq);
            Assert.IsFalse(failed.Ok);
            Assert.AreEqual(0, failed.Value);
            Assert.AreEqual("rate_limited", failed.Error);
            Assert.AreEqual(string.Empty, nullError.Error, "Error is never null");
        }

        private sealed class RawBytesCodec : ICustomPayloadCodec<byte[]>
        {
            public byte[] Encode(byte[] value) => value;

            public bool TryDecode(ReadOnlySpan<byte> payload, out byte[] value)
            {
                value = payload.ToArray();
                return true;
            }
        }
    }
}
