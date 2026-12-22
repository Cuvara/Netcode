using System;

namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// Immutable description of one customer command: its opcode and the codecs for its request
    /// and response payloads. Build it once (a static readonly field) and reuse it for every
    /// send.
    /// </summary>
    /// <typeparam name="TReq">The request payload type.</typeparam>
    /// <typeparam name="TRes">The response payload type.</typeparam>
    public sealed class CustomCommand<TReq, TRes>
    {
        /// <summary>
        /// Creates the descriptor.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="opcode"/> is outside the customer request range
        /// (<see cref="CustomCommandRange.FirstCustomerRequest"/> to
        /// <see cref="CustomCommandRange.LastCustomerRequest"/>, ADR-36).
        /// </exception>
        /// <exception cref="ArgumentNullException">A codec is null.</exception>
        public CustomCommand(
            uint opcode, ICustomPayloadCodec<TReq> requestCodec, ICustomPayloadCodec<TRes> responseCodec)
        {
            if (!CustomCommandRange.IsCustomerRequest(opcode))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(opcode),
                    opcode,
                    $"customer request opcodes are {CustomCommandRange.FirstCustomerRequest}-"
                    + $"{CustomCommandRange.LastCustomerRequest} (ADR-36)");
            }

            Opcode = opcode;
            RequestCodec = requestCodec ?? throw new ArgumentNullException(nameof(requestCodec));
            ResponseCodec = responseCodec ?? throw new ArgumentNullException(nameof(responseCodec));
        }

        /// <summary>The request opcode, in the customer request range.</summary>
        public uint Opcode { get; }

        /// <summary>Encodes the request payload.</summary>
        public ICustomPayloadCodec<TReq> RequestCodec { get; }

        /// <summary>Decodes the response payload.</summary>
        public ICustomPayloadCodec<TRes> ResponseCodec { get; }
    }
}
