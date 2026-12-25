using System;
using System.Collections.Generic;
using Cuvara.Netcode.GameObjects;
using Cuvara.Netcode.GameObjects.Entities;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Presentation.Overlay;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// The one view the binder drives. It forwards every call to the package's
    /// <see cref="NetworkEntityViews"/> (pooled prefab per entity type, transform writes through
    /// <see cref="GameObjectTransformSink"/>) and to the <see cref="OverlayAnchorProvider"/> (where
    /// each name plate goes), and adds the sample's per-entity extras: a pooled name plate and a
    /// subscription to the entity's game events.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why a fan-out view.</b> The binder takes one <see cref="IEntityView"/>. The entity views
    /// own the GameObjects; the overlay provider only needs to see the same spawns, health and
    /// positions. The provider reads health from the planar <see cref="IEntityView.SetState"/> and
    /// position from <see cref="OverlayAnchorProvider.SetPosition"/>, so both are called here.
    /// </para>
    /// <para>
    /// <b>Projectiles leave the transform sink.</b> The sink writes an interpolated position, which
    /// draws a fast projectile an interpolation delay behind its real path. For the
    /// <c>"projectile"</c> type this view unregisters the id from the sink right after the spawn,
    /// and <see cref="GameObjectStarterClient"/> moves the view each frame with
    /// <c>ExtrapolatedProjectileView.Apply</c> from the replicated position and velocity instead.
    /// </para>
    /// <para>
    /// Everything is keyed by the server entity id string, never by a Unity object.
    /// </para>
    /// </remarks>
    public sealed class StarterWorldView : IEntityView, IEntityStateView, IEntityPoseView
    {
        /// <summary>The entity type the codec resolves for a projectile.</summary>
        public const string ProjectileType = "projectile";

        private struct Extras
        {
            public NetworkEntity Entity;
            public GameObject Nameplate;
            public bool IsProjectile;
        }

        private readonly NetworkEntityViews _entities;
        private readonly OverlayAnchorProvider _overlay;
        private readonly GameObjectTransformSink _sink;
        private readonly GameObjectViewPool _pool;
        private readonly ViewPrefabKey _nameplateKey;
        private readonly Action<NetworkEntity, ResolvedGameEvent, GameEventRole> _onGameEvent;
        private readonly Dictionary<string, Extras> _extras = new Dictionary<string, Extras>(StringComparer.Ordinal);
        private readonly List<string> _projectiles = new List<string>();

        /// <param name="entities">The package's entity views; required.</param>
        /// <param name="overlay">The overlay provider of the scene's <c>OverlayAnchorDriver</c>; required.</param>
        /// <param name="sink">The sink <paramref name="entities"/> writes through; required.</param>
        /// <param name="pool">The pool the name plates come from; required.</param>
        /// <param name="nameplateKey">Prefab key of the name plate.</param>
        /// <param name="onGameEvent">Called for every game event a spawned entity receives; may be null.</param>
        public StarterWorldView(
            NetworkEntityViews entities,
            OverlayAnchorProvider overlay,
            GameObjectTransformSink sink,
            GameObjectViewPool pool,
            ViewPrefabKey nameplateKey,
            Action<NetworkEntity, ResolvedGameEvent, GameEventRole> onGameEvent)
        {
            _entities = entities ?? throw new ArgumentNullException(nameof(entities));
            _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _nameplateKey = nameplateKey;
            _onGameEvent = onGameEvent;
        }

        /// <summary>Ids of the live authoritative projectiles, which the client extrapolates.</summary>
        public IReadOnlyList<string> ProjectileIds => _projectiles;

        /// <summary>Entities with a live view.</summary>
        public int Count => _extras.Count;

        /// <inheritdoc />
        public void Spawn(string id, bool isLocal, string type)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }

            if (_extras.ContainsKey(id))
            {
                Despawn(id);
            }

            _entities.Spawn(id, isLocal, type);
            _overlay.Spawn(id, isLocal, type);

            var extras = new Extras { IsProjectile = string.Equals(type, ProjectileType, StringComparison.Ordinal) };

            if (_entities.Registry.TryGet(id, out var entity) && entity != null)
            {
                extras.Entity = entity;
                if (_onGameEvent != null)
                {
                    entity.GameEventReceived += _onGameEvent;
                }
            }

            if (extras.IsProjectile)
            {
                // The client moves this view itself, from position and velocity.
                _sink.Unregister(id);
                _projectiles.Add(id);
            }
            else if (_nameplateKey.IsValid)
            {
                var plate = _pool.Acquire(_nameplateKey, Vector3.zero, Quaternion.identity);
                if (plate != null && plate.TryGetComponent(out StarterNameplate nameplate))
                {
                    nameplate.Bind(_overlay, id, isLocal ? "You" : Label(type, id));
                }

                extras.Nameplate = plate;
            }

            _extras[id] = extras;
        }

        /// <inheritdoc />
        public void Despawn(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }

            if (_extras.TryGetValue(id, out var extras))
            {
                _extras.Remove(id);

                // Unity null: the view may have been destroyed without a despawn.
                if (extras.Entity != null && _onGameEvent != null)
                {
                    extras.Entity.GameEventReceived -= _onGameEvent;
                }

                if (extras.Nameplate != null)
                {
                    _pool.Release(extras.Nameplate);
                }

                if (extras.IsProjectile)
                {
                    _projectiles.Remove(id);
                }
            }

            _overlay.Despawn(id);
            _entities.Despawn(id);
        }

        /// <inheritdoc />
        void IEntityView.SetState(string id, float x, float y, int hp, int maxHp) =>
            ((IEntityView)_overlay).SetState(id, x, y, hp, maxHp);

        /// <inheritdoc />
        void IEntityStateView.SetState(string id, float x, float y, float z, int hp, int maxHp)
        {
            _entities.SetState(id, x, y, z, hp, maxHp);
            _overlay.SetPosition(id, x, y, z);
        }

        /// <inheritdoc />
        public void SetPose(string id, uint facingBrad, EntityAction action, uint actionSeq) =>
            _entities.SetPose(id, facingBrad, action, actionSeq);

        private static string Label(string type, string id)
        {
            // Short, stable and readable: the type plus the last four characters of the id.
            var tail = id.Length > 4 ? id.Substring(id.Length - 4) : id;
            return string.IsNullOrEmpty(type) ? tail : type + " " + tail;
        }
    }
}
