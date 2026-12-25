using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Google.Protobuf;
using NUnit.Framework;
using UnityEngine.TestTools;
using Cuvara.Netcode.Auth;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Codec;
using Cuvara.Netcode.Diagnostics;
using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.Transport;
using Pb = RpgMmo.Wire.V1;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// <see cref="NetworkSettings.SglId"/> through a whole connect, in both encodings, against a
    /// scripted gateway and game server: the configured id reaches the join request on the wire,
    /// an empty one sends nothing, a <c>sgl_version_mismatch</c> refusal surfaces as a named
    /// failure carrying both ids and is never asked again, and the server's echo lands in the
    /// diagnostics. The gateway hop is covered too: <see cref="NetworkSettings.SglId"/> and
    /// <see cref="NetworkSettings.EngineContract"/> reach <c>enter_world</c>, and a gateway
    /// <c>sgl_version_mismatch</c> or <c>engine_contract_mismatch</c> surfaces as a
    /// <see cref="NetworkException"/> with its <see cref="NetworkRefusal"/> code and all four
    /// values, without dialling a game server.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Editor-only: <see cref="NetworkClient"/> is UniTask-bound. The pure half (the refusal and
    /// the echo reading) runs headless in <see cref="SglIdRefusalTests"/>.
    /// </para>
    /// <para>
    /// The scripted server reads the client's frames in whichever encoding the client wrote them
    /// (the first byte says which) and answers in the same one; its replies are built with the
    /// generated protobuf types or as the JSON the Go struct tags produce, never with this
    /// package's codec, so no test is the codec checking itself.
    /// </para>
    /// <para>
    /// Connects cross a <c>UniTask</c> continuation, so the tests are [UnityTest] coroutines with
    /// wall-clock deadlines, like <c>NetworkClientRetryTests</c>.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class SglIdSessionTests
    {
        private const string ClientId =
            "sgl1-sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        private const string ServerId =
            "sgl1-sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

        // -- scripted backend ---------------------------------------------------------

        /// <summary>One client frame as the scripted server saw it.</summary>
        private readonly struct ClientFrame
        {
            public readonly MsgType Type;
            public readonly byte[] Body;
            public readonly WireEncoding Encoding;

            public ClientFrame(MsgType type, byte[] body, WireEncoding encoding)
            {
                Type = type;
                Body = body;
                Encoding = encoding;
            }
        }

        /// <summary>A one-connection scripted server: every client frame goes to a responder.</summary>
        private sealed class ScriptedTransport : ITransport
        {
            private readonly Func<ClientFrame, List<byte[]>> _respond;
            private readonly List<ClientFrame> _seen;
            private readonly Queue<byte[]> _inbound = new Queue<byte[]>();
            private UniTaskCompletionSource<byte[]> _parked;
            private bool _closed;

            public ScriptedTransport(Func<ClientFrame, List<byte[]>> respond, List<ClientFrame> seen)
            {
                _respond = respond;
                _seen = seen;
            }

            public string RemoteEndPoint => "scripted";
            public bool IsConnected => !_closed;

            public UniTask ConnectAsync(string host, int port, CancellationToken ct) => UniTask.CompletedTask;

            public UniTask<byte[]> ReadFrameAsync(CancellationToken ct)
            {
                if (_inbound.Count > 0)
                {
                    return UniTask.FromResult(_inbound.Dequeue());
                }

                _parked = new UniTaskCompletionSource<byte[]>();
                return _parked.Task;
            }

            public UniTask WriteFrameAsync(byte[] body, CancellationToken ct)
            {
                var frame = Read(body);
                lock (_seen) _seen.Add(frame);
                var responses = _respond(frame);
                if (responses != null)
                {
                    foreach (var r in responses) Deliver(r);
                }

                return UniTask.CompletedTask;
            }

            /// <summary>Push a server-initiated frame (a disconnect).</summary>
            public void Deliver(byte[] frame)
            {
                var parked = _parked;
                if (parked != null)
                {
                    _parked = null;
                    parked.TrySetResult(frame);
                }
                else
                {
                    _inbound.Enqueue(frame);
                }
            }

            public void Close() => _closed = true;
            public void Dispose() => _closed = true;

            private static ClientFrame Read(byte[] body)
            {
                var encoding = EncodingSniffer.Sniff(body);
                switch (encoding)
                {
                    case WireEncoding.Json:
                    {
                        var envelope = Cuvara.Netcode.Json.JsonParser.Parse(Encoding.UTF8.GetString(body));
                        return new ClientFrame((MsgType)envelope.GetInt("type"), body, encoding);
                    }
                    case WireEncoding.Protobuf:
                        return new ClientFrame((MsgType)Pb.Envelope.Parser.ParseFrom(body).Type, body, encoding);
                    default:
                        Assert.Fail("the client wrote a frame in no known encoding");
                        return default;
                }
            }
        }

        /// <summary>
        /// One scripted transport per Create call, in order: the gateway first, then one game
        /// server per join attempt. Dialling past the script fails the test.
        /// </summary>
        private sealed class ScriptedFactory : ITransportFactory
        {
            private readonly List<Func<ScriptedTransport>> _script = new List<Func<ScriptedTransport>>();
            public readonly List<ScriptedTransport> Created = new List<ScriptedTransport>();
            public readonly List<ClientFrame> Seen = new List<ClientFrame>();

            public ScriptedFactory Then(Func<ClientFrame, List<byte[]>> responder)
            {
                _script.Add(() => new ScriptedTransport(responder, Seen));
                return this;
            }

            public ITransport Create(TransportKind kind)
            {
                Assert.That(Created.Count, Is.LessThan(_script.Count),
                    "the flow dialed more connections than the script expected");
                var t = _script[Created.Count]();
                Created.Add(t);
                return t;
            }

            public List<ClientFrame> JoinRequests()
            {
                lock (Seen) return Seen.FindAll(f => f.Type == MsgType.JoinToken);
            }

            public List<ClientFrame> EnterWorldRequests()
            {
                lock (Seen) return Seen.FindAll(f => f.Type == MsgType.EnterWorld);
            }
        }

        // -- server frames, in the encoding the client speaks ----------------------------

        private static byte[] Proto(MsgType type, IMessage payload) =>
            new Pb.Envelope { Type = (uint)type, Payload = ByteString.CopyFrom(payload.ToByteArray()) }.ToByteArray();

        private static byte[] Json(MsgType type, string payloadJson) =>
            Encoding.UTF8.GetBytes("{\"type\":" + (int)type + ",\"payload\":" + payloadJson + "}");

        private static byte[] AuthOk(bool proto) => proto
            ? Proto(MsgType.AuthResp, new Pb.AuthResponse
            {
                Ok = true, UserId = "u1", ProtocolVersion = WireProtocolVersion.Current,
            })
            : Json(MsgType.AuthResp,
                "{\"ok\":true,\"user_id\":\"u1\",\"protocol_version\":" + WireProtocolVersion.Current + "}");

        private static byte[] AssignOk(bool proto) => proto
            ? Proto(MsgType.EnterWorldResp, new Pb.EnterWorldResponse
            {
                ServerAddr = "127.0.0.1:9000", JoinToken = "tok", Transport = "kcp",
            })
            : Json(MsgType.EnterWorldResp,
                "{\"server_addr\":\"127.0.0.1:9000\",\"join_token\":\"tok\",\"transport\":\"kcp\"}");

        /// <summary>A join reply; <paramref name="sglId"/> null means the field is not sent at all.</summary>
        private static byte[] JoinReply(bool proto, bool ok, string error, string sglId)
        {
            if (proto)
            {
                var m = new Pb.JoinTokenResponse
                {
                    Ok = ok,
                    UserId = ok ? "u1" : string.Empty,
                    Error = error ?? string.Empty,
                    TickRate = ok ? 60u : 0u,
                    ProtocolVersion = WireProtocolVersion.Current,
                };
                if (sglId != null)
                {
                    m.SglId = sglId;
                }

                return Proto(MsgType.JoinTokenResp, m);
            }

            var json = new StringBuilder("{\"ok\":").Append(ok ? "true" : "false");
            if (ok) json.Append(",\"user_id\":\"u1\",\"tick_rate\":60");
            if (!string.IsNullOrEmpty(error)) json.Append(",\"error\":\"").Append(error).Append('"');
            json.Append(",\"protocol_version\":").Append(WireProtocolVersion.Current);
            if (sglId != null) json.Append(",\"sgl_id\":\"").Append(sglId).Append('"');
            json.Append('}');
            return Json(MsgType.JoinTokenResp, json.ToString());
        }

        private static byte[] ServerShutdown(bool proto) => proto
            ? Proto(MsgType.Disconnect, new Pb.DisconnectMessage { Reason = KickReasons.ServerShutdown })
            : Json(MsgType.Disconnect, "{\"reason\":\"" + KickReasons.ServerShutdown + "\"}");

        /// <summary>Gateway: auth ok; every enter_world answered with an assignment.</summary>
        private static Func<ClientFrame, List<byte[]>> Gateway(bool proto) => frame =>
        {
            switch (frame.Type)
            {
                case MsgType.Auth:
                    return new List<byte[]> { AuthOk(proto) };
                case MsgType.EnterWorld:
                    return new List<byte[]> { AssignOk(proto) };
                default:
                    return null; // pings: irrelevant here
            }
        };

        /// <summary>A gateway refusal on enter_world, carrying the server's id and contract.</summary>
        private static byte[] AssignRefused(bool proto, string error, string serverSglId, string serverContract) => proto
            ? Proto(MsgType.EnterWorldResp, new Pb.EnterWorldResponse
            {
                Error = error, ServerSglId = serverSglId, ServerEngineContract = serverContract,
            })
            : Json(MsgType.EnterWorldResp,
                "{\"error\":\"" + error + "\",\"server_sgl_id\":\"" + serverSglId +
                "\",\"server_engine_contract\":\"" + serverContract + "\"}");

        /// <summary>Gateway: auth ok; every enter_world refused with <paramref name="error"/>.</summary>
        private static Func<ClientFrame, List<byte[]>> RefusingGateway(
            bool proto, string error, string serverSglId, string serverContract) => frame =>
        {
            switch (frame.Type)
            {
                case MsgType.Auth:
                    return new List<byte[]> { AuthOk(proto) };
                case MsgType.EnterWorld:
                    return new List<byte[]> { AssignRefused(proto, error, serverSglId, serverContract) };
                default:
                    return null;
            }
        };

        private static Func<ClientFrame, List<byte[]>> GameServer(byte[] joinReply) => frame =>
            frame.Type == MsgType.JoinToken ? new List<byte[]> { joinReply } : null;

        // -- reading the client's join request --------------------------------------------

        /// <summary>The <c>sgl_id</c> the client put on the wire; null when the field is absent.</summary>
        private static string SentSglId(ClientFrame join)
        {
            if (join.Encoding == WireEncoding.Protobuf)
            {
                var envelope = Pb.Envelope.Parser.ParseFrom(join.Body);
                var request = Pb.JoinTokenRequest.Parser.ParseFrom(envelope.Payload);
                // proto3 elides an empty string, so empty here IS "absent on the wire".
                return request.SglId.Length == 0 ? null : request.SglId;
            }

            var payload = Cuvara.Netcode.Json.JsonParser.Parse(Encoding.UTF8.GetString(join.Body));
            Assert.That(payload.TryGetMember("payload", out var body), Is.True);
            return body.TryGetMember("sgl_id", out var id) ? id.AsString() : null;
        }

        /// <summary>
        /// The <c>sgl_id</c> and <c>engine_contract</c> the client put in enter_world; null for a
        /// field absent from the wire.
        /// </summary>
        private static (string SglId, string EngineContract) SentCompat(ClientFrame enter)
        {
            if (enter.Encoding == WireEncoding.Protobuf)
            {
                var envelope = Pb.Envelope.Parser.ParseFrom(enter.Body);
                var request = Pb.EnterWorldRequest.Parser.ParseFrom(envelope.Payload);
                // proto3 elides an empty string, so empty here IS "absent on the wire".
                return (request.SglId.Length == 0 ? null : request.SglId,
                    request.EngineContract.Length == 0 ? null : request.EngineContract);
            }

            var payload = Cuvara.Netcode.Json.JsonParser.Parse(Encoding.UTF8.GetString(enter.Body));
            Assert.That(payload.TryGetMember("payload", out var body), Is.True);
            return (body.TryGetMember("sgl_id", out var id) ? id.AsString() : null,
                body.TryGetMember("engine_contract", out var contract) ? contract.AsString() : null);
        }

        // -- harness ------------------------------------------------------------------------

        private static IWireCodec Codec(bool proto) =>
            proto ? (IWireCodec)new ProtobufWireCodec() : new JsonWireCodec();

        private const string ClientContract = "1.2";
        private const string ServerContract = "1.1";

        private static NetworkSettings Settings(string sglId, string engineContract)
        {
            var settings = Settings(sglId);
            settings.EngineContract = engineContract;
            return settings;
        }

        private static NetworkSettings Settings(string sglId) => new NetworkSettings
        {
            SglId = sglId,
            JoinAttempts = 3,
            JoinRetryDelay = TimeSpan.FromMilliseconds(1),
            RetryJitter = TimeSpan.Zero,
            ReconnectDelay = TimeSpan.FromMilliseconds(1),
            ReconnectAttempts = 3,
            // Synchronous, as in NetworkClientRetryTests: headless CI never pumps the editor
            // tick that completes a real delay.
            DelayScheduler = (delay, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            },
        };

        private sealed class RecordingLog : INetLog
        {
            public readonly List<string> Lines = new List<string>();
            public void Info(string message) { lock (Lines) Lines.Add("I " + message); }
            public void Warn(string message) { lock (Lines) Lines.Add("W " + message); }
            public void Error(string message, Exception exception = null)
            {
                lock (Lines) Lines.Add("E " + message + (exception == null ? "" : " :: " + exception));
            }

            public int Count(string prefix, string fragment)
            {
                lock (Lines) return Lines.FindAll(l => l.StartsWith(prefix, StringComparison.Ordinal) && l.Contains(fragment)).Count;
            }

            public override string ToString() { lock (Lines) return string.Join("\n", Lines); }
        }

        private sealed class StaticAuth : IAuthProvider
        {
            public UniTask<string> GetJwtAsync(CancellationToken ct) => UniTask.FromResult("jwt");
        }

        private static DateTime Deadline(double seconds = 15) => DateTime.UtcNow.AddSeconds(seconds);

        private static async UniTask<Exception> Connect(NetworkClient client)
        {
            try
            {
                await client.ConnectAsync("map_01", CancellationToken.None);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        /// <summary>
        /// Starts a connect whose outcome lands in the returned result. The caller waits inline
        /// (<c>for (...) yield return null</c>): the EditMode runner only reliably pumps that,
        /// not a nested coroutine.
        /// </summary>
        private static ConnectResult StartConnect(NetworkClient client)
        {
            var result = new ConnectResult();
            Connect(client).ContinueWith(ex => { result.Failure = ex; result.Done = true; }).Forget();
            return result;
        }

        private sealed class ConnectResult
        {
            public bool Done;
            public Exception Failure;
        }

        // -- the configured id reaches the wire --------------------------------------------

        [UnityTest]
        public IEnumerator ConfiguredId_IsSentAndTheEchoIsRecorded_Json() => ConfiguredIdIsSent(false);

        [UnityTest]
        public IEnumerator ConfiguredId_IsSentAndTheEchoIsRecorded_Protobuf() => ConfiguredIdIsSent(true);

        private static IEnumerator ConfiguredIdIsSent(bool proto)
        {
            var factory = new ScriptedFactory()
                .Then(Gateway(proto))
                .Then(GameServer(JoinReply(proto, true, null, ClientId)));
            var log = new RecordingLog();
            var client = new NetworkClient(Settings(ClientId), factory, Codec(proto), log, new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            Assert.That(result.Failure, Is.Null, result.Failure + "\n" + log);
            var joins = factory.JoinRequests();
            Assert.That(joins.Count, Is.EqualTo(1));
            Assert.That(joins[0].Encoding, Is.EqualTo(proto ? WireEncoding.Protobuf : WireEncoding.Json));
            Assert.That(SentSglId(joins[0]), Is.EqualTo(ClientId));

            Assert.That(client.State, Is.EqualTo(NetworkClientState.InWorld));
            Assert.That(client.ServerSglId, Is.EqualTo(ClientId));
            Assert.That(client.GetDiagnostics().ServerSglId, Is.EqualTo(ClientId));
            Assert.That(log.Count("W ", "Shared.GameLogic"), Is.Zero, "matching ids are not worth a warning:\n" + log);
            client.Dispose();
        }

        // -- an empty setting sends nothing --------------------------------------------------

        [UnityTest]
        public IEnumerator EmptySetting_SendsNoSglId_Json() => EmptySettingSendsNothing(false, string.Empty);

        [UnityTest]
        public IEnumerator EmptySetting_SendsNoSglId_Protobuf() => EmptySettingSendsNothing(true, string.Empty);

        [UnityTest]
        public IEnumerator NullSetting_SendsNoSglId_Json() => EmptySettingSendsNothing(false, null);

        [UnityTest]
        public IEnumerator NullSetting_SendsNoSglId_Protobuf() => EmptySettingSendsNothing(true, null);

        private static IEnumerator EmptySettingSendsNothing(bool proto, string setting)
        {
            var factory = new ScriptedFactory()
                .Then(Gateway(proto))
                .Then(GameServer(JoinReply(proto, true, null, ServerId)));
            var log = new RecordingLog();
            var client = new NetworkClient(Settings(setting), factory, Codec(proto), log, new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            Assert.That(result.Failure, Is.Null, result.Failure + "\n" + log);
            var joins = factory.JoinRequests();
            Assert.That(joins.Count, Is.EqualTo(1));
            Assert.That(SentSglId(joins[0]), Is.Null, "an empty setting must not put sgl_id on the wire");
            var enters = factory.EnterWorldRequests();
            Assert.That(enters.Count, Is.EqualTo(1));
            Assert.That(SentCompat(enters[0]), Is.EqualTo(((string)null, (string)null)),
                "empty settings must not put sgl_id or engine_contract in enter_world");
            if (proto)
            {
                // The legacy request, byte for byte.
                var payload = Pb.Envelope.Parser.ParseFrom(joins[0].Body).Payload.ToByteArray();
                Assert.That(payload, Is.EqualTo(new Pb.JoinTokenRequest
                {
                    Token = "tok", ProtocolVersion = WireProtocolVersion.Current,
                }.ToByteArray()));
            }
            else
            {
                Assert.That(Encoding.UTF8.GetString(joins[0].Body), Does.Not.Contain("sgl_id"));
            }

            // A server that echoes its id to a client that sent none admits it: not ours to judge.
            Assert.That(client.State, Is.EqualTo(NetworkClientState.InWorld));
            Assert.That(client.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(log.Count("W ", "Shared.GameLogic"), Is.Zero, log.ToString());
            client.Dispose();
        }

        [Test]
        public void DefaultSetting_IsEmpty_NotNull()
        {
            Assert.That(new NetworkSettings().SglId, Is.Not.Null.And.Empty);
        }

        // -- a mismatch refusal is named, carries both ids, and is not asked again ---------

        [UnityTest]
        public IEnumerator MismatchRefusal_IsNamed_AndTheJoinLoopDoesNotRetryIt_Json() => MismatchRefusalIsTerminal(false);

        [UnityTest]
        public IEnumerator MismatchRefusal_IsNamed_AndTheJoinLoopDoesNotRetryIt_Protobuf() => MismatchRefusalIsTerminal(true);

        private static IEnumerator MismatchRefusalIsTerminal(bool proto)
        {
            // JoinAttempts is 3: a retry would dial a second game server, which the script
            // does not have, so it would fail the test at Create as well as at the count.
            var factory = new ScriptedFactory()
                .Then(Gateway(proto))
                .Then(GameServer(JoinReply(proto, false, KickReasons.SglVersionMismatch, ServerId)));
            var log = new RecordingLog();
            var client = new NetworkClient(Settings(ClientId), factory, Codec(proto), log, new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            Assert.That(result.Failure, Is.InstanceOf<NetworkException>(), result.Failure + "\n" + log);
            var ex = (NetworkException)result.Failure;
            Assert.That(ex.ServerError, Is.EqualTo(KickReasons.SglVersionMismatch));
            Assert.That(ex.IsSglVersionMismatch, Is.True);
            Assert.That(ex.ClientSglId, Is.EqualTo(ClientId));
            Assert.That(ex.ServerSglId, Is.EqualTo(ServerId));

            Assert.That(factory.JoinRequests().Count, Is.EqualTo(1), "the join loop asked again:\n" + log);
            Assert.That(factory.Created.Count, Is.EqualTo(2), "gateway + one game server, nothing more");
            Assert.That(client.State, Is.EqualTo(NetworkClientState.Disconnected));
            Assert.That(client.ServerSglId, Is.Empty);
            client.Dispose();
        }

        /// <summary>
        /// A server that requires an id refuses a client that sent none; the failure says the
        /// client advertised nothing rather than showing an empty id.
        /// </summary>
        [UnityTest]
        public IEnumerator RefusalOfAClientThatSentNoId_CarriesAnEmptyClientId()
        {
            var factory = new ScriptedFactory()
                .Then(Gateway(false))
                .Then(GameServer(JoinReply(false, false, KickReasons.SglVersionMismatch, ServerId)));
            var client = new NetworkClient(Settings(string.Empty), factory, Codec(false), new RecordingLog(), new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            var ex = result.Failure as NetworkException;
            Assert.That(ex, Is.Not.Null, result.Failure?.ToString());
            Assert.That(ex.IsSglVersionMismatch, Is.True);
            Assert.That(ex.ClientSglId, Is.Empty);
            Assert.That(ex.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(ex.Message, Does.Contain("(not advertised)"));
            Assert.That(factory.JoinRequests().Count, Is.EqualTo(1));
            client.Dispose();
        }

        /// <summary>
        /// A server redeployed with different shared logic while the client was in the world:
        /// the reconnect round is refused, and the loop stops on that round instead of burning
        /// its budget against the same answer.
        /// </summary>
        [UnityTest]
        public IEnumerator MismatchRefusalDuringReconnect_StopsAfterOneRound()
        {
            const bool proto = false;
            var factory = new ScriptedFactory()
                .Then(Gateway(proto))
                .Then(GameServer(JoinReply(proto, true, null, ClientId)))
                .Then(Gateway(proto))
                .Then(GameServer(JoinReply(proto, false, KickReasons.SglVersionMismatch, ServerId)));
            var log = new RecordingLog();
            var client = new NetworkClient(Settings(ClientId), factory, Codec(proto), log, new StaticAuth());
            var attemptsStarted = 0;
            Exception reconnectFailure = null;
            client.ReconnectAttemptStarted += _ => attemptsStarted++;
            client.ReconnectFailed += ex => reconnectFailure = ex;
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");
            Assert.That(result.Failure, Is.Null, result.Failure + "\n" + log);

            factory.Created[1].Deliver(ServerShutdown(proto));
            for (var t = Deadline(); reconnectFailure == null && DateTime.UtcNow < t;) yield return null;

            Assert.That(reconnectFailure, Is.InstanceOf<ReconnectExhaustedException>(), log.ToString());
            var exhausted = (ReconnectExhaustedException)reconnectFailure;
            Assert.That(exhausted.Permanent, Is.True);
            Assert.That(exhausted.Attempts, Is.EqualTo(1));
            Assert.That(attemptsStarted, Is.EqualTo(1), "the reconnect loop asked again:\n" + log);

            var inner = exhausted.InnerException as NetworkException;
            Assert.That(inner, Is.Not.Null);
            Assert.That(inner.IsSglVersionMismatch, Is.True);
            Assert.That(inner.ClientSglId, Is.EqualTo(ClientId));
            Assert.That(inner.ServerSglId, Is.EqualTo(ServerId));

            Assert.That(factory.JoinRequests().Count, Is.EqualTo(2), "the first join and the one refused round");
            Assert.That(factory.Created.Count, Is.EqualTo(4));
            Assert.That(client.State, Is.EqualTo(NetworkClientState.Ended));
            client.Dispose();
        }

        // -- the echo on an admitted join ------------------------------------------------------

        [UnityTest]
        public IEnumerator EmptyEcho_IsAnOldServer_AdmittedWithOneWarning_Json() => EmptyEchoIsAdmitted(false);

        [UnityTest]
        public IEnumerator EmptyEcho_IsAnOldServer_AdmittedWithOneWarning_Protobuf() => EmptyEchoIsAdmitted(true);

        private static IEnumerator EmptyEchoIsAdmitted(bool proto)
        {
            var factory = new ScriptedFactory()
                .Then(Gateway(proto))
                .Then(GameServer(JoinReply(proto, true, null, null)));
            var log = new RecordingLog();
            var client = new NetworkClient(Settings(ClientId), factory, Codec(proto), log, new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            Assert.That(result.Failure, Is.Null, result.Failure + "\n" + log);
            Assert.That(client.State, Is.EqualTo(NetworkClientState.InWorld));
            Assert.That(client.ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(client.GetDiagnostics().ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(log.Count("W ", "did not advertise a Shared.GameLogic id"), Is.EqualTo(1), log.ToString());
            client.Dispose();
        }

        /// <summary>
        /// A server that only warns admits a client with a different id. The client records the
        /// server's id and warns, and never refuses on its own: that decision is the server's.
        /// </summary>
        [UnityTest]
        public IEnumerator DifferentEcho_OnAnAdmittedJoin_IsRecordedAndWarned_NeverRefused()
        {
            var factory = new ScriptedFactory()
                .Then(Gateway(false))
                .Then(GameServer(JoinReply(false, true, null, ServerId)));
            var log = new RecordingLog();
            var client = new NetworkClient(Settings(ClientId), factory, Codec(false), log, new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            Assert.That(result.Failure, Is.Null, result.Failure + "\n" + log);
            Assert.That(client.State, Is.EqualTo(NetworkClientState.InWorld));
            Assert.That(client.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(client.GetDiagnostics().ServerSglId, Is.EqualTo(ServerId));
            Assert.That(log.Count("W ", "Shared.GameLogic ids differ"), Is.EqualTo(1), log.ToString());
            client.Dispose();
        }

        // -- the gateway hop: enter_world carries both values ---------------------------------

        [UnityTest]
        public IEnumerator ConfiguredIdAndContract_ReachEnterWorld_Json() => ConfiguredValuesReachEnterWorld(false);

        [UnityTest]
        public IEnumerator ConfiguredIdAndContract_ReachEnterWorld_Protobuf() => ConfiguredValuesReachEnterWorld(true);

        private static IEnumerator ConfiguredValuesReachEnterWorld(bool proto)
        {
            var factory = new ScriptedFactory()
                .Then(Gateway(proto))
                .Then(GameServer(JoinReply(proto, true, null, ClientId)));
            var log = new RecordingLog();
            var client = new NetworkClient(
                Settings(ClientId, ClientContract), factory, Codec(proto), log, new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            Assert.That(result.Failure, Is.Null, result.Failure + "\n" + log);
            var enters = factory.EnterWorldRequests();
            Assert.That(enters.Count, Is.EqualTo(1));
            Assert.That(enters[0].Encoding, Is.EqualTo(proto ? WireEncoding.Protobuf : WireEncoding.Json));
            Assert.That(SentCompat(enters[0]), Is.EqualTo((ClientId, ClientContract)));
            // The join request still carries the id; the contract is a gateway-hop field only.
            Assert.That(SentSglId(factory.JoinRequests()[0]), Is.EqualTo(ClientId));
            Assert.That(client.State, Is.EqualTo(NetworkClientState.InWorld));
            client.Dispose();
        }

        [Test]
        public void DefaultEngineContract_IsEmpty_NotNull()
        {
            Assert.That(new NetworkSettings().EngineContract, Is.Not.Null.And.Empty);
        }

        // -- the gateway hop: both refusals are named, carry four values, never retried -------

        [UnityTest]
        public IEnumerator GatewaySglRefusal_IsNamed_AndNeverDialsAGameServer_Json() =>
            GatewayRefusalIsTerminal(false, KickReasons.SglVersionMismatch, NetworkRefusal.SglVersionMismatch);

        [UnityTest]
        public IEnumerator GatewaySglRefusal_IsNamed_AndNeverDialsAGameServer_Protobuf() =>
            GatewayRefusalIsTerminal(true, KickReasons.SglVersionMismatch, NetworkRefusal.SglVersionMismatch);

        [UnityTest]
        public IEnumerator GatewayContractRefusal_IsNamed_AndNeverDialsAGameServer_Json() =>
            GatewayRefusalIsTerminal(false, KickReasons.EngineContractMismatch, NetworkRefusal.EngineContractMismatch);

        [UnityTest]
        public IEnumerator GatewayContractRefusal_IsNamed_AndNeverDialsAGameServer_Protobuf() =>
            GatewayRefusalIsTerminal(true, KickReasons.EngineContractMismatch, NetworkRefusal.EngineContractMismatch);

        private static IEnumerator GatewayRefusalIsTerminal(bool proto, string error, NetworkRefusal refusal)
        {
            // JoinAttempts is 3 and the script has only the gateway: a retry that redialled
            // would fail at Create, and one that reused the gateway would show a second
            // enter_world.
            var factory = new ScriptedFactory()
                .Then(RefusingGateway(proto, error, ServerId, ServerContract));
            var log = new RecordingLog();
            var client = new NetworkClient(
                Settings(ClientId, ClientContract), factory, Codec(proto), log, new StaticAuth());
            var result = StartConnect(client);
            for (var t = Deadline(); !result.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(result.Done, Is.True, "connect never finished");

            Assert.That(result.Failure, Is.InstanceOf<NetworkException>(), result.Failure + "\n" + log);
            var ex = (NetworkException)result.Failure;
            Assert.That(ex.ServerError, Is.EqualTo(error));
            Assert.That(ex.Refusal, Is.EqualTo(refusal));
            Assert.That(ex.ClientSglId, Is.EqualTo(ClientId));
            Assert.That(ex.ServerSglId, Is.EqualTo(ServerId));
            Assert.That(ex.ClientEngineContract, Is.EqualTo(ClientContract));
            Assert.That(ex.ServerEngineContract, Is.EqualTo(ServerContract));

            Assert.That(factory.EnterWorldRequests().Count, Is.EqualTo(1), "the join loop asked again:\n" + log);
            Assert.That(factory.JoinRequests().Count, Is.Zero, "a refused assignment must not reach a game server");
            Assert.That(factory.Created.Count, Is.EqualTo(1), "the gateway only, nothing more");
            Assert.That(client.State, Is.EqualTo(NetworkClientState.Disconnected));
            client.Dispose();
        }

        [Test]
        public void WithoutASession_TheDiagnosticsCarryNoServerId()
        {
            var client = new NetworkClient(Settings(ClientId), new ScriptedFactory(), new JsonWireCodec(), new RecordingLog());
            Assert.That(client.ServerSglId, Is.Not.Null.And.Empty);
            Assert.That(client.GetDiagnostics().ServerSglId, Is.Not.Null.And.Empty);
            client.Dispose();
        }
    }
}
