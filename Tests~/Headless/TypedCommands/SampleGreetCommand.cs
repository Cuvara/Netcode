using System;
using System.Collections.Generic;
using System.Text;
using Google.Protobuf;
using NUnit.Framework;
using Cuvara.Netcode.Codec;
using Cuvara.Netcode.Commands;
using Cuvara.Netcode.Diagnostics;
using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.Protocol.Messages;
using Pb = RpgMmo.Wire.V1;

namespace Cuvara.Netcode.Tests.Headless.TypedCommands
{
    /// <summary>The sample custom command's request: greet <see cref="Name"/>, <see cref="Times"/> times.</summary>
    public readonly struct GreetRequest
    {
        public GreetRequest(string name, byte times)
        {
            Name = name;
            Times = times;
        }

        public string Name { get; }

        public byte Times { get; }
    }

    /// <summary>The sample custom command's response.</summary>
    public readonly struct GreetReply
    {
        public GreetReply(string text)
        {
            Text = text;
        }

        public string Text { get; }
    }

    /// <summary>Hand-written little layout: one byte of repeat count, then UTF-8 name.</summary>
    public sealed class GreetRequestCodec : ICustomPayloadCodec<GreetRequest>
    {
        public byte[] Encode(GreetRequest value)
        {
            byte[] name = Encoding.UTF8.GetBytes(value.Name ?? string.Empty);
            byte[] bytes = new byte[1 + name.Length];
            bytes[0] = value.Times;
            Buffer.BlockCopy(name, 0, bytes, 1, name.Length);
            return bytes;
        }

        public bool TryDecode(ReadOnlySpan<byte> payload, out GreetRequest value)
        {
            if (payload.Length < 1)
            {
                value = default;
                return false;
            }

            value = new GreetRequest(Encoding.UTF8.GetString(payload.Slice(1)), payload[0]);
            return true;
        }
    }

    /// <summary>Strict UTF-8 text: invalid bytes are refused, not replaced.</summary>
    public sealed class GreetReplyCodec : ICustomPayloadCodec<GreetReply>
    {
        private static readonly UTF8Encoding Strict = new UTF8Encoding(false, true);

        public byte[] Encode(GreetReply value) => Strict.GetBytes(value.Text ?? string.Empty);

        public bool TryDecode(ReadOnlySpan<byte> payload, out GreetReply value)
        {
            try
            {
                value = new GreetReply(Strict.GetString(payload));
                return true;
            }
            catch (DecoderFallbackException)
            {
                value = default;
                return false;
            }
        }
    }

    /// <summary>Counts decodes, so a test can prove one push is decoded once however many handlers listen.</summary>
    public sealed class CountingReplyCodec : ICustomPayloadCodec<GreetReply>
    {
        private readonly GreetReplyCodec _inner = new GreetReplyCodec();

        public int Decodes { get; private set; }

        public byte[] Encode(GreetReply value) => _inner.Encode(value);

        public bool TryDecode(ReadOnlySpan<byte> payload, out GreetReply value)
        {
            Decodes++;
            return _inner.TryDecode(payload, out value);
        }
    }

    /// <summary>A codec that throws instead of returning false, which the contract tells it not to.</summary>
    public sealed class ThrowingReplyCodec : ICustomPayloadCodec<GreetReply>
    {
        public byte[] Encode(GreetReply value) => Array.Empty<byte>();

        public bool TryDecode(ReadOnlySpan<byte> payload, out GreetReply value) =>
            throw new InvalidOperationException("codec bug");
    }

    /// <summary>Another payload type, to prove an opcode cannot be subscribed with two types.</summary>
    public sealed class NumberCodec : ICustomPayloadCodec<int>
    {
        public byte[] Encode(int value) => BitConverter.GetBytes(value);

        public bool TryDecode(ReadOnlySpan<byte> payload, out int value)
        {
            if (payload.Length != 4)
            {
                value = 0;
                return false;
            }

            value = BitConverter.ToInt32(payload.ToArray(), 0);
            return true;
        }
    }

    /// <summary>The sample command itself: opcode 1000, built once like a customer would.</summary>
    public static class SampleCommands
    {
        public const uint GreetOpcode = 1000;

        public static readonly CustomCommand<GreetRequest, GreetReply> Greet =
            new CustomCommand<GreetRequest, GreetReply>(GreetOpcode, new GreetRequestCodec(), new GreetReplyCodec());
    }

    public sealed class RecordingLog : INetLog
    {
        public List<string> Warnings { get; } = new List<string>();

        public void Info(string message)
        {
        }

        public void Warn(string message) => Warnings.Add(message);

        public void Error(string message, Exception exception = null) => Warnings.Add(message);
    }

    /// <summary>
    /// A fake game server behind a fake transport. Every message crosses the package's real
    /// protobuf codec in both directions (encode, bytes on the "wire", decode), so the typed
    /// layer is exercised against the same bytes a real session would carry.
    /// </summary>
    public sealed class FakeGameServer
    {
        private readonly ProtobufWireCodec _wire = new ProtobufWireCodec();
        private uint _seq;

        /// <summary>The answer to a command: ok, error code, payload.</summary>
        public delegate (bool Ok, string Error, byte[] Payload) CommandHandler(uint opcode, byte[] payload);

        /// <summary>Answers every command. The default greets, as the sample server would.</summary>
        public CommandHandler Handler { get; set; } = Greeter;

        /// <summary>The last request exactly as the server decoded it off the wire.</summary>
        public CommandRequest LastRequest { get; private set; }

        /// <summary>Client sends a request, the server answers, the client decodes the result.</summary>
        public CommandResult Exchange(uint opcode, byte[] payload)
        {
            var request = new CommandRequest { Seq = ++_seq, Opcode = opcode, Payload = payload };
            byte[] requestOnWire = _wire.EncodeBody(MsgType.Command, request);

            WireFrame requestFrame = _wire.DecodeBody(requestOnWire);
            Assert.AreEqual(MsgType.Command, requestFrame.Type);
            LastRequest = (CommandRequest)requestFrame.Payload;

            var answer = Handler(LastRequest.Opcode, LastRequest.Payload);
            var result = new CommandResult
            {
                Seq = LastRequest.Seq,
                Ok = answer.Ok,
                Error = answer.Error ?? string.Empty,
                Payload = answer.Payload ?? Array.Empty<byte>(),
            };

            // The client codec only encodes what a client sends, so the server side builds its own
            // bytes: the generated protobuf message inside an Envelope, as the real server does.
            byte[] resultOnWire = ServerFrame(
                MsgType.CommandResult,
                new Pb.CommandResult
                {
                    Seq = result.Seq,
                    Ok = result.Ok,
                    Error = result.Error,
                    Payload = ByteString.CopyFrom(result.Payload),
                });
            WireFrame resultFrame = _wire.DecodeBody(resultOnWire);
            Assert.AreEqual(MsgType.CommandResult, resultFrame.Type);
            return (CommandResult)resultFrame.Payload;
        }

        /// <summary>The server pushes; the client decodes the frame it would raise as ServerPushReceived.</summary>
        public ServerPush Push(uint opcode, byte[] payload)
        {
            byte[] onWire = ServerFrame(
                MsgType.ServerPush,
                new Pb.ServerPush { Opcode = opcode, Payload = ByteString.CopyFrom(payload ?? Array.Empty<byte>()) });
            WireFrame frame = _wire.DecodeBody(onWire);
            Assert.AreEqual(MsgType.ServerPush, frame.Type);
            return (ServerPush)frame.Payload;
        }

        /// <summary>The client side of a typed send, in the order the UniTask extension runs it.</summary>
        public CommandOutcome<TRes> Send<TReq, TRes>(CustomCommand<TReq, TRes> command, TReq request)
        {
            byte[] payload = TypedCommandCore.EncodeRequest(command, request);
            CommandResult result = Exchange(command.Opcode, payload);
            return TypedCommandCore.Map(result, command.ResponseCodec);
        }

        private static byte[] ServerFrame(MsgType type, IMessage message) =>
            new Pb.Envelope { Type = (uint)type, Payload = message.ToByteString() }.ToByteArray();

        private static (bool Ok, string Error, byte[] Payload) Greeter(uint opcode, byte[] payload)
        {
            if (opcode != SampleCommands.GreetOpcode)
            {
                return (false, "unknown_opcode", null);
            }

            if (!new GreetRequestCodec().TryDecode(payload, out GreetRequest request))
            {
                return (false, "invalid_payload", null);
            }

            var greetings = new string[request.Times];
            for (int i = 0; i < greetings.Length; i++)
            {
                greetings[i] = "Hello, " + request.Name + "!";
            }

            return (true, string.Empty, new GreetReplyCodec().Encode(new GreetReply(string.Join(" ", greetings))));
        }
    }
}
