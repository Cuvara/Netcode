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
    /// The Shared.GameLogic content id (<c>sgl_id</c>) through both codecs, in the direction
    /// each half actually travels: <c>JoinTokenRequest.sgl_id = 3</c> outbound,
    /// <c>JoinTokenResponse.sgl_id = 7</c> inbound.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outbound requests are encoded by this package's codec and read back with the GENERATED
    /// parser or as JSON text; inbound responses are built with the generated types (the bytes
    /// the server's encoder produces) or as the JSON the Go struct tags produce. Neither side
    /// of a test is this package checking itself.
    /// </para>
    /// <para>
    /// An id that decodes to empty looks exactly like an old server that does not advertise
    /// one, which the client must accept. So a plumbing mistake here does not fail, it
    /// silently turns every SGL check off. That is the failure these tests exist for.
    /// </para>
    /// </remarks>
    public class SglIdWireTests
    {
        private const string ClientId =
            "sgl1-sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        private const string ServerId =
            "sgl1-sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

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

        // -- JoinTokenRequest, outbound ------------------------------------------------

        [Test]
        public void JoinTokenRequest_CarriesTheConfiguredIdInBothEncodings()
        {
            var request = new JoinTokenRequest { Token = "jt", SglId = ClientId };

            var pb = ParsePbPayload(
                new ProtobufWireCodec().EncodeBody(MsgType.JoinToken, request), Pb.JoinTokenRequest.Parser);
            Assert.That(pb.SglId, Is.EqualTo(ClientId));
            // Additive: the existing fields are still where they were.
            Assert.That(pb.Token, Is.EqualTo("jt"));
            Assert.That(pb.ProtocolVersion, Is.EqualTo(WireProtocolVersion.Current));

            var json = JsonPayload(new JsonWireCodec().EncodeBody(MsgType.JoinToken, request));
            Assert.That(json.GetString("sgl_id"), Is.EqualTo(ClientId));
            Assert.That(json.GetString("token"), Is.EqualTo("jt"));
        }

        /// <summary>
        /// An empty id is the legacy behaviour: it produces the bytes a client predating the
        /// field produced, in both encodings, so an old server sees nothing new.
        /// </summary>
        [Test]
        public void JoinTokenRequest_WithNoId_IsByteIdenticalToAPreSglClient()
        {
            var request = new JoinTokenRequest { Token = "jt" };

            string json = Encoding.UTF8.GetString(new JsonWireCodec().EncodeBody(MsgType.JoinToken, request));
            Assert.That(json, Is.EqualTo(
                "{\"type\":5,\"payload\":{\"token\":\"jt\",\"protocol_version\":" + WireProtocolVersion.Current + "}}"));
            Assert.That(json, Does.Not.Contain("sgl_id"));

            byte[] proto = new ProtobufWireCodec().EncodeBody(MsgType.JoinToken, request);
            var expected = new Pb.Envelope
            {
                Type = (uint)MsgType.JoinToken,
                Payload = ByteString.CopyFrom(new Pb.JoinTokenRequest
                {
                    Token = "jt",
                    ProtocolVersion = WireProtocolVersion.Current,
                }.ToByteArray()),
            }.ToByteArray();
            Assert.That(proto, Is.EqualTo(expected));
            Assert.That(ParsePbPayload(proto, Pb.JoinTokenRequest.Parser).SglId, Is.Empty);
        }

        [Test]
        public void JoinTokenRequest_NullIdIsSentAsNothing_RatherThanThrowing()
        {
            var request = new JoinTokenRequest { Token = "jt", SglId = null };

            var pb = ParsePbPayload(
                new ProtobufWireCodec().EncodeBody(MsgType.JoinToken, request), Pb.JoinTokenRequest.Parser);
            Assert.That(pb.SglId, Is.Empty);

            string json = Encoding.UTF8.GetString(new JsonWireCodec().EncodeBody(MsgType.JoinToken, request));
            Assert.That(json, Does.Not.Contain("sgl_id"));
        }

        // -- JoinTokenResponse, inbound -----------------------------------------------

        [Test]
        public void JoinTokenResponse_SurfacesTheServerIdOnSuccessInBothEncodings()
        {
            var pb = (JoinTokenResponse)new ProtobufWireCodec().DecodeBody(ProtoBody(
                MsgType.JoinTokenResp,
                new Pb.JoinTokenResponse
                {
                    Ok = true, UserId = "u", ProtocolVersion = WireProtocolVersion.Current, SglId = ServerId,
                })).Payload;
            Assert.That(pb.Ok, Is.True);
            Assert.That(pb.SglId, Is.EqualTo(ServerId));

            var json = (JoinTokenResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.JoinTokenResp,
                "{\"ok\":true,\"user_id\":\"u\",\"protocol_version\":" + WireProtocolVersion.Current +
                ",\"sgl_id\":\"" + ServerId + "\"}")).Payload;
            Assert.That(json.Ok, Is.True);
            Assert.That(json.SglId, Is.EqualTo(ServerId));
        }

        /// <summary>
        /// The refusal carries the server's id next to the reason, so the client can say which
        /// build it failed against.
        /// </summary>
        [Test]
        public void JoinTokenResponse_SurfacesTheServerIdOnAMismatchRefusalInBothEncodings()
        {
            var pb = (JoinTokenResponse)new ProtobufWireCodec().DecodeBody(ProtoBody(
                MsgType.JoinTokenResp,
                new Pb.JoinTokenResponse
                {
                    Ok = false,
                    Error = KickReasons.SglVersionMismatch,
                    ProtocolVersion = WireProtocolVersion.Current,
                    SglId = ServerId,
                })).Payload;
            Assert.That(pb.Ok, Is.False);
            Assert.That(pb.Error, Is.EqualTo("sgl_version_mismatch"));
            Assert.That(pb.SglId, Is.EqualTo(ServerId));

            var json = (JoinTokenResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.JoinTokenResp,
                "{\"ok\":false,\"error\":\"sgl_version_mismatch\",\"protocol_version\":" +
                WireProtocolVersion.Current + ",\"sgl_id\":\"" + ServerId + "\"}")).Payload;
            Assert.That(json.Ok, Is.False);
            Assert.That(json.Error, Is.EqualTo(KickReasons.SglVersionMismatch));
            Assert.That(json.SglId, Is.EqualTo(ServerId));
        }

        /// <summary>
        /// An old server does not advertise an id. Absent has to arrive as empty, never null,
        /// so the caller can treat it as "not checked" without dereferencing null.
        /// </summary>
        [Test]
        public void JoinTokenResponse_WithoutAnId_DecodesAsEmptyInBothEncodings()
        {
            var pb = (JoinTokenResponse)new ProtobufWireCodec().DecodeBody(ProtoBody(
                MsgType.JoinTokenResp,
                new Pb.JoinTokenResponse { Ok = true, UserId = "u", ProtocolVersion = WireProtocolVersion.Current })).Payload;
            Assert.That(pb.SglId, Is.Not.Null.And.Empty);

            var json = (JoinTokenResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.JoinTokenResp,
                "{\"ok\":true,\"user_id\":\"u\",\"protocol_version\":" + WireProtocolVersion.Current + "}")).Payload;
            Assert.That(json.SglId, Is.Not.Null.And.Empty);

            var jsonNull = (JoinTokenResponse)new JsonWireCodec().DecodeBody(JsonBody(
                MsgType.JoinTokenResp, "{\"ok\":true,\"user_id\":\"u\",\"sgl_id\":null}")).Payload;
            Assert.That(jsonNull.SglId, Is.Not.Null.And.Empty);
        }

        // -- Protocol version ---------------------------------------------------------

        /// <summary>
        /// The field is additive (proto3 field numbers 3 and 7, JSON omitempty), so it does not
        /// move the wire protocol version. A change here is a deliberate decision, not a side
        /// effect of this field.
        /// </summary>
        [Test]
        public void SglId_DoesNotMoveTheWireProtocolVersion()
        {
            Assert.That(WireProtocolVersion.Current, Is.EqualTo(3u));
            Assert.That(KickReasons.SglVersionMismatch, Is.EqualTo("sgl_version_mismatch"));
        }
    }
}
