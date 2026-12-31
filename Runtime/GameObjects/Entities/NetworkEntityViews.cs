using System;
using System.Collections.Generic;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.View;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities
{
    /// <summary>
    /// The GameObject entity view: acquires one pooled view per server entity, binds its
    /// <see cref="NetworkEntity"/>, and forwards the binder's state and pose calls to it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is the complete view.</b> Give it straight to the binder:
    /// <c>new WorldViewBinder(new NetworkEntityViews(pool, registry, goSink), predictor)</c>. Do not
    /// wrap it in <see cref="Cuvara.Netcode.Presentation.TransformSinkView"/>. That wrapper forwards
    /// only the planar <see cref="IEntityView.SetState"/> to its inner view and keeps the call with
    /// the height for the sink, so an inner view never sees the height and its state events would
    /// not carry it.
    /// </para>
    /// <para>
    /// <b>Transform writes.</b> The <see cref="GameObjectTransformSink"/> is still the one write path
    /// of a networked transform (decision record 0001, rule 3); this view is the one caller. On
    /// spawn it registers the view's transform with the sink. The call with the height writes the
    /// position, then notifies the entity. The pose call writes the facing, then notifies the
    /// entity. On despawn it unregisters the transform. With a null sink no transform is written
    /// and the entities only receive their notifications.
    /// </para>
    /// <para>
    /// <b>Two state calls.</b> <see cref="WorldViewBinder"/> calls
    /// <see cref="IEntityView.SetState"/> and then <see cref="IEntityStateView.SetState"/> with the
    /// same values. The second carries the full state, including the height, so it is the one that
    /// writes the position and notifies the entity; the first is ignored, or every state change
    /// would be raised twice.
    /// </para>
    /// <para>
    /// <b>Identity.</b> Live views are keyed by server entity id. The pool reuses a GameObject for
    /// a different entity, so an object reference never identifies an entity across a despawn.
    /// </para>
    /// </remarks>
    public sealed class NetworkEntityViews : IEntityView, IEntityStateView, IEntityPoseView, IDisposable
    {
        private readonly GameObjectViewPool _pool;
        private readonly GameObjectTransformSink _transformSink;
        private readonly Transform _parent;
        private readonly Dictionary<string, Live> _live = new Dictionary<string, Live>(StringComparer.Ordinal);
        private readonly List<string> _scratch = new List<string>();

        private bool _disposed;

        private readonly struct Live
        {
            public readonly GameObject Instance;
            public readonly NetworkEntity Entity;

            public Live(GameObject instance, NetworkEntity entity)
            {
                Instance = instance;
                Entity = entity;
            }
        }

        /// <summary>Creates the view.</summary>
        /// <param name="pool">Where view GameObjects come from and return to; required.</param>
        /// <param name="registry">Receives every spawned entity by id; a new one when null.</param>
        /// <param name="transformSink">
        /// When set, each spawned transform is registered under its entity id, and this view writes
        /// position and facing through it. Null means no transform is written.
        /// </param>
        /// <param name="parent">Parent for acquired views, or null for the scene root.</param>
        /// <exception cref="ArgumentNullException"><paramref name="pool"/> is null.</exception>
        public NetworkEntityViews(
            GameObjectViewPool pool,
            NetworkEntityRegistry registry = null,
            GameObjectTransformSink transformSink = null,
            Transform parent = null)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            Registry = registry ?? new NetworkEntityRegistry();
            _transformSink = transformSink;
            _parent = parent;
        }

        /// <summary>The registry every spawned entity is added to; pass it to a <see cref="GameEventRouter"/>.</summary>
        public NetworkEntityRegistry Registry { get; }

        /// <summary>
        /// Spawns that produced no view: the type was empty, or the pool returned null (no prefab
        /// for the type, or its admission budget was full). Counted instead of logged, so a content
        /// gap stays visible without a log line per entity.
        /// </summary>
        public int UnresolvedSpawns { get; private set; }

        /// <summary>
        /// Acquires a view for <paramref name="id"/> and binds its <see cref="NetworkEntity"/>. A
        /// spawn for an id that is already live despawns the old view first, so one id never owns
        /// two views.
        /// </summary>
        public void Spawn(string id, bool isLocal, string type)
        {
            if (_disposed || string.IsNullOrEmpty(id))
            {
                return;
            }

            if (_live.ContainsKey(id))
            {
                Despawn(id);
            }

            if (string.IsNullOrEmpty(type))
            {
                UnresolvedSpawns++;
                return;
            }

            var instance = _pool.Acquire(ViewPrefabKey.ForType(type), Vector3.zero, Quaternion.identity, _parent);
            if (instance == null)
            {
                UnresolvedSpawns++;
                return;
            }

            // A prefab without the component still works: the pool made this instance once and
            // keeps it, so the component added here is there for every later reuse as well.
            if (!instance.TryGetComponent(out NetworkEntity entity))
            {
                entity = instance.AddComponent<NetworkEntity>();
            }

            _live[id] = new Live(instance, entity);
            entity.NotifySpawned(id, isLocal, type);
            Registry.Register(entity);
            _transformSink?.Register(id, instance.transform);
        }

        /// <summary>
        /// Despawns <paramref name="id"/>. The order is: remove the id from the registry, unregister
        /// the transform from the sink, raise <see cref="NetworkEntity.Despawned"/>, then return the
        /// view to the pool. An unknown id is ignored: a late despawn is not an error.
        /// </summary>
        public void Despawn(string id)
        {
            if (string.IsNullOrEmpty(id) || !_live.TryGetValue(id, out var live))
            {
                return;
            }

            _live.Remove(id);

            // The entity is gone from the registry before its Despawned handlers run, so a handler
            // cannot be handed a game event for an entity that is already leaving.
            Registry.Unregister(id);
            _transformSink?.Unregister(id);

            // Unity null: the object may have been destroyed without a despawn.
            if (live.Entity != null)
            {
                live.Entity.NotifyDespawned();
            }

            _pool.Release(live.Instance);
        }

        /// <summary>
        /// Ignored. The binder follows this call with <see cref="IEntityStateView.SetState"/>, the
        /// same values with the height added; notifying here as well would raise the state twice.
        /// </summary>
        void IEntityView.SetState(string id, float x, float y, int hp, int maxHp)
        {
        }

        /// <summary>
        /// Writes the position, with height, to the transform sink, then notifies the entity:
        /// <see cref="NetworkEntity.StateChanged"/> follows. The transform is already at the new
        /// position when a handler runs.
        /// </summary>
        public void SetState(string id, float x, float y, float z, int hp, int maxHp)
        {
            if (id != null && _live.TryGetValue(id, out var live))
            {
                _transformSink?.SetPosition(id, x, y, z);
                if (live.Entity != null)
                {
                    live.Entity.NotifyState(x, y, z, hp, maxHp);
                }
            }
        }

        /// <summary>
        /// Writes the facing to the transform sink (a zero facing is "not sent" and writes nothing),
        /// then notifies the entity: <see cref="NetworkEntity.PoseChanged"/> follows.
        /// </summary>
        public void SetPose(string id, uint facingBrad, EntityAction action, uint actionSeq)
        {
            if (id != null && _live.TryGetValue(id, out var live))
            {
                _transformSink?.SetFacing(id, facingBrad);
                if (live.Entity != null)
                {
                    live.Entity.NotifyPose(facingBrad, action, actionSeq);
                }
            }
        }

        /// <summary>Despawns every live entity, for a session reset or a scene teardown.</summary>
        public void Clear()
        {
            _scratch.Clear();
            foreach (var pair in _live)
            {
                _scratch.Add(pair.Key);
            }

            for (int i = 0; i < _scratch.Count; i++)
            {
                Despawn(_scratch[i]);
            }

            _scratch.Clear();
        }

        /// <summary>Despawns every live entity. Later spawns are ignored.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            Clear();
            _disposed = true;
        }
    }
}
