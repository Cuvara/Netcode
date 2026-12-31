using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Overlay
{
    /// <summary>
    /// Thin shell that drives a <see cref="CameraFollow"/> on its own transform once per frame.
    /// Put it on the camera and set the target to the local player's transform. The easing lives in
    /// <see cref="CameraFollow"/>, not here.
    /// </summary>
    /// <remarks>
    /// It runs in <c>LateUpdate</c>, after the presenter's <c>Update</c> moved the target, and
    /// before <see cref="OverlayAnchorDriver"/>, so the anchors are projected through the camera's
    /// final position. Time is unscaled, like the presenter's, so a paused game does not freeze it.
    /// </remarks>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(ExecutionOrder)]
    public sealed class CameraFollowRig : MonoBehaviour
    {
        /// <summary>Script execution order; earlier than <see cref="OverlayAnchorDriver.ExecutionOrder"/>.</summary>
        public const int ExecutionOrder = 100;

        [SerializeField]
        private Transform target;

        [SerializeField]
        private Vector3 offset = new Vector3(0f, 8f, -8f);

        [SerializeField]
        private float sharpness = 10f;

        [SerializeField]
        private bool lookAtTarget = true;

        private CameraFollow _follow;

        /// <summary>The transform to follow. Changing it snaps the camera to the new target.</summary>
        public Transform Target
        {
            get => target;
            set
            {
                if (target != value)
                {
                    target = value;
                    Follow.Snap();
                }
            }
        }

        /// <summary>The follow math; its settings are synced from the inspector fields each frame.</summary>
        public CameraFollow Follow => _follow ?? (_follow = new CameraFollow(offset, sharpness, lookAtTarget));

        /// <summary>World offset from the target to the camera.</summary>
        public Vector3 Offset
        {
            get => offset;
            set => offset = value;
        }

        /// <summary>Ease rate in 1/seconds; zero or less turns easing off.</summary>
        public float Sharpness
        {
            get => sharpness;
            set => sharpness = value;
        }

        /// <summary>Whether the camera rotates to look at the target.</summary>
        public bool LookAtTarget
        {
            get => lookAtTarget;
            set => lookAtTarget = value;
        }

        /// <summary>Makes the next frame jump to the goal instead of easing.</summary>
        public void Snap() => Follow.Snap();

        private void OnEnable() => Follow.Snap();

        private void LateUpdate()
        {
            if (target == null)
            {
                return;
            }

            var follow = Follow;
            follow.Offset = offset;
            follow.Sharpness = sharpness;
            follow.LookAtTarget = lookAtTarget;

            Vector3 position = follow.Step(target.position, Time.unscaledDeltaTime);
            if (lookAtTarget)
            {
                transform.SetPositionAndRotation(position, follow.Rotation);
            }
            else
            {
                transform.position = position;
            }
        }
    }
}
