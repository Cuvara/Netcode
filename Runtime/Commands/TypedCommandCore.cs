using System;
using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// The pure, synchronous half of the typed command API: payload encoding and
    /// <see cref="CommandResult"/> mapping. The send itself (UniTask-bound) is in
    /// <see cref="TypedCommandsExtensions"/>; keeping this half free of UniTask is what lets the
    /// headless test project run it.
    /// </summary>
    public static class TypedCommandCore
    {
        /// <summary>Encodes <paramref name="request"/> with the command's request codec. Never null.</summary>
        public static byte[] EncodeRequest<TReq, TRes>(CustomCommand<TReq, TRes> command, TReq request)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));

            return command.RequestCodec.Encode(request) ?? Array.Empty<byte>();
        }

        /// <summary>
        /// Maps the server's (or the channel's) <paramref name="result"/> to a typed outcome.
        /// </summary>
        /// <remarks>
        /// Ok decodes the payload with <paramref name="responseCodec"/>; a refused payload (or a
        /// codec that throws) becomes <see cref="CustomCommandErrors.DecodeFailed"/>. Not Ok passes
        /// <see cref="CommandResult.Error"/> through unchanged. <see cref="CommandResult.Seq"/> is
        /// always preserved.
        /// </remarks>
        public static CommandOutcome<TRes> Map<TRes>(CommandResult result, ICustomPayloadCodec<TRes> responseCodec)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (responseCodec == null) throw new ArgumentNullException(nameof(responseCodec));

            if (!result.Ok)
            {
                return CommandOutcome<TRes>.Failure(result.Error, result.Seq);
            }

            bool decoded;
            TRes value;
            try
            {
                decoded = responseCodec.TryDecode(result.Payload ?? Array.Empty<byte>(), out value);
            }
            catch (Exception)
            {
                // A codec is customer code handed network bytes. Treat a throw as a refusal so a
                // bad payload is one failure path, not an exception out of an awaited command.
                decoded = false;
                value = default;
            }

            return decoded
                ? CommandOutcome<TRes>.Success(value, result.Seq)
                : CommandOutcome<TRes>.Failure(CustomCommandErrors.DecodeFailed, result.Seq);
        }
    }
}
