using Cuvara.Netcode.Presentation.Projectiles;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Projectiles
{
    /// <summary>
    /// Wire space to Unity space for projectile views. The server's frame is Z-up, so a wire
    /// point <c>(x, y, z)</c> is drawn at Unity <c>(x, z + heightOffset, y)</c>.
    /// </summary>
    /// <remarks>
    /// A projectile's wire position is its centre, so the default offset is 0. Entity views that
    /// go through <see cref="GameObjectTransformSink"/> add its pivot height instead (the pivot of
    /// a character sits above the feet); use the same offset here when the predicted view and the
    /// authoritative view must line up at handover.
    /// </remarks>
    public static class ProjectileSpace
    {
        /// <summary>Wire position to Unity world position.</summary>
        public static Vector3 ToUnity(in Vec3 wire, float heightOffset = 0f) =>
            new Vector3(wire.X, wire.Z + heightOffset, wire.Y);

        /// <summary>
        /// Where to draw a replicated projectile now, in Unity world space: its last reported
        /// position advanced along its replicated velocity by <paramref name="ageSeconds"/>
        /// (see <see cref="ProjectileExtrapolation"/> for the cap).
        /// </summary>
        public static Vector3 Extrapolate(
            in Vec3 position, in Vec3 velocity, float ageSeconds, float heightOffset = 0f)
        {
            var wire = ProjectileExtrapolation.Evaluate(in position, in velocity, ageSeconds);
            return ToUnity(in wire, heightOffset);
        }
    }
}
