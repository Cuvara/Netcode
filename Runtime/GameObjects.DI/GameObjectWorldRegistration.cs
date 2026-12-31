using System;
using Cuvara.Netcode.GameObjects.Entities;
using Cuvara.Netcode.GameObjects.Overlay;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.GameObjects.Projectiles;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Presentation.Overlay;
using Cuvara.Netcode.View;
using UnityEngine;
using VContainer;

namespace Cuvara.Netcode.GameObjects.DI
{
    /// <summary>
    /// Registers the GameObject world — the pooled entity views, the game event router, the
    /// projectile views and the overlay services — in a VContainer scope.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Order in the scope.</b> Call <c>RegisterNetworking</c> (assembly
    /// <c>Cuvara.Netcode.DI</c>) first or in the same <c>Configure</c>; this method does not call
    /// it. <see cref="Cuvara.Netcode.Client.NetworkClient"/> comes from that registration, and the
    /// <see cref="IPresentationSession"/> registered here is built on it. Registering the client
    /// twice would make the container fail to build, so this method never does it for you.
    /// </para>
    /// <para>
    /// <b>What is registered, and what is not.</b> Every service is plain C#, a singleton, and
    /// owned by the container: it is created at its first resolve and disposed with the container.
    /// The MonoBehaviours of the package (<see cref="NetworkWorldPresenter"/>,
    /// <see cref="NetworkGameEventRouter"/>, <see cref="HudViewModelDriver"/>,
    /// <see cref="OverlayAnchorDriver"/>) are not registered. They are scene components with an
    /// <c>Initialize</c> method, and a component cannot be built by a container. A scope wires one
    /// after the container is built, for example:
    /// <code>
    /// builder.RegisterComponentInHierarchy&lt;NetworkGameEventRouter&gt;();
    /// builder.RegisterBuildCallback(resolver =&gt;
    ///     resolver.Resolve&lt;NetworkGameEventRouter&gt;().Initialize(
    ///         resolver.Resolve&lt;NetworkClient&gt;(), resolver.Resolve&lt;GameEventRouter&gt;()));
    /// </code>
    /// The resolved services are the ones to hand to <c>Initialize</c>:
    /// <see cref="IPresentationSession"/> for the presenter and the HUD driver,
    /// <see cref="ITransformSink"/> or <see cref="IEntityView"/> for the overlay driver,
    /// <see cref="GameEventRouter"/> for the event router.
    /// </para>
    /// <para>
    /// <b>Substitute a dependency through the parameters of this method, never by registering it
    /// again afterwards.</b> Every service here is registered through a factory lambda, because
    /// VContainer does not honour the C# default values of the constructors (for example
    /// <c>GameObjectViewPool(resolver, poolRoot = null, …)</c> would fail to resolve a
    /// <see cref="Transform"/>). Two lambda registrations of the same type share one
    /// implementation type, so VContainer's duplicate check fires and the <i>whole container fails
    /// to build</i> with <c>VContainerException: Conflict implementation type</c>. See
    /// <c>NetworkingRegistration</c> for the same rule on the networking layer.
    /// </para>
    /// </remarks>
    public static class GameObjectWorldRegistration
    {
        /// <summary>
        /// Registers the GameObject world: <see cref="GameObjectViewPool"/>,
        /// <see cref="NetworkEntityRegistry"/>, <see cref="GameObjectTransformSink"/> (also as
        /// <see cref="ITransformSink"/>), <see cref="NetworkEntityViews"/> (also as
        /// <see cref="IEntityView"/>, <see cref="IEntityStateView"/> and
        /// <see cref="IEntityPoseView"/>), <see cref="GameEventRouter"/>,
        /// <see cref="CameraWorldToScreen"/> (also as <see cref="IWorldToScreen"/>) and
        /// <see cref="NetworkClientPresentationSession"/> (also as
        /// <see cref="IPresentationSession"/>) — exactly one registration of each. When
        /// <paramref name="projectileKey"/> is valid it also registers
        /// <see cref="PredictedProjectileViews"/>.
        /// </summary>
        /// <param name="builder">The scope's builder.</param>
        /// <param name="prefabs">
        /// Maps an entity type to its prefab; see <see cref="NetworkPrefabLibrary"/> for the stock
        /// one. Null makes the pool resolve an <see cref="IViewPrefabResolver"/> the scope
        /// registers itself. Passed to the pool as it is, not registered, so a scope that registers
        /// it too does not collide.
        /// </param>
        /// <param name="poolRoot">
        /// Where parked views sit. Null lets the pool create an inactive root of its own and
        /// destroy it with the container; a root you pass stays yours.
        /// </param>
        /// <param name="maxPoolSize">Parked views kept per prefab key before extras are destroyed.</param>
        /// <param name="maxActivePerKey">Live views allowed per prefab key; 0 means no limit.</param>
        /// <param name="lifecycle">Optional pool hooks, called after a view is acquired or released.</param>
        /// <param name="disposePolicy">What the pool does with views still acquired when it is disposed.</param>
        /// <param name="viewParent">Parent of the live entity views. Null puts them at the scene root.</param>
        /// <param name="eventRetryFlushes">
        /// How many flushes the event router waits for an event's entity to spawn before it drops
        /// the event. See <see cref="GameEventRouter"/>.
        /// </param>
        /// <param name="camera">
        /// The camera the overlay projects through. Null is allowed: assign
        /// <see cref="CameraWorldToScreen.Camera"/> on the resolved service once the camera exists.
        /// </param>
        /// <param name="projectileKey">
        /// The prefab key of the predicted projectile view. A default (invalid) key, the default of
        /// this parameter, registers no projectile views at all.
        /// </param>
        /// <param name="projectilePredictor">
        /// The predictor the projectile views follow. Required by the views, so it is read when
        /// they are first resolved: pass it here, or leave this null and register a
        /// <see cref="ProjectilePredictor"/> in the scope. It is not registered by this method.
        /// Ignored when <paramref name="projectileKey"/> is not valid.
        /// </param>
        /// <param name="projectileParent">Parent of the live projectile views. Null puts them at the scene root.</param>
        public static IContainerBuilder RegisterGameObjectWorld(
            this IContainerBuilder builder,
            IViewPrefabResolver prefabs,
            Transform poolRoot = null,
            int maxPoolSize = 64,
            int maxActivePerKey = 0,
            IGameObjectViewPoolLifecycle lifecycle = null,
            GameObjectViewPoolDisposePolicy disposePolicy = GameObjectViewPoolDisposePolicy.Destroy,
            Transform viewParent = null,
            int eventRetryFlushes = 1,
            Camera camera = null,
            ViewPrefabKey projectileKey = default,
            ProjectilePredictor projectilePredictor = null,
            Transform projectileParent = null)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));

            // Factory lambdas, not Register<T>(Lifetime): the constructors below have default
            // parameters (a Transform, an int, a policy) that VContainer would try to resolve.
            builder.Register<GameObjectViewPool>(
                resolver => new GameObjectViewPool(
                    prefabs ?? resolver.Resolve<IViewPrefabResolver>(),
                    poolRoot,
                    maxPoolSize,
                    lifecycle,
                    disposePolicy,
                    maxActivePerKey),
                Lifetime.Singleton);

            builder.Register<NetworkEntityRegistry>(_ => new NetworkEntityRegistry(), Lifetime.Singleton);

            builder.Register<GameObjectTransformSink>(_ => new GameObjectTransformSink(), Lifetime.Singleton)
                .AsSelf()
                .As<ITransformSink>();

            // The views and the router must share one registry: the views register an entity in
            // it on spawn and the router looks the event's target up in it.
            builder.Register<NetworkEntityViews>(
                    resolver => new NetworkEntityViews(
                        resolver.Resolve<GameObjectViewPool>(),
                        resolver.Resolve<NetworkEntityRegistry>(),
                        resolver.Resolve<GameObjectTransformSink>(),
                        viewParent),
                    Lifetime.Singleton)
                .AsSelf()
                .As<IEntityView>()
                .As<IEntityStateView>()
                .As<IEntityPoseView>();

            builder.Register<GameEventRouter>(
                resolver => new GameEventRouter(resolver.Resolve<NetworkEntityRegistry>(), eventRetryFlushes),
                Lifetime.Singleton);

            builder.Register<CameraWorldToScreen>(_ => new CameraWorldToScreen(camera), Lifetime.Singleton)
                .AsSelf()
                .As<IWorldToScreen>();

            // A plain constructor taking the NetworkClient RegisterNetworking registers.
            builder.Register<NetworkClientPresentationSession>(Lifetime.Singleton)
                .AsSelf()
                .As<IPresentationSession>();

            if (projectileKey.IsValid)
            {
                builder.Register<PredictedProjectileViews>(
                    resolver => new PredictedProjectileViews(
                        resolver.Resolve<GameObjectViewPool>(),
                        projectileKey,
                        projectilePredictor ?? resolver.Resolve<ProjectilePredictor>(),
                        projectileParent),
                    Lifetime.Singleton);
            }

            return builder;
        }
    }
}
