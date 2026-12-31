using System;
using System.Collections.Generic;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;

namespace Cuvara.Netcode.GameObjects.Entities
{
    /// <summary>
    /// Routes the game events of each snapshot to the <see cref="NetworkEntity"/> they name, by
    /// server entity id. Events are queued when the snapshot arrives and delivered on
    /// <see cref="Flush"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why two steps.</b> A snapshot can spawn an entity and hit it in the same tick. The
    /// binder creates the view on its next tick, after the snapshot callback has already run, so a
    /// delivery inside the callback would find no entity and the damage number would be lost.
    /// Flush runs after the binder's tick of the frame, when the entity exists.
    /// </para>
    /// <para>
    /// <b>Exactly once per party.</b> An event reaches its target once and its source once, never
    /// twice. A queued event remembers which parties it already reached. If a party is still
    /// missing it waits for up to <c>retryFlushes</c> more flushes, then it is dropped and counted
    /// in <see cref="DroppedCount"/>: a hit on an entity this client never showed is not worth a
    /// permanent queue entry.
    /// </para>
    /// <para>
    /// Events of type <see cref="GameEventType.Unspecified"/> are ignored, as the wire contract
    /// requires, and so are events that name neither a target nor a source. The router keeps
    /// reusable lists, so a steady state with no spawn races allocates nothing per event.
    /// </para>
    /// </remarks>
    public sealed class GameEventRouter
    {
        private struct Pending
        {
            public ResolvedGameEvent Event;
            public bool TargetDone;
            public bool SourceDone;
            public int Waited;
        }

        private readonly NetworkEntityRegistry _registry;
        private readonly int _retryFlushes;
        private readonly List<Pending> _pending = new List<Pending>();

        private bool _flushing;
        private bool _clearRequested;

        /// <summary>Creates the router.</summary>
        /// <param name="registry">Where addressed entities are looked up by id; required.</param>
        /// <param name="retryFlushes">
        /// How many extra flushes an event waits for a missing party before it is dropped. Negative
        /// values count as 0, which drops an event whose party is missing at the first flush.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="registry"/> is null.</exception>
        public GameEventRouter(NetworkEntityRegistry registry, int retryFlushes = 1)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _retryFlushes = Math.Max(0, retryFlushes);
        }

        /// <summary>Events queued and not yet delivered or dropped.</summary>
        public int PendingCount => _pending.Count;

        /// <summary>Number of <see cref="NetworkEntity.NotifyGameEvent"/> calls made. One event can count twice: target and source.</summary>
        public int DeliveredCount { get; private set; }

        /// <summary>Events dropped because an addressed target or source never became present.</summary>
        public int DroppedCount { get; private set; }

        /// <summary>
        /// Queues every event of <paramref name="snapshot"/>. The events are structs and are copied,
        /// so the snapshot is not retained. The signature matches <c>Action&lt;ResolvedSnapshot&gt;</c>,
        /// so it subscribes to <c>NetworkClient.SnapshotReceived</c> directly.
        /// </summary>
        public void Enqueue(ResolvedSnapshot snapshot)
        {
            var events = snapshot.Events;
            if (events == null)
            {
                return;
            }

            for (int i = 0; i < events.Count; i++)
            {
                Enqueue(events[i]);
            }
        }

        /// <summary>
        /// Queues one event for the next <see cref="Flush"/>. An event enqueued while a flush runs
        /// waits for the next one. Ignored: type <see cref="GameEventType.Unspecified"/>, and an
        /// event with neither a target nor a source.
        /// </summary>
        public void Enqueue(ResolvedGameEvent gameEvent)
        {
            if (gameEvent.Type == GameEventType.Unspecified || (!gameEvent.HasTarget && !gameEvent.HasSource))
            {
                return;
            }

            _pending.Add(new Pending { Event = gameEvent });
        }

        /// <summary>
        /// Delivers every queued event whose parties are present. Call it once per frame, after the
        /// binder's tick. An event with a party still missing stays queued until its retry budget is
        /// used up. A re-entrant call returns 0.
        /// </summary>
        /// <returns>Deliveries made by this call.</returns>
        public int Flush()
        {
            if (_flushing)
            {
                return 0;
            }

            _flushing = true;
            int delivered = 0;
            try
            {
                // Events enqueued by a handler append past this count and wait for the next flush.
                int count = _pending.Count;
                for (int i = 0; i < count && !_clearRequested; i++)
                {
                    var item = _pending[i];
                    delivered += Deliver(ref item);
                    item.Waited++;
                    _pending[i] = item;
                }

                if (_clearRequested)
                {
                    _pending.Clear();
                }
                else
                {
                    Compact(count);
                }
            }
            finally
            {
                _clearRequested = false;
                _flushing = false;
            }

            DeliveredCount += delivered;
            return delivered;
        }

        /// <summary>
        /// Drops every queued event, for a session reset: an event of the old world must not be
        /// delivered to an entity of the new one. The counters keep their values.
        /// </summary>
        public void Clear()
        {
            if (_flushing)
            {
                // A handler cleared the router mid-flush; Flush owns the list until it ends.
                _clearRequested = true;
                return;
            }

            _pending.Clear();
        }

        private int Deliver(ref Pending item)
        {
            var gameEvent = item.Event;
            int delivered = 0;

            if (gameEvent.HasTarget && !item.TargetDone && _registry.TryGet(gameEvent.TargetId, out var target))
            {
                item.TargetDone = true;
                delivered++;
                target.NotifyGameEvent(gameEvent, GameEventRole.Target);
            }

            if (IsSourceAddressed(gameEvent) && !item.SourceDone && _registry.TryGet(gameEvent.SourceId, out var source))
            {
                item.SourceDone = true;
                delivered++;
                source.NotifyGameEvent(gameEvent, GameEventRole.Source);
            }

            return delivered;
        }

        // An entity that hits itself is the target only: it must not get the same event twice.
        private static bool IsSourceAddressed(in ResolvedGameEvent gameEvent) =>
            gameEvent.HasSource && !(gameEvent.HasTarget && string.Equals(gameEvent.SourceId, gameEvent.TargetId, StringComparison.Ordinal));

        // Removes finished and expired items among the first `processed` ones. Items appended
        // during the flush sit after them and are kept as they are.
        private void Compact(int processed)
        {
            int write = 0;
            for (int read = 0; read < _pending.Count; read++)
            {
                var item = _pending[read];
                if (read < processed)
                {
                    bool complete = (!item.Event.HasTarget || item.TargetDone)
                                    && (!IsSourceAddressed(item.Event) || item.SourceDone);
                    if (complete)
                    {
                        continue;
                    }

                    // Waited counts flushes that already failed to find a party.
                    if (item.Waited > _retryFlushes)
                    {
                        DroppedCount++;
                        continue;
                    }
                }

                _pending[write++] = item;
            }

            _pending.RemoveRange(write, _pending.Count - write);
        }
    }
}
