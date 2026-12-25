using NUnit.Framework;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Protocol;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// The Shared.GameLogic id half of the join, without a socket: the named refusal
    /// (<see cref="SglIdCheck.Refusal"/>) and the reading of an admitting server's echo
    /// (<see cref="SglIdCheck.Evaluate"/>). Unity-free, so the headless job runs it;
    /// <c>SglIdSessionTests</c> drives the same paths through a whole connect in the Editor.
    /// </summary>
    [TestFixture]
    public sealed class SglIdRefusalTests
    {
        private const string ClientId =
            "sgl1-sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        private const string ServerId =
            "sgl1-sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

        [Test]
        public void Refusal_IsNamed_AndCarriesBothIds()
        {
            NetworkException ex = SglIdCheck.Refusal(ClientId, ServerId);

            Assert.That(ex.ServerError, Is.EqualTo(KickReasons.SglVersionMismatch));
            Assert.That(ex.IsSglVersionMismatch, Is.True);
            Assert.That(ex.ClientSglId, Is.EqualTo(ClientId));
            Assert.That(ex.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(ex.Message, Does.Contain(ClientId).And.Contain(ServerId).And.Contain("update the client"));
        }

        /// <summary>
        /// A server that requires an id refuses a client that sent none. The message must say
        /// so rather than print an empty id.
        /// </summary>
        [Test]
        public void Refusal_OfAClientThatSentNoId_SaysItWasNotAdvertised()
        {
            NetworkException ex = SglIdCheck.Refusal(string.Empty, ServerId);

            Assert.That(ex.IsSglVersionMismatch, Is.True);
            Assert.That(ex.ClientSglId, Is.Not.Null.And.Empty);
            Assert.That(ex.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(ex.Message, Does.Contain("(not advertised)"));

            NetworkException fromNull = SglIdCheck.Refusal(null, null);
            Assert.That(fromNull.ClientSglId, Is.Not.Null.And.Empty);
            Assert.That(fromNull.ServerSglId, Is.Not.Null.And.Empty);
        }

        [Test]
        public void Refusal_IsTerminalForTheJoinLoopAndForReconnect()
        {
            NetworkException ex = SglIdCheck.Refusal(ClientId, ServerId);

            Assert.That(FailureClassifier.Classify(ex), Is.EqualTo(FailureKind.SglVersionMismatch));
            Assert.That(FailureClassifier.IsRetryableByJoinLoop(FailureClassifier.Classify(ex)), Is.False);
            Assert.That(ReconnectPolicy.IsPermanentFailure(ex), Is.True);
            Assert.That(ReconnectPolicy.ShouldRetryInitialConnect(ex), Is.False);
        }

        [Test]
        public void AnyOtherFailure_CarriesNoIds()
        {
            var ex = new NetworkException("refused", KickReasons.ProtocolVersionMismatch);

            Assert.That(ex.IsSglVersionMismatch, Is.False);
            Assert.That(ex.ClientSglId, Is.Not.Null.And.Empty);
            Assert.That(ex.ServerSglId, Is.Not.Null.And.Empty);
        }

        [TestCase("", "", "NotAdvertised")]
        [TestCase(null, ServerId, "NotAdvertised")]
        [TestCase(ClientId, "", "NotChecked")]
        [TestCase(ClientId, null, "NotChecked")]
        [TestCase(ClientId, ClientId, "Match")]
        [TestCase(ClientId, ServerId, "MismatchAdmitted")]
        public void Evaluate_ReadsTheEchoOfAnAdmittingServer(string client, string server, string expected)
        {
            Assert.That(SglIdCheck.Evaluate(client, server).ToString(), Is.EqualTo(expected));
        }
    }
}
