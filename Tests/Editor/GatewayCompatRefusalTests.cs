using NUnit.Framework;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Protocol;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// The gateway hop's build-compatibility refusals without a socket: the named failure
    /// (<see cref="SglIdCheck.GatewayRefusal"/>), the <see cref="NetworkException.Refusal"/> code
    /// an application switches on, and the classification that stops every retry. Unity-free,
    /// so the headless job runs it; <c>SglIdSessionTests</c> drives the same paths through a
    /// whole connect in the Editor.
    /// </summary>
    [TestFixture]
    public sealed class GatewayCompatRefusalTests
    {
        private const string ClientId =
            "sgl1-sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        private const string ServerId =
            "sgl1-sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

        private const string ClientContract = "1.2";
        private const string ServerContract = "1.1";

        [Test]
        public void SglRefusal_IsNamed_AndCarriesAllFourValues()
        {
            NetworkException ex = SglIdCheck.GatewayRefusal(
                KickReasons.SglVersionMismatch, ClientId, ServerId, ClientContract, ServerContract);

            Assert.That(ex.ServerError, Is.EqualTo(KickReasons.SglVersionMismatch));
            Assert.That(ex.Refusal, Is.EqualTo(NetworkRefusal.SglVersionMismatch));
            Assert.That(ex.IsSglVersionMismatch, Is.True);
            Assert.That(ex.IsEngineContractMismatch, Is.False);
            Assert.That(ex.ClientSglId, Is.EqualTo(ClientId));
            Assert.That(ex.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(ex.ClientEngineContract, Is.EqualTo(ClientContract));
            Assert.That(ex.ServerEngineContract, Is.EqualTo(ServerContract));
            Assert.That(ex.Message, Does.Contain(ClientId).And.Contain(ServerId).And.Contain("update the client"));
        }

        [Test]
        public void EngineContractRefusal_IsNamed_AndCarriesAllFourValues()
        {
            NetworkException ex = SglIdCheck.GatewayRefusal(
                KickReasons.EngineContractMismatch, ClientId, ServerId, ClientContract, ServerContract);

            Assert.That(ex.ServerError, Is.EqualTo(KickReasons.EngineContractMismatch));
            Assert.That(ex.Refusal, Is.EqualTo(NetworkRefusal.EngineContractMismatch));
            Assert.That(ex.IsEngineContractMismatch, Is.True);
            Assert.That(ex.IsSglVersionMismatch, Is.False);
            Assert.That(ex.ClientSglId, Is.EqualTo(ClientId));
            Assert.That(ex.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(ex.ClientEngineContract, Is.EqualTo(ClientContract));
            Assert.That(ex.ServerEngineContract, Is.EqualTo(ServerContract));
            Assert.That(ex.Message, Does.Contain("engine contract 1.2").And.Contain("serves 1.1").And.Contain("update the client"));
        }

        /// <summary>
        /// A gateway that requires the values refuses a client that sent none. The message must
        /// say so rather than print an empty value, and null arrives as empty.
        /// </summary>
        [Test]
        public void Refusal_OfAClientThatSentNothing_SaysItWasNotAdvertised()
        {
            NetworkException ex = SglIdCheck.GatewayRefusal(
                KickReasons.EngineContractMismatch, null, null, null, ServerContract);

            Assert.That(ex.Refusal, Is.EqualTo(NetworkRefusal.EngineContractMismatch));
            Assert.That(ex.ClientSglId, Is.Not.Null.And.Empty);
            Assert.That(ex.ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(ex.ClientEngineContract, Is.Not.Null.And.Empty);
            Assert.That(ex.ServerEngineContract, Is.EqualTo(ServerContract));
            Assert.That(ex.Message, Does.Contain("(not advertised)"));
        }

        [TestCase(KickReasons.SglVersionMismatch, "SglVersionMismatch")]
        [TestCase(KickReasons.EngineContractMismatch, "EngineContractMismatch")]
        public void BothRefusals_AreTerminalForTheJoinLoopAndForReconnect(string error, string kindName)
        {
            NetworkException ex = SglIdCheck.GatewayRefusal(error, ClientId, ServerId, ClientContract, ServerContract);

            FailureKind kind = FailureClassifier.Classify(ex);
            Assert.That(kind.ToString(), Is.EqualTo(kindName));
            Assert.That(FailureClassifier.IsPermanentForReconnect(kind), Is.True);
            Assert.That(FailureClassifier.IsRetryableByJoinLoop(kind), Is.False);
            Assert.That(FailureClassifier.ReconnectDecisionFor(kind), Is.EqualTo(ReconnectDecision.Never));
            Assert.That(ReconnectPolicy.IsPermanentFailure(ex), Is.True);
            Assert.That(ReconnectPolicy.ShouldRetryInitialConnect(ex), Is.False);
        }

        [TestCase(KickReasons.SglVersionMismatch, true)]
        [TestCase(KickReasons.EngineContractMismatch, true)]
        [TestCase(KickReasons.ProtocolVersionMismatch, false)]
        [TestCase("map is not available", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void IsGatewayRefusal_NamesOnlyTheTwoCompatibilityErrors(string error, bool expected)
        {
            Assert.That(SglIdCheck.IsGatewayRefusal(error), Is.EqualTo(expected));
        }

        [Test]
        public void Refusal_IsDerivedFromTheServerError_ForEveryConstructor()
        {
            Assert.That(new NetworkException("x").Refusal, Is.EqualTo(NetworkRefusal.None));
            Assert.That(new NetworkException("x", "rate limited").Refusal, Is.EqualTo(NetworkRefusal.None));
            Assert.That(new NetworkException("x", KickReasons.ProtocolVersionMismatch).Refusal, Is.EqualTo(NetworkRefusal.None));
            Assert.That(new NetworkException("x", "something new").Refusal, Is.EqualTo(NetworkRefusal.None));
            Assert.That(new NetworkException("x", KickReasons.EngineContractMismatch).Refusal,
                Is.EqualTo(NetworkRefusal.EngineContractMismatch));
            // The game server's refusal, through the 0.53.0 constructor: same code, no contracts.
            var gameServer = new NetworkException("x", KickReasons.SglVersionMismatch, ClientId, ServerId);
            Assert.That(gameServer.Refusal, Is.EqualTo(NetworkRefusal.SglVersionMismatch));
            Assert.That(gameServer.ClientSglId, Is.EqualTo(ClientId));
            Assert.That(gameServer.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(gameServer.ClientEngineContract, Is.Not.Null.And.Empty);
            Assert.That(gameServer.ServerEngineContract, Is.Not.Null.And.Empty);
        }

        [Test]
        public void AnyOtherFailure_CarriesNoValues()
        {
            var ex = new NetworkException("refused", "map is not available");

            Assert.That(ex.Refusal, Is.EqualTo(NetworkRefusal.None));
            Assert.That(ex.ClientSglId, Is.Not.Null.And.Empty);
            Assert.That(ex.ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(ex.ClientEngineContract, Is.Not.Null.And.Empty);
            Assert.That(ex.ServerEngineContract, Is.Not.Null.And.Empty);
        }

        /// <summary>The numeric values are public API: applications may persist or log them.</summary>
        [Test]
        public void NetworkRefusal_ValuesAreStable()
        {
            Assert.That((int)NetworkRefusal.None, Is.EqualTo(0));
            Assert.That((int)NetworkRefusal.SglVersionMismatch, Is.EqualTo(1));
            Assert.That((int)NetworkRefusal.EngineContractMismatch, Is.EqualTo(2));
        }
    }
}
