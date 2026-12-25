using System;
using Cuvara.Netcode.View;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// The view a <see cref="WorldViewBinder"/> drives when transforms go through an
    /// <see cref="ITransformSink"/>: positions and facing to the sink, everything else (spawn,
    /// health, action) to an optional inner view.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Routing.</b>
    /// <see cref="Spawn"/> goes to the inner view only.
    /// <see cref="Despawn"/> removes the id from the sink first, then despawns it on the inner view,
    /// so the sink never writes a transform the inner view has already released.
    /// <see cref="IEntityView.SetState"/> (no height) goes to the inner view only, for health: the
    /// binder always follows it with <see cref="IEntityStateView.SetState"/>, which carries the
    /// full position and is the one that writes the sink.
    /// <see cref="SetPose"/> writes the facing to the sink, then hands the pose to the inner view
    /// when it implements <see cref="IEntityPoseView"/>, for the action and its retrigger counter.
    /// </para>
    /// <para>
    /// <b>The inner view must not write transforms itself.</b> The sink is the one transform write
    /// path; an inner view that also positions or rotates the entity makes two writers of one
    /// transform. The inner view is for what is not a transform: spawning and releasing the
    /// visual, health bars, animation.
    /// </para>
    /// </remarks>
    public sealed class TransformSinkView : IEntityView, IEntityStateView, IEntityPoseView
    {
        private readonly ITransformSink _sink;
        private readonly IEntityView _inner;
        private readonly IEntityPoseView _innerPose;

        /// <summary>Creates the view.</summary>
        /// <param name="sink">The transform write path; required.</param>
        /// <param name="inner">The view for spawn, health and action, or null for none.</param>
        /// <exception cref="ArgumentNullException"><paramref name="sink"/> is null.</exception>
        public TransformSinkView(ITransformSink sink, IEntityView inner = null)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _inner = inner;

            // Resolved once, like the binder resolves its optional companions.
            _innerPose = inner as IEntityPoseView;
        }

        /// <summary>The transform write path every position and facing goes to.</summary>
        public ITransformSink Sink => _sink;

        /// <summary>The inner view for spawn, health and action, or null.</summary>
        public IEntityView Inner => _inner;

        /// <summary>Forwards the spawn to the inner view; the sink learns of the transform from its adapter.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="isLocal">Whether this is the local player.</param>
        /// <param name="type">The server's entity kind; never null.</param>
        public void Spawn(string id, bool isLocal, string type) => _inner?.Spawn(id, isLocal, type);

        /// <summary>Removes the id from the sink, then despawns it on the inner view.</summary>
        /// <param name="id">The server entity id.</param>
        public void Despawn(string id)
        {
            _sink.Remove(id);
            _inner?.Despawn(id);
        }

        /// <summary>
        /// The planar state call: forwarded to the inner view for health only, and never written to
        /// the sink, because <see cref="IEntityStateView.SetState"/> follows with the full position.
        /// </summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="x">Wire X; not written here.</param>
        /// <param name="y">Wire Y; not written here.</param>
        /// <param name="hp">Current health.</param>
        /// <param name="maxHp">Maximum health.</param>
        void IEntityView.SetState(string id, float x, float y, int hp, int maxHp) =>
            _inner?.SetState(id, x, y, hp, maxHp);

        /// <summary>The full state call: writes the position, with height, to the sink.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="x">Wire X.</param>
        /// <param name="y">Wire Y.</param>
        /// <param name="z">Wire Z: the height of the entity's feet.</param>
        /// <param name="hp">Current health; delivered to the inner view by the planar call.</param>
        /// <param name="maxHp">Maximum health; delivered to the inner view by the planar call.</param>
        void IEntityStateView.SetState(string id, float x, float y, float z, int hp, int maxHp) =>
            _sink.SetPosition(id, x, y, z);

        /// <summary>Writes the facing to the sink, then hands the pose to the inner view for the action.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="facingBrad">Wire facing; zero means not sent and the sink writes nothing.</param>
        /// <param name="action">The entity's action; <see cref="EntityAction.Unspecified"/> means not sent.</param>
        /// <param name="actionSeq">The action's retrigger counter; zero means not sent.</param>
        public void SetPose(string id, uint facingBrad, EntityAction action, uint actionSeq)
        {
            _sink.SetFacing(id, facingBrad);
            _innerPose?.SetPose(id, facingBrad, action, actionSeq);
        }
    }
}
