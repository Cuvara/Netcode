using System;
using System.Collections.Generic;
using Cuvara.Netcode.GameObjects.Entities;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using Cuvara.Netcode.World;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Tests.PlayMode
{
    /// <summary>
    /// Presentation session backed by a plain <see cref="WorldState"/>. A test applies snapshots
    /// to <see cref="World"/> and the presenter reads them frame by frame. No transport, no
    /// server.
    /// </summary>
    internal sealed class FakePresentationSession : IPresentationSession
    {
        private Action _reconnected;

        public FakePresentationSession(string userId)
        {
            UserId = userId;
        }

        public int ReconnectedSubscribers { get; private set; }
        public bool InWorld { get; set; } = true;
        public object Session { get; set; } = new object();
        public WorldState World { get; } = new WorldState();
        public string UserId { get; set; }
        public uint ServerProtocolVersion { get; set; } = 3u;
        public uint TickRate { get; set; } = 30u;
        public long RoundTripMs { get; set; }
        public readonly List<InputMessage> Sent = new List<InputMessage>();

        public void SendInput(InputMessage input) => Sent.Add(input);

        public event Action Reconnected
        {
            add
            {
                ReconnectedSubscribers++;
                _reconnected += value;
            }
            remove
            {
                ReconnectedSubscribers--;
                _reconnected -= value;
            }
        }
    }

    /// <summary>A clock a test moves by hand, so no assertion depends on wall time.</summary>
    internal sealed class FixedViewClock : IViewClock
    {
        public double NowMs { get; set; }
    }

    /// <summary>Resolver backed by a plain table: one prefab per entity type, no content ids.</summary>
    internal sealed class TypeResolver : IViewPrefabResolver
    {
        private readonly Dictionary<string, GameObject> _byType = new Dictionary<string, GameObject>();

        public void Set(string entityType, GameObject prefab) => _byType[entityType] = prefab;

        public bool TryResolve(string entityType, string contentId, out GameObject prefab)
        {
            prefab = null;
            return !string.IsNullOrEmpty(entityType) && _byType.TryGetValue(entityType, out prefab);
        }
    }

    /// <summary>Counts what one <see cref="NetworkEntity"/> received, so a test can assert "exactly once".</summary>
    internal sealed class EntityRecorder
    {
        public readonly List<GameEventRole> Roles = new List<GameEventRole>();
        public readonly List<ResolvedGameEvent> Events = new List<ResolvedGameEvent>();

        public EntityRecorder(NetworkEntity entity)
        {
            entity.GameEventReceived += (_, e, role) =>
            {
                Events.Add(e);
                Roles.Add(role);
            };
        }
    }

    /// <summary>
    /// Base fixture: every Unity object a test creates through <see cref="Track{T}"/> is destroyed
    /// in TearDown, after the derived fixture's own TearDown has run.
    /// </summary>
    public abstract class PlayModeFixture
    {
        private readonly List<UnityEngine.Object> _objects = new List<UnityEngine.Object>();

        protected T Track<T>(T obj) where T : UnityEngine.Object
        {
            _objects.Add(obj);
            return obj;
        }

        /// <summary>An inactive prefab stand-in at the scene root; a pool instantiates clones of it.</summary>
        protected GameObject MakePrefab(string name, bool withEntity = true)
        {
            var go = Track(new GameObject(name));
            go.SetActive(false);
            if (withEntity)
            {
                go.AddComponent<NetworkEntity>();
            }

            return go;
        }

        [TearDown]
        public void DestroyTrackedObjects()
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                if (_objects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_objects[i]);
                }
            }

            _objects.Clear();
        }
    }

    /// <summary>
    /// Shared fixture: a resolver with a "player" and a "mob" prefab that both carry a
    /// <see cref="NetworkEntity"/>, a pool, a registry, a transform sink and the entity views.
    /// </summary>
    public abstract class EntityRig : PlayModeFixture
    {
        internal TypeResolver Resolver { get; private set; }
        protected GameObjectViewPool Pool { get; private set; }
        protected NetworkEntityRegistry Registry { get; private set; }
        protected GameObjectTransformSink Sink { get; private set; }
        protected NetworkEntityViews Views { get; private set; }

        [SetUp]
        public void SetUpRig()
        {
            Resolver = new TypeResolver();
            Resolver.Set("player", MakePrefab("prefab-player"));
            Resolver.Set("mob", MakePrefab("prefab-mob"));

            Pool = new GameObjectViewPool(Resolver, null, 8);
            Registry = new NetworkEntityRegistry();
            Sink = new GameObjectTransformSink();
            Views = new NetworkEntityViews(Pool, Registry, Sink);
        }

        [TearDown]
        public void TearDownRig()
        {
            Views?.Dispose();
            Pool?.Dispose();
        }

        /// <summary>Spawns through the views and returns the registered entity.</summary>
        protected NetworkEntity Spawn(string id, string type = "player", bool isLocal = false)
        {
            Views.Spawn(id, isLocal, type);
            Assert.That(Registry.TryGet(id, out var entity), Is.True, $"spawn of '{id}' as '{type}' produced no entity");
            return entity;
        }
    }
}
