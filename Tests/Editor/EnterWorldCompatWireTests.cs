using System.Text;
using Google.Protobuf;
using NUnit.Framework;
using Cuvara.Netcode.Codec;
using Cuvara.Netcode.Json;
using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.Protocol.Messages;
using Pb = RpgMmo.Wire.V1;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// The gateway hop's build-compatibility fields through both codecs, in the direction each
    /// half travels: <c>EnterWorldRequest.sgl_id = 4</c> and <c>engine_contract = 5</c> outbound,
    /// <c>EnterWorldResponse.server_sgl_id = 7</c> and <c>server_engine_contract = 8</c> inbound.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outbound requests are encoded by this package's codec and read back with the GENERATED
    /// parser or as JSON text; inbound responses are built with the generated types or as the
    /// JSON the Go struct tags produce (<c>omitempty</c> on all four). Neither side of a test is
    /// this package checking itself.
    /// </para>
    /// <para>
    /// A value that decodes to empty looks exactly like a peer that does not advertise it, which
    /// the client must accept. So a plumbing mistake here does not fail, it silently turns the
    /// gateway check off. That is the failure these tests exist for.
    /// </para>
    /// </remarks>
    public class EnterWorldCompatWireTests
    {
        private const string ClientId =
            "sgl1-sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        private const string ServerId =
            "sgl1-sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

        private const string ClientContract = "1.2";
        private const string ServerContract = "1.1";

        private static byte[] ProtoBody(MsgType type, IMessage payload) =>
            new Pb.Envelope
            {
                Type = (uint)type,
                Payload = ByteString.CopyFrom(payload.ToByteArray()),
            }.ToByteArray();

        private static byte[] JsonBody(MsgType type, string payloadJson) =>
            Encoding.UTF8.GetBytes("{\"type\":" + (int)type + ",\"payload\":" + payloadJson + "}");

        private static JsonValue JsonPayload(byte[] body)
        {
            var envelope = Cuvara.Netcode.Json.JsonParser.Parse(Encoding.UTF8.GetString(body));
            Assert.That(envelope.TryGetMember("payload", out var payload), Is.True);
            return payload;
        }

        private static T ParsePbPayload<T>(byte[] body, MessageParser<T> parser) where T : IMessage<T> =>
            parser.ParseFrom(Pb.Envelope.Parser.ParseFrom(body).Payload);

        // -- EnterWorldRequest, outbound ---------------------------------------------------

        [Test]
        public void EnterWorldRequest_CarriesTheIdAndTheContractInBothEncodings()
        {
            var request = new EnterWorldRequest
            {
                MapId = "map_01", CharacterId = "char_b", SglId = ClientId, EngineContract = ClientContract,
            };

            var pb = ParsePbPayload(
                new ProtobufWireCodec().EncodeBody(MsgType.EnterWorld, request), Pb.EnterWorldRequest.Parser);
            Assert.That(pb.SglId, Is.EqualTo(ClientId));
            Assert.That(pb.EngineContract, Is.EqualTo(ClientContract));
            // Additive: the existing fields are still where they were.
            Assert.That(pb.MapId, Is.EqualTo("map_01"));
            Assert.That(pb.CharacterId, Is.EqualTo("char_b"));

            var json = JsonPayload(new JsonWireCodec().EncodeBody(MsgType.EnterWorld, request));
            Assert.That(json.GetString("sgl_id"), Is.EqualTo(ClientId));
            Assert.That(json.GetString("engine_contract"), Is.EqualTo(ClientContract));
            Assert.That(json.GetString("map_id"), Is.EqualTo("map_01"));
            Assert.That(json.GetString("character_id"), Is.EqualTo("char_b"));
        }

        /// <summary>Each field is independent: one advertised, the other not.</summary>
        [Test]
        public void EnterWorldRequest_OmitsEachEmptyFieldIndependently()
        {
            var idOnly = new EnterWorldRequest { MapId = "map_01", SglId = ClientId };
            string json = Encoding.UTF8.GetString(new JsonWireCodec().EncodeBody(MsgType.EnterWorld, idOnly));
            Assert.That(json, Does.Contain("\"sgl_id\"").And.Not.Contain("engine_contract"));

            var contractOnly = new EnterWorldRequest { MapId = "map_01", EngineContract = ClientContract };
            json = Encoding.UTF8.GetString(new JsonWireCodec().EncodeBody(MsgType.EnterWorld, contractOnly));
            Assert.That(json, Does.Contain("\"engine_contract\"").And.Not.Contain("sgl_id"));

            var pb = ParsePbPayload(
                new ProtobufWireCodec().EncodeBody(MsgType.EnterWorld, contractOnly), Pb.EnterWorldRequest.Parser);
            Assert.That(pb.SglId, Is.Empty);
            Assert.That(pb.EngineContract, Is.EqualTo(ClientContract));
        }

        /// <summary>
        /// Neither value advertised is the legacy behaviour: it produces the bytes a client
        /// predating both fields produced, in both encodings, so an old gateway sees nothing new.
        /// </summary>
        [Test]
        public void EnterWorldRequest_WithNeither_IsByteIdenticalToAnOldClient()
        {
            var request = new EnterWorldRequest { MapId = "map_01" };

            string json = Encoding.UTF8.GetString(new JsonWireCodec().EncodeBody(MsgType.EnterWorld, request));
            Assert.That(json, Is.EqualTo(
                "{\"type\":" + (int)MsgType.EnterWorld + ",\"payload\":{\"map_id\":\"map_01\"}}"));

            byte[] proto = new ProtobufWireCodec().EncodeBody(MsgType.EnterWorld, request);
            Assert.That(proto, Is.EqualTo(ProtoBody(MsgType.EnterWorld, new Pb.EnterWorldRequest { MapId = "map_01" })));
        }

        [Test]
        public void EnterWorldRequest_NullValuesAreSentAsNothing_RatherThanThrowing()
        {
            var request = new EnterWorldRequest { MapId = "map_01", SglId = null, EngineContract = null };

            var pb = ParsePbPayload(
                new ProtobufWireCodec().EncodeBody(MsgType.EnterWorld, request), Pb.EnterWorldRequest.Parser);
            Assert.That(pb.SglId, Is.Empty);
            Assert.That(pb.EngineContract, Is.Empty);

            string json = Encoding.UTF8.GetString(new JsonWireCodec().EncodeBody(MsgType.EnterWorld, request));
            Assert.That(json, Does.Not.Contain("sgl_id").And.Not.Contain("engine_contract"));
        }

        [Test]
        public void EnterWorldRequest_DefaultsAreEmpty_NotNull()
        {
            var request = new EnterWorldRequest();
            Assert.That(request.SglId, Is.Not.Null.And.Empty);
            Assert.That(request.EngineContract, Is.Not.Null.And.Empty);
        }

        // -- EnterWorldResponse, inbound ---------------------------------------------------

        [Test]
        public void EnterWorldResponse_SurfacesTheServerValuesOnSuccessInBothEncodings()
        {
            var pb = (EnterWorldResponse)new ProtobufWireCodec().DecodeBody(ProtoBody(
                MsgType.EnterWorldResp,
                new Pb.EnterWorldResponse
                {
                    ServerAddr = "127.0.0.1:9000", JoinToken = "tok", Transport = "kcp",
                    ServerSglId = ServerId, ServerEngineContract = ServerContract,
                })).Payload;
            Assert.That(pb.JoinToken, Is.EqualTo("tok"));
            Assert.That(pb.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(pb.ServerEngineContract, Is.EqualTo(ServerContract));

            var json = (EnterWorldResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.EnterWorldResp,
                "{\"server_addr\":\"127.0.0.1:9000\",\"join_token\":\"tok\",\"transport\":\"kcp\"," +
                "\"server_sgl_id\":\"" + ServerId + "\",\"server_engine_contract\":\"" + ServerContract + "\"}")).Payload;
            Assert.That(json.JoinToken, Is.EqualTo("tok"));
            Assert.That(json.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(json.ServerEngineContract, Is.EqualTo(ServerContract));
        }

        /// <summary>
        /// Both refusals carry the server's values next to the reason, so the client can say
        /// which build it failed against.
        /// </summary>
        [TestCase(KickReasons.SglVersionMismatch)]
        [TestCase(KickReasons.EngineContractMismatch)]
        public void EnterWorldResponse_SurfacesTheServerValuesOnARefusalInBothEncodings(string error)
        {
            var pb = (EnterWorldResponse)new ProtobufWireCodec().DecodeBody(ProtoBody(
                MsgType.EnterWorldResp,
                new Pb.EnterWorldResponse
                {
                    Error = error, ServerSglId = ServerId, ServerEngineContract = ServerContract,
                })).Payload;
            Assert.That(pb.Error, Is.EqualTo(error));
            Assert.That(pb.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(pb.ServerEngineContract, Is.EqualTo(ServerContract));

            var json = (EnterWorldResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.EnterWorldResp,
                "{\"error\":\"" + error + "\",\"server_sgl_id\":\"" + ServerId +
                "\",\"server_engine_contract\":\"" + ServerContract + "\"}")).Payload;
            Assert.That(json.Error, Is.EqualTo(error));
            Assert.That(json.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(json.ServerEngineContract, Is.EqualTo(ServerContract));
        }

        /// <summary>
        /// An old gateway or server does not advertise them. Absent has to arrive as empty,
        /// never null, so the caller can treat it as "not checked" without dereferencing null.
        /// </summary>
        [Test]
        public void EnterWorldResponse_WithoutServerValues_DecodesAsEmptyInBothEncodings()
        {
            var pb = (EnterWorldResponse)new ProtobufWireCodec().DecodeBody(ProtoBody(
                MsgType.EnterWorldResp,
                new Pb.EnterWorldResponse { ServerAddr = "127.0.0.1:9000", JoinToken = "tok", Transport = "kcp" })).Payload;
            Assert.That(pb.ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(pb.ServerEngineContract, Is.Not.Null.And.Empty);

            var json = (EnterWorldResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.EnterWorldResp,
                "{\"server_addr\":\"127.0.0.1:9000\",\"join_token\":\"tok\",\"transport\":\"kcp\"}")).Payload;
            Assert.That(json.ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(json.ServerEngineContract, Is.Not.Null.And.Empty);

            var jsonNull = (EnterWorldResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.EnterWorldResp,
                "{\"join_token\":\"tok\",\"server_sgl_id\":null,\"server_engine_contract\":null}")).Payload;
            Assert.That(jsonNull.ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(jsonNull.ServerEngineContract, Is.Not.Null.And.Empty);
        }

        // -- Protocol version ----------------------------------------------------------------

        /// <summary>
        /// The fields are additive (proto3 field numbers 4, 5, 7 and 8, JSON omitempty), so they
        /// do not move the wire protocol version. A change here is a deliberate decision, not a
        /// side effect of these fields.
        /// </summary>
        [Test]
        public void GatewayCompatFields_DoNotMoveTheWireProtocolVersion()
        {
            Assert.That(WireProtocolVersion.Current, Is.EqualTo(3u));
            Assert.That(KickReasons.SglVersionMismatch, Is.EqualTo("sgl_version_mismatch"));
            Assert.That(KickReasons.EngineContractMismatch, Is.EqualTo("engine_contract_mismatch"));
        }
    }
}
