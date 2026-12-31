#if CUVARA_NETCODE_VCONTAINER
using System.Collections.Generic;
using Cuvara.Netcode.Auth;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.DI;
using Cuvara.Netcode.GameObjects.Entities;
using Cuvara.Netcode.GameObjects.Overlay;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.GameObjects.Projectiles;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Presentation.Overlay;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace Cuvara.Netcode.GameObjects.DI.Tests.Editor
{
    /// <summary>
    /// EditMode tests of <see cref="GameObjectWorldRegistration.RegisterGameObjectWorld"/>: a bare
    /// container with <c>RegisterNetworking</c> plus the GameObject world must resolve every
    /// service, with one instance per type and the aliases pointing at that instance. This is the
    /// path a game scope takes; building the services by hand never exercises the container's
    /// handling of constructor default parameters.
    /// </summary>
    public sealed class GameObjectWorldRegistrationTests
    {
        private const int TickRate = 60;
        private const string EntityType = "npc";
        private static readonly ViewPrefabKey ProjectileKey = new ViewPrefabKey("projectile", "bolt");

        private sealed class NoAuth : IAuthProvider
        {
            public Cysharp.Threading.Tasks.UniTask<string> GetJwtAsync(System.Threading.CancellationToken ct) =>
                Cysharp.Threading.Tasks.UniTask.FromResult("jwt");
        }

        /// <summary>In-memory resolver: one prefab per entity type, any content id.</summary>
        private sealed class TypeResolver : IViewPrefabResolver
        {
            private readonly Dictionary<string, GameObject> _byType = new Dictionary<string, GameObject>();

            public void Set(string entityType, GameObject prefab) => _byType[entityType] = prefab;

            public bool TryResolve(string entityType, string contentId, out GameObject prefab)
            {
                prefab = null;
                return !string.IsNullOrEmpty(entityType) && _byType.TryGetValue(entityType, out prefab);
            }
        }

        private readonly List<GameObject> _created = new List<GameObject>();
        private TypeResolver _resolver;
        private IObjectResolver _container;

        [SetUp]
        public void SetUp()
        {
            _resolver = new TypeResolver();
            _resolver.Set(EntityType, NewObject("npc-prefab", active: false));
            _resolver.Set(ProjectileKey.EntityType, NewObject("projectile-prefab", active: false));
        }

        [TearDown]
        public void TearDown()
        {
            DisposeContainer();
            foreach (var go in _created)
            {
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }

            _created.Clear();
        }

        private GameObject NewObject(string name, bool active = true)
        {
            var go = new GameObject(name);
            go.SetActive(active);
            _created.Add(go);
            return go;
        }

        private void DisposeContainer()
        {
            var container = _container;
            _container = null;
            container?.Dispose();
        }

        /// <summary>A bare builder with the networking layer, as a game scope would have it.</summary>
        private static ContainerBuilder NewBuilder()
        {
            var builder = new ContainerBuilder();
            builder.RegisterNetworking();
            builder.Register<NoAuth>(Lifetime.Singleton).As<IAuthProvider>();
            return builder;
        }

        private IObjectResolver Build(ContainerBuilder builder)
        {
            _container = builder.Build();
            return _container;
        }

        // ---- the graph resolves ---------------------------------------------------------------

        [Test]
        public void RegisterGameObjectWorld_ResolvesEveryService_FromABareContainer()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            Assert.That(container.Resolve<GameObjectViewPool>(), Is.Not.Null);
            Assert.That(container.Resolve<NetworkEntityRegistry>(), Is.Not.Null);
            Assert.That(container.Resolve<GameObjectTransformSink>(), Is.Not.Null);
            Assert.That(container.Resolve<NetworkEntityViews>(), Is.Not.Null);
            Assert.That(container.Resolve<GameEventRouter>(), Is.Not.Null);
            Assert.That(container.Resolve<CameraWorldToScreen>(), Is.Not.Null);
            Assert.That(container.Resolve<NetworkClientPresentationSession>(), Is.Not.Null);
            Assert.That(container.Resolve<NetworkClient>(), Is.Not.Null);
        }

        [Test]
        public void RegisterGameObjectWorld_RegistersTheInterfaceAliases()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            Assert.That(container.Resolve<IEntityView>(), Is.InstanceOf<NetworkEntityViews>());
            Assert.That(container.Resolve<IEntityStateView>(), Is.InstanceOf<NetworkEntityViews>());
            Assert.That(container.Resolve<IEntityPoseView>(), Is.InstanceOf<NetworkEntityViews>());
            Assert.That(container.Resolve<ITransformSink>(), Is.InstanceOf<GameObjectTransformSink>());
            Assert.That(container.Resolve<IWorldToScreen>(), Is.InstanceOf<CameraWorldToScreen>());
            Assert.That(container.Resolve<IPresentationSession>(), Is.InstanceOf<NetworkClientPresentationSession>());
        }

        [Test]
        public void EveryService_IsASingleton_AndEveryAliasIsThatInstance()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            var views = container.Resolve<NetworkEntityViews>();
            Assert.That(container.Resolve<NetworkEntityViews>(), Is.SameAs(views));
            Assert.That(container.Resolve<IEntityView>(), Is.SameAs(views));
            Assert.That(container.Resolve<IEntityStateView>(), Is.SameAs(views));
            Assert.That(container.Resolve<IEntityPoseView>(), Is.SameAs(views));

            var sink = container.Resolve<GameObjectTransformSink>();
            Assert.That(container.Resolve<GameObjectTransformSink>(), Is.SameAs(sink));
            Assert.That(container.Resolve<ITransformSink>(), Is.SameAs(sink));

            var toScreen = container.Resolve<CameraWorldToScreen>();
            Assert.That(container.Resolve<CameraWorldToScreen>(), Is.SameAs(toScreen));
            Assert.That(container.Resolve<IWorldToScreen>(), Is.SameAs(toScreen));

            var session = container.Resolve<NetworkClientPresentationSession>();
            Assert.That(container.Resolve<NetworkClientPresentationSession>(), Is.SameAs(session));
            Assert.That(container.Resolve<IPresentationSession>(), Is.SameAs(session));

            var pool = container.Resolve<GameObjectViewPool>();
            Assert.That(container.Resolve<GameObjectViewPool>(), Is.SameAs(pool));

            var router = container.Resolve<GameEventRouter>();
            Assert.That(container.Resolve<GameEventRouter>(), Is.SameAs(router));
        }

        [Test]
        public void TheViewsAndTheRouter_ShareOneRegistry()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            var registry = container.Resolve<NetworkEntityRegistry>();
            var views = container.Resolve<NetworkEntityViews>();
            Assert.That(views.Registry, Is.SameAs(registry));

            // The router reads the registry it was built with: an event for an entity the views
            // spawned reaches that entity only when both hold the same instance.
            views.Spawn("e1", false, EntityType);
            Assert.That(registry.TryGet("e1", out var entity), Is.True);
            int received = 0;
            entity.GameEventReceived += (_, __, ___) => received++;

            var router = container.Resolve<GameEventRouter>();
            router.Enqueue(new ResolvedGameEvent(GameEventType.Damage, null, "e1", 7, 0u, GameEventFlags.None));

            Assert.That(router.Flush(), Is.EqualTo(1));
            Assert.That(received, Is.EqualTo(1));
        }

        [Test]
        public void TheViews_UseTheResolvedPoolAndTransformSink()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            var pool = container.Resolve<GameObjectViewPool>();
            var sink = container.Resolve<GameObjectTransformSink>();
            var views = container.Resolve<NetworkEntityViews>();

            views.Spawn("e1", true, EntityType);

            Assert.That(pool.ActiveCount, Is.EqualTo(1));
            Assert.That(sink.Count, Is.EqualTo(1));
            Assert.That(views.Registry.Count, Is.EqualTo(1));
            Assert.That(views.UnresolvedSpawns, Is.EqualTo(0));

            views.Despawn("e1");

            Assert.That(pool.ActiveCount, Is.EqualTo(0));
            Assert.That(pool.PooledCount, Is.EqualTo(1));
            Assert.That(sink.Count, Is.EqualTo(0));
        }

        [Test]
        public void ThePresentationSession_IsBuiltOnTheRegisteredClient()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            var client = container.Resolve<NetworkClient>();
            var session = container.Resolve<IPresentationSession>();

            // The same client the scope injects: its state is what the session reports.
            Assert.That(client.State, Is.Not.EqualTo(NetworkClientState.InWorld));
            Assert.That(session.InWorld, Is.False);
            Assert.That(session.World, Is.SameAs(client.World));
        }

        // ---- parameters -----------------------------------------------------------------------

        [Test]
        public void PoolParameters_ReachThePool()
        {
            var root = NewObject("pool-root").transform;
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver, poolRoot: root, maxPoolSize: 5, maxActivePerKey: 3);

            var container = Build(builder);

            var pool = container.Resolve<GameObjectViewPool>();
            Assert.That(pool.PoolRoot, Is.SameAs(root));
            Assert.That(pool.OwnsPoolRoot, Is.False);
            Assert.That(pool.MaxPoolSize, Is.EqualTo(5));
            Assert.That(pool.MaxActivePerKey, Is.EqualTo(3));
        }

        [Test]
        public void WithoutAPoolRoot_ThePoolCreatesItsOwn()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            var pool = container.Resolve<GameObjectViewPool>();
            Assert.That(pool.OwnsPoolRoot, Is.True);
            Assert.That(pool.PoolRoot, Is.Not.Null);
            Assert.That(pool.MaxPoolSize, Is.EqualTo(64));
        }

        [Test]
        public void ViewParent_IsTheParentOfALiveView()
        {
            var parent = NewObject("views").transform;
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver, viewParent: parent);

            var container = Build(builder);

            var views = container.Resolve<NetworkEntityViews>();
            views.Spawn("e1", false, EntityType);

            Assert.That(views.Registry.TryGet("e1", out var entity), Is.True);
            Assert.That(entity.transform.parent, Is.SameAs(parent));
        }

        [Test]
        public void EventRetryFlushes_ReachTheRouter()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver, eventRetryFlushes: 0);

            var container = Build(builder);

            // With zero retries an event whose entity is missing is dropped at the first flush.
            var router = container.Resolve<GameEventRouter>();
            router.Enqueue(new ResolvedGameEvent(GameEventType.Damage, null, "missing", 7, 0u, GameEventFlags.None));
            router.Flush();

            Assert.That(router.DroppedCount, Is.EqualTo(1));
            Assert.That(router.PendingCount, Is.EqualTo(0));
        }

        [Test]
        public void TheCameraParameter_IsTheOverlayCamera()
        {
            var camera = NewObject("camera").AddComponent<Camera>();
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver, camera: camera);

            var container = Build(builder);

            Assert.That(container.Resolve<CameraWorldToScreen>().Camera, Is.SameAs(camera));
        }

        [Test]
        public void WithoutACamera_TheOverlayServiceStillResolves_AndProjectsNothing()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);

            var toScreen = container.Resolve<IWorldToScreen>();
            Assert.That(((CameraWorldToScreen)toScreen).Camera == null, Is.True);
            Assert.That(toScreen.TryProject(0f, 0f, 0f, out _, out _), Is.False);
        }

        [Test]
        public void ANullResolver_FallsBackToTheOneTheScopeRegistered()
        {
            var builder = NewBuilder();
            builder.RegisterInstance<IViewPrefabResolver>(_resolver);
            builder.RegisterGameObjectWorld(null);

            var container = Build(builder);

            var views = container.Resolve<NetworkEntityViews>();
            views.Spawn("e1", false, EntityType);

            Assert.That(views.UnresolvedSpawns, Is.EqualTo(0));
            Assert.That(container.Resolve<GameObjectViewPool>().ActiveCount, Is.EqualTo(1));
        }

        // ---- projectile views -----------------------------------------------------------------

        [Test]
        public void ProjectileViews_ResolveWhenAKeyAndAPredictorAreGiven()
        {
            var predictor = new ProjectilePredictor(TickRate);
            var parent = NewObject("projectiles").transform;
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(
                _resolver, projectileKey: ProjectileKey, projectilePredictor: predictor, projectileParent: parent);

            var container = Build(builder);

            var views = container.Resolve<PredictedProjectileViews>();
            Assert.That(views.Key, Is.EqualTo(ProjectileKey));
            Assert.That(container.Resolve<PredictedProjectileViews>(), Is.SameAs(views));

            // Built on the pool of the world, not a pool of its own.
            predictor.Fire(new Shared.GameLogic.Components.Vec3(0f, 0f, 1f), new Shared.GameLogic.Components.Vec3(10f, 0f, 1f), 20f, 0.2f, 30f);
            views.Sync();
            Assert.That(views.LiveCount, Is.EqualTo(1));
            Assert.That(container.Resolve<GameObjectViewPool>().ActiveCount, Is.EqualTo(1));
            Assert.That(views.TryGetView(1u, out var view), Is.True);
            Assert.That(view.transform.parent, Is.SameAs(parent));
        }

        [Test]
        public void ProjectileViews_ResolveThePredictorTheScopeRegistered()
        {
            var predictor = new ProjectilePredictor(TickRate);
            var builder = NewBuilder();
            builder.RegisterInstance(predictor);
            builder.RegisterGameObjectWorld(_resolver, projectileKey: ProjectileKey);

            var container = Build(builder);

            Assert.That(container.Resolve<PredictedProjectileViews>(), Is.Not.Null);
            Assert.That(container.Resolve<ProjectilePredictor>(), Is.SameAs(predictor));
        }

        [Test]
        public void ProjectileViews_AreAbsent_WithoutAKey()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver, projectilePredictor: new ProjectilePredictor(TickRate));

            var container = Build(builder);

            Assert.That(() => container.Resolve<PredictedProjectileViews>(), Throws.InstanceOf<VContainerException>());
            Assert.That(container.TryResolve<PredictedProjectileViews>(out _), Is.False);
        }

        [Test]
        public void ProjectileViews_WithAKeyButNoPredictor_FailAtResolve_NotAtBuild()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver, projectileKey: ProjectileKey);

            // The predictor may be registered by a later scope step or never; the container is
            // still usable without the projectile views.
            var container = Build(builder);

            Assert.That(container.Resolve<NetworkEntityViews>(), Is.Not.Null);
            Assert.That(() => container.Resolve<PredictedProjectileViews>(), Throws.InstanceOf<VContainerException>());
        }

        // ---- disposal -------------------------------------------------------------------------

        [Test]
        public void DisposingTheContainer_DisposesThePool_AndItsRoot()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);

            var container = Build(builder);
            var pool = container.Resolve<GameObjectViewPool>();
            var views = container.Resolve<NetworkEntityViews>();
            views.Spawn("e1", false, EntityType);
            var poolRoot = pool.PoolRoot;
            Assert.That(pool.IsDisposed, Is.False);

            DisposeContainer();

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(poolRoot == null, Is.True, "the pool's own root is destroyed with the container");
        }

        [Test]
        public void DisposingTheContainer_DisposesTheProjectileViews()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(
                _resolver, projectileKey: ProjectileKey, projectilePredictor: new ProjectilePredictor(TickRate));

            var container = Build(builder);
            var views = container.Resolve<PredictedProjectileViews>();
            Assert.That(views.IsDisposed, Is.False);

            DisposeContainer();

            Assert.That(views.IsDisposed, Is.True);
        }

        [Test]
        public void DisposingTheContainer_LeavesACallerSuppliedPoolRootAlone()
        {
            var root = NewObject("pool-root").transform;
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver, poolRoot: root);

            var container = Build(builder);
            var pool = container.Resolve<GameObjectViewPool>();

            DisposeContainer();

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(root == null, Is.False);
        }

        // ---- the substitution rule ------------------------------------------------------------

        /// <summary>
        /// Pins the rule the XML docs state: registering a service of this method again is not an
        /// override, it is a build failure. If a future VContainer stops throwing here, the docs
        /// on <c>RegisterGameObjectWorld</c> need rewriting.
        /// </summary>
        [Test]
        public void RegisteringTheWorldTwice_FailsTheContainerBuild()
        {
            var builder = NewBuilder();
            builder.RegisterGameObjectWorld(_resolver);
            builder.RegisterGameObjectWorld(_resolver);

            Assert.That(() => builder.Build(), Throws.TypeOf<VContainerException>());
        }
    }
}
#endif
