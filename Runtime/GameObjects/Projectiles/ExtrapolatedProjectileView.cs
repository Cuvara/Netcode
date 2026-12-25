using Cuvara.Netcode.GameObjects.Pooling;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Projectiles
{
    /// <summary>
    /// Draws an authoritative (server-replicated) projectile between snapshots: put it on the
    /// projectile view prefab and call <see cref="Apply"/> each frame with the last reported
    /// position, the replicated velocity and the time since that report.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The entity view hooks of this package (<c>NetworkEntity</c>, the transform sink) carry
    /// position but not velocity, and the transform sink writes an interpolated position, which
    /// draws a projectile an interpolation delay behind its real path. This component is
    /// therefore a plain helper the game feeds from its own snapshot read, not an automatic hook:
    /// the game stops using the transform sink for the projectile type and calls
    /// <see cref="Apply"/> instead.
    /// </para>
    /// <para>
    /// Pool-safe: <see cref="OnReturnedToPool"/> forgets the last wire position.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class ExtrapolatedProjectileView : MonoBehaviour, IPooledViewReset
    {
        [Tooltip("Added to the wire height. Match the transform sink's pivot height when the predicted view hands over to this one.")]
        [SerializeField]
        private float heightOffset;

        /// <summary>The wire position <see cref="Apply"/> last extrapolated from.</summary>
        public Vec3 LastWirePosition { get; private set; }

        /// <summary>True once <see cref="Apply"/> ran since the view was last acquired.</summary>
        public bool HasPosition { get; private set; }

        /// <summary>Height added to the wire height.</summary>
        public float HeightOffset
        {
            get => heightOffset;
            set => heightOffset = value;
        }

        /// <summary>
        /// Moves this object to the extrapolated position. Returns that position in Unity world space.
        /// </summary>
        public Vector3 Apply(in Vec3 position, in Vec3 velocity, float ageSeconds)
        {
            var world = ProjectileSpace.Extrapolate(in position, in velocity, ageSeconds, heightOffset);
            transform.position = world;
            LastWirePosition = position;
            HasPosition = true;
            return world;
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
