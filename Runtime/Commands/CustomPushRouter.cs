using System;
using System.Collections.Generic;
using Cuvara.Netcode.Diagnostics;
using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// Routes customer <see cref="ServerPush"/> messages (opcodes 2000-2999, ADR-36) to typed
    /// handlers by opcode.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Attach it to a client with <c>TypedCommandsExtensions.AttachPushes</c>, or feed it
    /// from any <c>ServerPushReceived</c> handler by calling <see cref="Dispatch(ServerPush)"/>.
    /// </para>
    /// <para>
    /// <b>Main thread only.</b> Subscribing, disposing a subscription and dispatching are not
    /// thread-safe; the client raises <c>ServerPushReceived</c> on the Unity main thread and
    /// handlers run there. A handler may subscribe or dispose while it runs: the handler list is
    /// copy-on-write, so the dispatch in progress is unaffected.
    /// </para>
    /// <para>
    /// One opcode has one payload type and one codec: the payload is decoded once per push and the
    /// value handed to every handler. A push costs no allocation beyond the codec's own decode.
    /// </para>
    /// </remarks>
    public sealed class CustomPushRouter
    {
        private readonly INetLog _log;
        private readonly Dictionary<uint, Slot> _slots = new Dictionary<uint, Slot>();

        /// <param name="log">Where a throwing handler or codec is reported; handlers never propagate.</param>
        public CustomPushRouter(INetLog log)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>
        /// How many pushes were dropped because a subscribed opcode's codec refused (or threw on)
        /// the payload.
        /// </summary>
        public long DecodeFailures { get; private set; }

        /// <summary>
        /// Subscribes <paramref name="handler"/> to pushes carrying <paramref name="opcode"/>.
        /// Dispose the result to unsubscribe.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="opcode"/> is outside the customer push range
        /// (<see cref="CustomCommandRange.FirstCustomerPush"/> to
        /// <see cref="CustomCommandRange.LastCustomerPush"/>).
        /// </exception>
        /// <exception cref="ArgumentNullException"><paramref name="codec"/> or <paramref name="handler"/> is null.</exception>
        /// <exception cref="InvalidOperationException">
        /// The opcode already has subscribers with a different payload type or a different codec.
        /// </exception>
        public IDisposable Subscribe<T>(uint opcode, ICustomPayloadCodec<T> codec, Action<T> handler)
        {
            if (!CustomCommandRange.IsCustomerPush(opcode))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(opcode),
                    opcode,
                    $"customer push opcodes are {CustomCommandRange.FirstCustomerPush}-"
                    + $"{CustomCommandRange.LastCustomerPush} (ADR-36)");
            }

            if (codec == null) throw new ArgumentNullException(nameof(codec));
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            Slot<T> slot;
            if (_slots.TryGetValue(opcode, out var existing))
            {
                slot = existing as Slot<T>;
                if (slot == null || !Equals(slot.Codec, codec))
                {
                    throw new InvalidOperationException(
                        $"push opcode {opcode} already has subscribers with a different payload type or codec");
                }
            }
            else
            {
                slot = new Slot<T>(opcode, codec);
                _slots.Add(opcode, slot);
            }

            slot.Add(handler);
            return new Subscription<T>(this, slot, handler);
        }

        /// <summary>
        /// Routes <paramref name="push"/> to the handlers subscribed to its opcode.
        /// </summary>
        /// <returns>
        /// True when the opcode has subscribers (the push was routed; a payload the codec refused
        /// is counted in <see cref="DecodeFailures"/> and no handler runs). False for an opcode
        /// outside the customer push range or without subscribers; such a push is ignored.
        /// </returns>
        public bool Dispatch(ServerPush push)
        {
            if (push == null) throw new ArgumentNullException(nameof(push));

            return Dispatch(push.Opcode, push.Payload ?? Array.Empty<byte>());
        }

        /// <inheritdoc cref="Dispatch(ServerPush)"/>
        public bool Dispatch(uint opcode, ReadOnlySpan<byte> payload)
        {
            if (!CustomCommandRange.IsCustomerPush(opcode)) return false;
            if (!_slots.TryGetValue(opcode, out var slot)) return false;

            if (!slot.Invoke(payload, _log))
            {
                DecodeFailures++;
            }

            return true;
        }

        private void Remove(Slot slot)
        {
            if (slot.IsEmpty)
            {
                _slots.Remove(slot.Opcode);
            }
        }

        private abstract class Slot
        {
            protected Slot(uint opcode)
            {
                Opcode = opcode;
            }

            public uint Opcode { get; }

            public abstract bool IsEmpty { get; }

            /// <summary>Decodes once and runs the handlers. False when the payload was refused.</summary>
            public abstract bool Invoke(ReadOnlySpan<byte> payload, INetLog log);
        }

        private sealed class Slot<T> : Slot
        {
            // Copy-on-write: Add and Remove build a new array, Invoke only reads one snapshot.
            private Action<T>[] _handlers = Array.Empty<Action<T>>();

            public Slot(uint opcode, ICustomPayloadCodec<T> codec)
                : base(opcode)
            {
                Codec = codec;
            }

            public ICustomPayloadCodec<T> Codec { get; }

            public override bool IsEmpty => _handlers.Length == 0;

            public void Add(Action<T> handler)
            {
                var next = new Action<T>[_handlers.Length + 1];
                Array.Copy(_handlers, next, _handlers.Length);
                next[_handlers.Length] = handler;
                _handlers = next;
            }

            public void Remove(Action<T> handler)
            {
                int index = Array.IndexOf(_handlers, handler);
                if (index < 0) return;

                var next = new Action<T>[_handlers.Length - 1];
                Array.Copy(_handlers, 0, next, 0, index);
                Array.Copy(_handlers, index + 1, next, index, next.Length - index);
                _handlers = next;
            }

            public override bool Invoke(ReadOnlySpan<byte> payload, INetLog log)
            {
                var handlers = _handlers;

                T value;
                try
                {
                    if (!Codec.TryDecode(payload, out value))
                    {
                        log.Warn($"customer push {Opcode}: payload refused by its codec ({payload.Length} bytes), dropped");
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    log.Warn($"customer push {Opcode}: codec threw ({ex.GetType().FullName}): {ex}");
                    return false;
                }

                for (int i = 0; i < handlers.Length; i++)
                {
                    try
                    {
                        handlers[i](value);
                    }
                    catch (Exception ex)
                    {
                        // User code. One bad handler must not starve the others or unwind into the
                        // client's receive path.
                        log.Warn($"customer push {Opcode} subscriber failed ({ex.GetType().FullName}): {ex}");
                    }
                }

                return true;
            }
        }

        private sealed class Subscription<T> : IDisposable
        {
            private CustomPushRouter _router;
            private Slot<T> _slot;
            private Action<T> _handler;

            public Subscription(CustomPushRouter router, Slot<T> slot, Action<T> handler)
            {
                _router = router;
                _slot = slot;
                _handler = handler;
            }

            public void Dispose()
            {
                var slot = _slot;
                if (slot == null) return;

                var router = _router;
                var handler = _handler;
                _router = null;
                _slot = null;
                _handler = null;

                slot.Remove(handler);
                router.Remove(slot);
            }
        }
    }
}
