using System;
using System.Collections.Generic;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation.Projectiles;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Projectiles
{
    /// <summary>
    /// Draws the local player's own predicted projectiles (<see cref="ProjectilePredictor"/>,
    /// ADR-29 decision 2) from the button press until the server's projectile entity takes over,
    /// on pooled GameObject views.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One view per held prediction.</b> <see cref="Sync"/> runs once per frame. It positions
    /// one view per prediction the predictor still holds, from
    /// <see cref="PredictedProjectile.RenderPosition"/> (wire axes mapped by
    /// <see cref="ProjectileSpace"/>), scaled to <c>State.Radius * 2</c>. Views come from a
    /// <see cref="GameObjectViewPool"/>; after <see cref="Prewarm"/> a shot costs one
    /// <c>SetActive(true)</c> and no <c>Object.Instantiate</c>.
    /// </para>
    /// <para>
    /// <b>How a view ends.</b> The predictor raises <see cref="ProjectilePredictor.HandedOver"/>
    /// when the authoritative entity with the same <c>spawn_seq</c> arrived and
    /// <see cref="ProjectilePredictor.Unconfirmed"/> when none came within its timeout. This class
    /// records the reason and, on the next <see cref="Sync"/>, returns the view to the pool and
    /// raises <see cref="Ended"/>. A prediction that vanishes with no event (predictor reset)
    /// ends as <see cref="PredictedProjectileEndReason.Removed"/>. For HandedOver the event
    /// carries the entity id and the last drawn position, so a game can continue the visual on
    /// the entity's own view instead of letting it vanish.
    /// </para>
    /// <para>
    /// The pool may refuse a view (prefab not resolvable, admission budget full). The shot is then
    /// tracked without a view, counted in <see cref="RejectedCount"/>, and still ends with an
    /// event whose <see cref="PredictedProjectileEnd.HadView"/> is false. It does not retry.
    /// </para>
    /// <para>Main thread only. The class does not own the pool or the predictor.</para>
    /// </remarks>
    public sealed class PredictedProjectileViews : IPredictedProjectileSink, IDisposable
    {
        /// <summary>Smallest drawn diameter, so a tiny content radius stays visible.</summary>
        public const float MinDiameter = 0.1f;

        private struct LiveView
        {
            public Transform Transform;
            public Vector3 LastPosition;
        }

        private readonly GameObjectViewPool _pool;
        private readonly ViewPrefabKey _key;
        private readonly ProjectilePredictor _predictor;
        private readonly Transform _parent;
        private readonly PredictedProjectileTracker _tracker;
        private readonly List<PredictedProjectile> _scratch = new List<PredictedProjectile>();
        private readonly Dictionary<uint, LiveView> _live = new Dictionary<uint, LiveView>();
        private readonly Action<PredictedProjectile, string> _onHandedOver;
        private readonly Action<PredictedProjectile> _onUnconfirmed;

        // The prediction being reported by the tracker callback that is running. Sync sets it
        // before each Hold, so the callbacks read it without a lookup.
        private PredictedProjectile _current;
        private Action<PredictedProjectileEnd>[] _endedHandlers = Array.Empty<Action<PredictedProjectileEnd>>();
        private bool _raiseEnded = true;
        private bool _disposed;

        /// <param name="pool">Source of the views. Required; not owned.</param>
        /// <param name="key">Prefab key every projectile view is acquired with.</param>
        /// <param name="predictor">The predictor whose projectiles are drawn. Required; not owned.</param>
        /// <param name="parent">Parent of live views; null for the scene root.</param>
        /// <exception cref="ArgumentNullException"><paramref name="pool"/> or <paramref name="predictor"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="key"/> is not valid.</exception>
        public PredictedProjectileViews(
            GameObjectViewPool pool, ViewPrefabKey key, ProjectilePredictor predictor, Transform parent = null)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _predictor = predictor ?? throw new ArgumentNullException(nameof(predictor));
            if (!key.IsValid) throw new ArgumentException("Prefab key must be valid.", nameof(key));

            _key = key;
            _parent = parent;
            _tracker = new PredictedProjectileTracker(this);

            _onHandedOver = OnPredictorHandedOver;
            _onUnconfirmed = OnPredictorUnconfirmed;
            _predictor.HandedOver += _onHandedOver;
            _predictor.Unconfirmed += _onUnconfirmed;
        }

        /// <summary>
        /// Raised after a prediction's view went back to the pool. Each subscriber is called on its
        /// own: a handler that throws is logged and skipped, later subscribers still run, and the
        /// exception does not reach the frame loop that calls <see cref="Sync"/>.
        /// </summary>
        /// <remarks>
        /// A handler may call <see cref="Clear"/> or <see cref="Dispose"/>. The remaining views
        /// then end (Clear: with <see cref="PredictedProjectileEndReason.Reset"/>; Dispose: with no
        /// event) and the interrupted <see cref="Sync"/> returns normally. A handler added or
        /// removed while an end is being raised takes effect from the next end.
        /// </remarks>
        public event Action<PredictedProjectileEnd> Ended
        {
            add
            {
                if (value == null) return;

                var invocations = value.GetInvocationList();
                var next = new Action<PredictedProjectileEnd>[_endedHandlers.Length + invocations.Length];
                Array.Copy(_endedHandlers, next, _endedHandlers.Length);
                for (int i = 0; i < invocations.Length; i++)
                {
                    next[_endedHandlers.Length + i] = (Action<PredictedProjectileEnd>)invocations[i];
                }

                _endedHandlers = next;
            }
            remove
            {
                if (value == null) return;

                foreach (var invocation in value.GetInvocationList())
                {
                    int at = Array.LastIndexOf(_endedHandlers, (Action<PredictedProjectileEnd>)invocation);
                    if (at < 0) continue;

                    var next = new Action<PredictedProjectileEnd>[_endedHandlers.Length - 1];
                    Array.Copy(_endedHandlers, 0, next, 0, at);
                    Array.Copy(_endedHandlers, at + 1, next, at, next.Length - at);
                    _endedHandlers = next;
                }
            }
        }

        /// <summary>The prefab key views are acquired with.</summary>
        public ViewPrefabKey Key => _key;

        /// <summary>Views currently drawn.</summary>
        public int LiveCount => _live.Count;

        /// <summary>Shots the pool gave no view for. Each still ended with an event.</summary>
        public int RejectedCount { get; private set; }

        /// <summary>True after <see cref="Dispose"/>.</summary>
        public bool IsDisposed => _disposed;

        /// <summary>
        /// Tops the pool up to <paramref name="count"/> parked views for this key (capped by the
        /// pool's <c>MaxPoolSize</c>), so shots up to that many in flight make no
        /// <c>Object.Instantiate</c>.
        /// </summary>
        /// <returns>Views created; 0 when the pool already holds enough or the key does not resolve,
        /// or when this object is disposed.</returns>
        /// <exception cref="ObjectDisposedException">The pool is disposed while this object is not.
        /// Dispose this object before the pool.</exception>
        public int Prewarm(int count) => _disposed ? 0 : _pool.Prewarm(_key, count);

        /// <summary>The view drawing <paramref name="spawnSeq"/>; false when it has none.</summary>
        public bool TryGetView(uint spawnSeq, out GameObject view)
        {
            if (_live.TryGetValue(spawnSeq, out var live) && live.Transform != null)
            {
                view = live.Transform.gameObject;
                return true;
            }

            view = null;
            return false;
        }

        /// <summary>
        /// Positions one view per held prediction and ends the rest. Call once per frame, after the
        /// predictor advanced and snapshots were applied. A no-op after <see cref="Dispose"/>.
        /// </summary>
        /// <exception cref="ObjectDisposedException">The pool is disposed while this object is not
        /// and a new prediction needs a view. Dispose this object before the pool.</exception>
        public void Sync()
        {
            if (_disposed) return;

            _predictor.GetProjectiles(_scratch);
            _tracker.BeginFrame();
            for (int i = 0; i < _scratch.Count; i++)
            {
                _current = _scratch[i];
                _tracker.Hold(_current.SpawnSeq);
            }

            _current = default;
            _tracker.EndFrame();
        }

        /// <summary>
        /// Ends every view now with <see cref="PredictedProjectileEndReason.Reset"/> (session
        /// boundary), raising <see cref="Ended"/> for each. The object stays usable. Call it
        /// together with <see cref="ProjectilePredictor.Reset"/>: the predictor restarts
        /// <c>spawn_seq</c> at 1, so a new shot fired before the next <see cref="Sync"/> would
        /// otherwise be read as an update of the old view with the same sequence.
        /// </summary>
        public void Clear()
        {
            if (_disposed) return;
            _tracker.Clear();
        }

        /// <summary>
        /// Unsubscribes from the predictor and returns every live view to the pool without raising
        /// <see cref="Ended"/>: the owner is tearing down. Idempotent. The pool and predictor
        /// stay with their owner.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;

            _predictor.HandedOver -= _onHandedOver;
            _predictor.Unconfirmed -= _onUnconfirmed;

            _raiseEnded = false;
            _tracker.Clear();
            _live.Clear();
            _disposed = true;
        }

        void IPredictedProjectileSink.OnBegin(uint spawnSeq)
        {
            var position = ProjectileSpace.ToUnity(_current.RenderPosition);
            var go = _pool.Acquire(_key, position, Quaternion.identity, _parent);
            if (go == null)
            {
                RejectedCount++;
                return;
            }

            var live = new LiveView { Transform = go.transform, LastPosition = position };
            Place(ref live, in _current);
            _live[spawnSeq] = live;
        }

        void IPredictedProjectileSink.OnUpdate(uint spawnSeq)
        {
            if (!_live.TryGetValue(spawnSeq, out var live) || live.Transform == null) return;

            Place(ref live, in _current);
            _live[spawnSeq] = live;
        }

        void IPredictedProjectileSink.OnEnd(uint spawnSeq, PredictedProjectileEndReason reason, string entityId)
        {
            bool hadView = _live.TryGetValue(spawnSeq, out var live);
            if (hadView)
            {
                _live.Remove(spawnSeq);
                if (live.Transform != null) _pool.Release(live.Transform.gameObject);
            }

            if (!_raiseEnded) return;

            // The array is replaced, never edited, on add / remove, so this snapshot stays valid
            // while a handler subscribes or unsubscribes. Raising allocates nothing.
            var handlers = _endedHandlers;
            if (handlers.Length == 0) return;

            var end = new PredictedProjectileEnd(
                spawnSeq, reason, entityId, hadView ? live.LastPosition : default, hadView);
            for (int i = 0; i < handlers.Length; i++)
            {
                try
                {
                    handlers[i](end);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        private static void Place(ref LiveView live, in PredictedProjectile projectile)
        {
            var position = ProjectileSpace.ToUnity(projectile.RenderPosition);
            live.LastPosition = position;
            live.Transform.position = position;
            live.Transform.localScale = Vector3.one * Mathf.Max(MinDiameter, projectile.State.Radius * 2f);
        }

        private void OnPredictorHandedOver(PredictedProjectile projectile, string entityId) =>
            _tracker.MarkHandedOver(projectile.SpawnSeq, entityId);

        private void OnPredictorUnconfirmed(PredictedProjectile projectile) =>
            _tracker.MarkUnconfirmed(projectile.SpawnSeq);
    }
}
