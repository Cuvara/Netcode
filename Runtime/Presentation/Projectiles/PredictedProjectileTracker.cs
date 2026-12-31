using System;
using System.Collections.Generic;

namespace Cuvara.Netcode.Presentation.Projectiles
{
    /// <summary>
    /// Turns each frame's set of held predicted projectiles into Begin / Update / End callbacks,
    /// and records why a prediction ended. Engine-free and independent of the prediction types:
    /// the caller reads its predictor and feeds spawn sequences in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Frame protocol: <see cref="BeginFrame"/>, then <see cref="Hold"/> once per held
    /// prediction and any <see cref="MarkHandedOver"/> / <see cref="MarkUnconfirmed"/>, then
    /// <see cref="EndFrame"/>. Every tracked sequence not held this frame ends at
    /// <see cref="EndFrame"/> with the reason marked for it, or
    /// <see cref="PredictedProjectileEndReason.Removed"/> when none was marked.
    /// </para>
    /// <para>
    /// A handover is usually reported on the frame the prediction left the held set, so the mark
    /// targets a sequence tracked from an earlier frame. A mark for a sequence the tracker does
    /// not track is ignored: that prediction never had a view. Holding a marked sequence again
    /// withdraws the mark. When both marks are set, the later one wins.
    /// </para>
    /// <para>
    /// Not thread-safe. Allocation-free once the number of tracked predictions has reached its
    /// peak: storage is reused and the index never shrinks.
    /// </para>
    /// </remarks>
    public sealed class PredictedProjectileTracker
    {
        private struct Entry
        {
            public uint SpawnSeq;
            public bool Held;
            public PredictedProjectileEndReason Reason;
            public string EntityId;
        }

        private readonly IPredictedProjectileSink _sink;
        private readonly Dictionary<uint, int> _index = new Dictionary<uint, int>();
        private Entry[] _entries = new Entry[16];
        private int _count;

        /// <param name="sink">Receives the callbacks. Required.</param>
        public PredictedProjectileTracker(IPredictedProjectileSink sink)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        /// <summary>Number of predictions currently tracked (began and not yet ended).</summary>
        public int Count => _count;

        /// <summary>True while <paramref name="spawnSeq"/> is tracked.</summary>
        public bool IsTracked(uint spawnSeq) => _index.ContainsKey(spawnSeq);

        /// <summary>Starts a frame: nothing is held until <see cref="Hold"/> says so.</summary>
        public void BeginFrame()
        {
            for (int i = 0; i < _count; i++) _entries[i].Held = false;
        }

        /// <summary>
        /// Reports a prediction as held this frame. Returns true when it is new (fires
        /// <see cref="IPredictedProjectileSink.OnBegin"/>), false when it was already tracked
        /// (fires <see cref="IPredictedProjectileSink.OnUpdate"/>).
        /// </summary>
        public bool Hold(uint spawnSeq)
        {
            if (_index.TryGetValue(spawnSeq, out int i))
            {
                ref Entry e = ref _entries[i];
                e.Held = true;
                e.Reason = PredictedProjectileEndReason.Removed;
                e.EntityId = null;
                _sink.OnUpdate(spawnSeq);
                return false;
            }

            if (_count == _entries.Length) Array.Resize(ref _entries, _count * 2);
            _entries[_count] = new Entry
            {
                SpawnSeq = spawnSeq,
                Held = true,
                Reason = PredictedProjectileEndReason.Removed,
                EntityId = null,
            };
            _index[spawnSeq] = _count;
            _count++;
            _sink.OnBegin(spawnSeq);
            return true;
        }

        /// <summary>
        /// Marks a tracked prediction as taken over by server entity <paramref name="entityId"/>.
        /// Returns false when the sequence is not tracked.
        /// </summary>
        public bool MarkHandedOver(uint spawnSeq, string entityId)
        {
            if (!_index.TryGetValue(spawnSeq, out int i)) return false;
            _entries[i].Reason = PredictedProjectileEndReason.HandedOver;
            _entries[i].EntityId = entityId;
            return true;
        }

        /// <summary>
        /// Marks a tracked prediction as never confirmed by the server. Returns false when the
        /// sequence is not tracked.
        /// </summary>
        public bool MarkUnconfirmed(uint spawnSeq)
        {
            if (!_index.TryGetValue(spawnSeq, out int i)) return false;
            _entries[i].Reason = PredictedProjectileEndReason.Unconfirmed;
            _entries[i].EntityId = null;
            return true;
        }

        /// <summary>
        /// Ends every tracked prediction that was not held this frame. Reentrancy-safe: see
        /// <see cref="Clear"/>.
        /// </summary>
        public void EndFrame()
        {
            // Backwards, so a swap-remove never moves an unvisited entry into a visited slot.
            // _count is re-read each step: a nested Clear / EndFrame from OnEnd may have shrunk it.
            for (int i = _count - 1; i >= 0; i--)
            {
                if (i >= _count) continue;
                if (_entries[i].Held) continue;
                EndAt(i, _entries[i].Reason, _entries[i].EntityId);
            }
        }

        /// <summary>
        /// Ends every tracked prediction with <see cref="PredictedProjectileEndReason.Reset"/>.
        /// </summary>
        /// <remarks>
        /// Reentrancy rule: <see cref="IPredictedProjectileSink.OnEnd"/> may call
        /// <see cref="Clear"/> or <see cref="EndFrame"/>. An entry is removed from the tracker
        /// before its <c>OnEnd</c> runs, and the loops re-check the live count each step, so a
        /// nested call ends the remaining entries and the outer call then skips them: every
        /// sequence ends exactly once and no slot is read after it was freed. Hold, Mark and
        /// BeginFrame from <c>OnEnd</c> are not supported.
        /// </remarks>
        public void Clear()
        {
            for (int i = _count - 1; i >= 0; i--)
            {
                if (i >= _count) continue;
                EndAt(i, PredictedProjectileEndReason.Reset, null);
            }
        }

        private void EndAt(int i, PredictedProjectileEndReason reason, string entityId)
        {
            uint seq = _entries[i].SpawnSeq;
            int last = _count - 1;
            if (i != last)
            {
                _entries[i] = _entries[last];
                _index[_entries[i].SpawnSeq] = i;
            }
            _entries[last] = default;
            _count = last;
            _index.Remove(seq);
            _sink.OnEnd(seq, reason, entityId);
        }
    }
}
