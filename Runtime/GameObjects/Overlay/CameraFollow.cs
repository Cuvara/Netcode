using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Overlay
{
    /// <summary>
    /// Plain-C# camera follow: keeps a position at a world offset from a target, eased with a
    /// frame-rate independent exponential. It owns no engine object, so it is tested in EditMode
    /// and any component can drive it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each <see cref="Step"/> moves the current position the fraction <c>1 - exp(-Sharpness * dt)</c>
    /// of the way to <c>target + Offset</c>. Two steps of <c>dt / 2</c> land on the same point as one
    /// step of <c>dt</c> for a fixed target, so the frame rate does not change the feel.
    /// </para>
    /// <para>
    /// The first <see cref="Step"/>, and the first one after <see cref="Snap"/>, jumps straight to
    /// the goal instead of easing: a camera must not fly across the map when it starts or when its
    /// target teleports (a new session, a transfer).
    /// </para>
    /// </remarks>
    public sealed class CameraFollow
    {
        private const float LookAtEpsilonSqr = 1e-8f;

        private Vector3 _position;
        private Quaternion _rotation = Quaternion.identity;
        private bool _needsSnap = true;

        /// <summary>World offset from the target to the camera position.</summary>
        public Vector3 Offset { get; set; }

        /// <summary>
        /// Ease rate in 1/seconds; higher is tighter. Zero or less turns easing off: the position
        /// always sits on the goal.
        /// </summary>
        public float Sharpness { get; set; }

        /// <summary>When true, <see cref="Rotation"/> looks at the target. When false it stays identity.</summary>
        public bool LookAtTarget { get; set; }

        /// <summary>The current position, as of the last <see cref="Step"/>.</summary>
        public Vector3 Position => _position;

        /// <summary>
        /// The current rotation, as of the last <see cref="Step"/>. It is identity unless
        /// <see cref="LookAtTarget"/> is set and the target is not at the position.
        /// </summary>
        public Quaternion Rotation => _rotation;

        /// <summary>True until the first <see cref="Step"/>, and again after <see cref="Snap"/>.</summary>
        public bool SnapPending => _needsSnap;

        /// <summary>Creates a follow with the given offset and ease rate.</summary>
        public CameraFollow(Vector3 offset, float sharpness, bool lookAtTarget = false)
        {
            Offset = offset;
            Sharpness = sharpness;
            LookAtTarget = lookAtTarget;
        }

        /// <summary>Makes the next <see cref="Step"/> jump to the goal instead of easing.</summary>
        public void Snap() => _needsSnap = true;

        /// <summary>
        /// Advances the follow by <paramref name="deltaSeconds"/> toward <paramref name="target"/>.
        /// A zero or negative delta does not ease; the very first step still snaps.
        /// </summary>
        /// <returns>The new position.</returns>
        public Vector3 Step(Vector3 target, float deltaSeconds)
        {
            Vector3 goal = target + Offset;
            if (_needsSnap || Sharpness <= 0f)
            {
                _position = goal;
                _needsSnap = false;
            }
            else if (deltaSeconds > 0f)
            {
                float t = 1f - Mathf.Exp(-Sharpness * deltaSeconds);
                _position = Vector3.Lerp(_position, goal, t);
            }

            _rotation = ComputeRotation(target);
            return _position;
        }

        private Quaternion ComputeRotation(Vector3 target)
        {
            if (!LookAtTarget)
            {
                return Quaternion.identity;
            }

            Vector3 toTarget = target - _position;
            return toTarget.sqrMagnitude > LookAtEpsilonSqr
                ? Quaternion.LookRotation(toTarget)
                : _rotation;
        }
    }
}
