using System;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Snapshot;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities
{
    /// <summary>
    /// The component a game script finds on a networked GameObject: it knows which server entity
    /// the object shows, holds the last state the server sent, and raises events when the entity
    /// spawns, changes, receives a game event or despawns.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why this exists.</b> The netcode talks to views by id and never to Unity objects. A
    /// game script needs the opposite direction: "I am on this prefab; tell me when I take
    /// damage". This component is that bridge. It holds no gameplay logic and drives no
    /// transform: <see cref="NetworkEntityViews"/> and <see cref="GameEventRouter"/> call the
    /// <c>Notify*</c> methods, and a script either subscribes to the events or derives from this
    /// class and overrides the <c>On*</c> hooks.
    /// </para>
    /// <para>
    /// <b>Pooling.</b> The view pool reuses the GameObject for a different entity after a
    /// despawn. The pool calls <see cref="IPooledViewReset.OnReturnedToPool"/>, which clears
    /// every field here without raising an event, so the next entity never sees the previous
    /// one's id, state or action counter.
    /// </para>
    /// <para>
    /// <b>Handlers.</b> A handler that throws is logged against this object and skipped. It does
    /// not stop the other subscribers and does not reach the caller, because the caller is the
    /// netcode's frame loop. Positions are not written here; the transform sink owns that.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public class NetworkEntity : MonoBehaviour, IPooledViewReset
    {
        private Signal _spawned;
        private Signal _stateChanged;
        private Signal _poseChanged;
        private Signal _despawned;
        private GameEventSignal _gameEventReceived;

        /// <summary>Server entity id; null while this object is not bound to an entity.</summary>
        public string Id { get; private set; }

        /// <summary>True between <see cref="NotifySpawned"/> and <see cref="NotifyDespawned"/>.</summary>
        public bool IsSpawned => Id != null;

        /// <summary>Whether this entity is the local player's.</summary>
        public bool IsLocal { get; private set; }

        /// <summary>The server's entity kind (<c>"player"</c>, <c>"mob"</c>, ...). Empty when not sent.</summary>
        public string EntityType { get; private set; }

        /// <summary>Last horizontal X in the server's frame.</summary>
        public float X { get; private set; }

        /// <summary>Last horizontal Y in the server's frame.</summary>
        public float Y { get; private set; }

        /// <summary>Last height of the feet in the server's frame (Z-up). 0 for a planar entity.</summary>
        public float Z { get; private set; }

        /// <summary>Last current health.</summary>
        public int Hp { get; private set; }

        /// <summary>Last maximum health.</summary>
        public int MaxHp { get; private set; }

        /// <summary>Last facing as biased 16-bit binary radians; 0 means "not sent yet".</summary>
        public uint FacingBrad { get; private set; }

        /// <summary>Last action the server reported; <see cref="EntityAction.Unspecified"/> until one arrives.</summary>
        public EntityAction Action { get; private set; }

        /// <summary>Last retrigger counter. It changes on every entry into an action; 0 means "not sent".</summary>
        public uint ActionSeq { get; private set; }

        /// <summary>Raised after the entity is bound to a server id.</summary>
        public event Action<NetworkEntity> Spawned
        {
            add => _spawned.Add(value);
            remove => _spawned.Remove(value);
        }

        /// <summary>Raised after new position and health values are stored.</summary>
        public event Action<NetworkEntity> StateChanged
        {
            add => _stateChanged.Add(value);
            remove => _stateChanged.Remove(value);
        }

        /// <summary>Raised after new facing and action values are stored.</summary>
        public event Action<NetworkEntity> PoseChanged
        {
            add => _poseChanged.Add(value);
            remove => _poseChanged.Remove(value);
        }

        /// <summary>Raised once per game event that names this entity, with the side it is on.</summary>
        public event Action<NetworkEntity, ResolvedGameEvent, GameEventRole> GameEventReceived
        {
            add => _gameEventReceived.Add(value);
            remove => _gameEventReceived.Remove(value);
        }

        /// <summary>Raised before the entity's fields are cleared, so a handler still reads the last values.</summary>
        public event Action<NetworkEntity> Despawned
        {
            add => _despawned.Add(value);
            remove => _despawned.Remove(value);
        }

        /// <summary>Subclass hook, called before <see cref="Spawned"/>.</summary>
        protected virtual void OnSpawned() { }

        /// <summary>Subclass hook, called before <see cref="StateChanged"/>.</summary>
        protected virtual void OnState() { }

        /// <summary>Subclass hook, called before <see cref="PoseChanged"/>.</summary>
        protected virtual void OnPose() { }

        /// <summary>Subclass hook, called before <see cref="GameEventReceived"/>.</summary>
        protected virtual void OnGameEvent(ResolvedGameEvent gameEvent, GameEventRole role) { }

        /// <summary>Subclass hook, called before <see cref="Despawned"/>.</summary>
        protected virtual void OnDespawned() { }

        /// <summary>
        /// Binds this object to a server entity. A null or empty id is ignored: an object without
        /// an id could never be found by a game event.
        /// </summary>
        public void NotifySpawned(string id, bool isLocal, string entityType)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }

            ClearState();
            Id = id;
            IsLocal = isLocal;
            EntityType = entityType ?? string.Empty;

            try
            {
                OnSpawned();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
            }

            _spawned.Raise(this);
        }

        /// <summary>Stores the latest position and health. Ignored while not spawned.</summary>
        public void NotifyState(float x, float y, float z, int hp, int maxHp)
        {
            if (!IsSpawned)
            {
                return;
            }

            X = x;
            Y = y;
            Z = z;
            Hp = hp;
            MaxHp = maxHp;

            try
            {
                OnState();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
            }

            _stateChanged.Raise(this);
        }

        /// <summary>
        /// Stores the latest facing, action and retrigger counter. Ignored while not spawned.
        /// Values are kept raw: whether a zero facing or an unspecified action should hold the
        /// previous value is the consumer's decision, as on <c>IEntityPoseView</c>.
        /// </summary>
        public void NotifyPose(uint facingBrad, EntityAction action, uint actionSeq)
        {
            if (!IsSpawned)
            {
                return;
            }

            FacingBrad = facingBrad;
            Action = action;
            ActionSeq = actionSeq;

            try
            {
                OnPose();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
            }

            _poseChanged.Raise(this);
        }

        /// <summary>Delivers a game event to this entity. Ignored while not spawned.</summary>
        public void NotifyGameEvent(ResolvedGameEvent gameEvent, GameEventRole role)
        {
            if (!IsSpawned)
            {
                return;
            }

            try
            {
                OnGameEvent(gameEvent, role);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
            }

            _gameEventReceived.Raise(this, gameEvent, role);
        }

        /// <summary>Raises <see cref="Despawned"/>, then clears the id and every stored value. Ignored while not spawned.</summary>
        public void NotifyDespawned()
        {
            if (!IsSpawned)
            {
                return;
            }

            try
            {
                OnDespawned();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
            }

            _despawned.Raise(this);
            ClearState();
        }

        /// <summary>Pool reset: clears all state and raises nothing. The entity is already unregistered.</summary>
        public void OnReturnedToPool() => ClearState();

        /// <summary>Nothing to do: <see cref="NotifySpawned"/> binds the entity right after the pool hands the object out.</summary>
        public void OnAcquiredFromPool() { }

        private void ClearState()
        {
            Id = null;
            IsLocal = false;
            EntityType = null;
            X = 0f;
            Y = 0f;
            Z = 0f;
            Hp = 0;
            MaxHp = 0;
            FacingBrad = 0u;
            Action = EntityAction.Unspecified;
            ActionSeq = 0u;
        }

        /// <summary>
        /// A multicast event that calls each subscriber on its own, so one throwing handler cannot
        /// hide the event from the next. The subscriber count is recomputed on add and remove, the
        /// rare calls, so the per-frame state and pose events take a one-subscriber fast path with
        /// no allocation instead of copying the invocation list every time.
        /// </summary>
        private struct Signal
        {
            private Action<NetworkEntity> _handlers;
            private int _count;

            public void Add(Action<NetworkEntity> handler)
            {
                _handlers += handler;
                _count = _handlers == null ? 0 : _handlers.GetInvocationList().Length;
            }

            public void Remove(Action<NetworkEntity> handler)
            {
                _handlers -= handler;
                _count = _handlers == null ? 0 : _handlers.GetInvocationList().Length;
            }

            public void Raise(NetworkEntity entity)
            {
                if (_count == 0)
                {
                    return;
                }

                if (_count == 1)
                {
                    try
                    {
                        _handlers(entity);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex, entity);
                    }

                    return;
                }

                foreach (var handler in _handlers.GetInvocationList())
                {
                    try
                    {
                        ((Action<NetworkEntity>)handler)(entity);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex, entity);
                    }
                }
            }
        }

        /// <summary>The same per-subscriber isolation as <see cref="Signal"/> for the game event.</summary>
        private struct GameEventSignal
        {
            private Action<NetworkEntity, ResolvedGameEvent, GameEventRole> _handlers;
            private int _count;

            public void Add(Action<NetworkEntity, ResolvedGameEvent, GameEventRole> handler)
            {
                _handlers += handler;
                _count = _handlers == null ? 0 : _handlers.GetInvocationList().Length;
            }

            public void Remove(Action<NetworkEntity, ResolvedGameEvent, GameEventRole> handler)
            {
                _handlers -= handler;
                _count = _handlers == null ? 0 : _handlers.GetInvocationList().Length;
            }

            public void Raise(NetworkEntity entity, ResolvedGameEvent gameEvent, GameEventRole role)
            {
                if (_count == 0)
                {
                    return;
                }

                if (_count == 1)
                {
                    try
                    {
                        _handlers(entity, gameEvent, role);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex, entity);
                    }

                    return;
                }

                foreach (var handler in _handlers.GetInvocationList())
                {
                    try
                    {
                        ((Action<NetworkEntity, ResolvedGameEvent, GameEventRole>)handler)(entity, gameEvent, role);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex, entity);
                    }
                }
            }
        }
    }
}
