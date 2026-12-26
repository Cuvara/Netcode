using System;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Presentation.Projectiles;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Projectiles
{
    /// <summary>
    /// Draws an authoritative (server-replicated) projectile between snapshots: put it on the
    /// projectile view prefab and call <see cref="Apply"/> after the binder each frame with the
    /// last reported position, the replicated velocity and the time since that report.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The entity view hooks of this package (<c>NetworkEntity</c>, the transform sink) carry
    /// position but not velocity, and the transform sink writes an interpolated position, which
    /// draws a projectile an interpolation delay behind its real path. This component is
    /// therefore a plain helper the game feeds from its own snapshot read, not an automatic hook:
    /// the game calls <see cref="Apply"/> with the same sink and the registered server entity id.
    /// The extrapolated wire position goes through that sink, which still owns the axis mapping,
    /// pivot height and facing. Keep the id registered so binder-facing updates continue to work.
    /// </para>
    /// <para>
    /// Pool-safe: <see cref="OnReturnedToPool"/> forgets the last wire position.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class ExtrapolatedProjectileView : MonoBehaviour, IPooledViewReset
    {
        /// <summary>The wire position <see cref="Apply"/> last extrapolated from.</summary>
        public Vec3 LastWirePosition { get; private set; }

        /// <summary>True once <see cref="Apply"/> ran since the view was last acquired.</summary>
        public bool HasPosition { get; private set; }

        /// <summary>
        /// Sends the extrapolated wire position to the presentation sink and returns it. Does not
        /// write this component's transform; the sink routes the write by server entity id.
        /// </summary>
        public Vec3 Apply(ITransformSink sink, string id, in Vec3 position, in Vec3 velocity, float ageSeconds)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            var wire = ProjectileExtrapolation.Evaluate(in position, in velocity, ageSeconds);
            sink.SetPosition(id, wire.X, wire.Y, wire.Z);
            LastWirePosition = position;
            HasPosition = true;
            return wire;
        }

        /// <inheritdoc />
        public void OnAcquiredFromPool()
        {
        }

        /// <inheritdoc />
        public void OnReturnedToPool()
        {
            LastWirePosition = default;
            HasPosition = false;
        }
    }
}
