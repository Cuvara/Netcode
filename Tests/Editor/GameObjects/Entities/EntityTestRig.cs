using System.Collections.Generic;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities.Tests.Editor
{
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

    /// <summary>Counts what one <see cref="NetworkEntity"/> raised, so a test can assert "exactly once".</summary>
    internal sealed class EntityRecorder
    {
        public int Spawned;
        public int StateChanged;
        public int PoseChanged;
        public int Despawned;

        // What the entity looked like at the moment each event was raised.
        public string SpawnId;
        public bool SpawnIsLocal;
        public string SpawnType;
        public string DespawnId;
        public int DespawnHp;
        public readonly List<GameEventRole> Roles = new List<GameEventRole>();
        public readonly List<ResolvedGameEvent> Events = new List<ResolvedGameEvent>();

        public EntityRecorder(NetworkEntity entity)
        {
            entity.Spawned += e =>
            {
                Spawned++;
                SpawnId = e.Id;
                SpawnIsLocal = e.IsLocal;
                SpawnType = e.EntityType;
            };
            entity.StateChanged += _ => StateChanged++;
            entity.PoseChanged += _ => PoseChanged++;
            entity.Despawned += e =>
            {
                Despawned++;
                DespawnId = e.Id;
                DespawnHp = e.Hp;
            };
            entity.GameEventReceived += (_, e, role) =>
            {
                Events.Add(e);
                Roles.Add(role);
            };
        }
    }

    /// <summary>
    /// Pool host hook that attaches an <see cref="EntityRecorder"/> to a view's entity the first
    /// time the pool hands that view out. The pool calls it before the views bind the entity, so
    /// the recorder sees the Spawned event; a reused view keeps its one recorder.
    /// </summary>
    internal sealed class RecorderLifecycle : IGameObjectViewPoolLifecycle
    {
        public readonly Dictionary<NetworkEntity, EntityRecorder> Recorders =
            new Dictionary<NetworkEntity, EntityRecorder>();

        public void OnAcquired(ViewPrefabKey key, GameObject instance)
        {
            if (instance.TryGetComponent(out NetworkEntity entity) && !Recorders.ContainsKey(entity))
            {
                Recorders[entity] = new EntityRecorder(entity);
            }
        }

        public void OnReleased(ViewPrefabKey key, GameObject instance)
        {
        }
    }

    /// <summary>
    /// Shared fixture: a resolver with a "player" and a "mob" prefab that both carry a
    /// <see cref="NetworkEntity"/>, a pool, a registry, the entity views and a router. Every Unity
    /// object a test creates is destroyed in TearDown, views and pool first.
    /// </summary>
    public abstract class EntityTestRig
    {
        private readonly List<Object> _objects = new List<Object>();

        internal TypeResolver Resolver { get; private set; }
        internal RecorderLifecycle Lifecycle { get; private set; }
        protected GameObjectViewPool Pool { get; private set; }
        protected NetworkEntityRegistry Registry { get; private set; }
        protected NetworkEntityViews Views { get; private set; }
        protected GameEventRouter Router { get; private set; }

        [SetUp]
        public void SetUpRig()
        {
            Resolver = new TypeResolver();
            Resolver.Set("player", MakePrefab("prefab-player"));
            Resolver.Set("mob", MakePrefab("prefab-mob"));

            Lifecycle = new RecorderLifecycle();
            Pool = new GameObjectViewPool(Resolver, null, 8, Lifecycle);
            Registry = new NetworkEntityRegistry();
            Views = new NetworkEntityViews(Pool, Registry);
            Router = new GameEventRouter(Registry, 1);
        }

        [TearDown]
        public void TearDownRig()
        {
            Views?.Dispose();
            Pool?.Dispose();

            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                if (_objects[i] != null)
                {
                    Object.DestroyImmediate(_objects[i]);
                }
            }

            _objects.Clear();
        }

        /// <summary>An inactive prefab stand-in with a <see cref="NetworkEntity"/> on the root.</summary>
        protected GameObject MakePrefab(string name, bool withEntity = true)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            if (withEntity)
            {
                go.AddComponent<NetworkEntity>();
            }

            _objects.Add(go);
            return go;
        }

        /// <summary>The recorder attached when the pool first handed out <paramref name="entity"/>'s view.</summary>
        internal EntityRecorder RecorderOf(NetworkEntity entity) => Lifecycle.Recorders[entity];

        /// <summary>Spawns through the views and returns the registered entity.</summary>
        protected NetworkEntity Spawn(string id, string type = "player", bool isLocal = false)
        {
            Views.Spawn(id, isLocal, type);
            Assert.That(Registry.TryGet(id, out var entity), Is.True, $"spawn of '{id}' as '{type}' produced no entity");
            return entity;
        }

        protected static ResolvedGameEvent Damage(string sourceId, string targetId, int amount = 7) =>
            new ResolvedGameEvent(GameEventType.Damage, sourceId, targetId, amount, 0u, GameEventFlags.None);

        protected static ResolvedSnapshot SnapshotOf(params ResolvedGameEvent[] events) =>
            new ResolvedSnapshot(1L, 0L, false, null, null, events);
    }
}
