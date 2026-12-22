using System;

namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// Turns one customer payload type into the opaque bytes a command or push carries, and
    /// back. This package never looks inside a payload; the customer owns the format (a
    /// hand-written layout, protobuf, MessagePack, JSON) and must use the same one on the
    /// server.
    /// </summary>
    /// <typeparam name="T">The payload type.</typeparam>
    /// <remarks>
    /// Implementations should be stateless and thread-agnostic: one instance is shared by every
    /// call that uses it. <see cref="TryDecode"/> is handed bytes from the network, so it must
    /// reject malformed input by returning false rather than throwing; an exception is still
    /// caught and treated as a decode failure.
    /// </remarks>
    public interface ICustomPayloadCodec<T>
    {
        /// <summary>Encodes <paramref name="value"/>. Returning null is sent as an empty payload.</summary>
        byte[] Encode(T value);

        /// <summary>
        /// Decodes <paramref name="payload"/> (possibly empty). Returns false when the bytes are
        /// not a valid <typeparamref name="T"/>.
        /// </summary>
        bool TryDecode(ReadOnlySpan<byte> payload, out T value);
    }
}
