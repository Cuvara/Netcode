using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Presentation.Overlay;
using Cuvara.Netcode.View;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Overlay
{
    /// <summary>
    /// Thin shell that owns the engine-free <see cref="OverlayAnchorProvider"/> and refreshes it
    /// once per frame through a <see cref="CameraWorldToScreen"/>. The projection and culling live
    /// in the provider, not here.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Provider"/> is an <see cref="ITransformSink"/> and an <see cref="IEntityView"/>:
    /// hand it to the binder in place of the real sink and view so it sees every spawn and move, and
    /// call <see cref="Initialize"/> first when the real ones must be forwarded to. It is created in
    /// <c>Awake</c> with nothing to forward to, so it is never null.
    /// </para>
    /// <para>
    /// It runs in <c>LateUpdate</c>, after <see cref="CameraFollowRig"/> moved the camera.
    /// </para>
    /// <para>
    /// <b>Inspector settings apply when the provider is created.</b> The height offset, screen
    /// margin and include-local flag are read in <c>Awake</c> (and again in
    /// <see cref="Initialize"/>), not every frame: changing them later has no effect until
    /// <see cref="Initialize"/> creates a new provider. The camera is the exception and is resolved
    /// each frame.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(ExecutionOrder)]
    public sealed class OverlayAnchorDriver : MonoBehaviour
    {
        /// <summary>Script execution order; later than <see cref="CameraFollowRig.ExecutionOrder"/>.</summary>
        public const int ExecutionOrder = 200;

        [SerializeField]
        private Camera targetCamera;

        [SerializeField]
        private float heightOffset = 2f;

        [SerializeField]
        private float screenMargin = 32f;

        [SerializeField]
        private bool includeLocal = true;

        private readonly CameraWorldToScreen _projector = new CameraWorldToScreen();
        private OverlayAnchorProvider _provider;

        /// <summary>The camera to project through. Null falls back to <c>Camera.main</c>.</summary>
        public Camera TargetCamera
        {
            get => targetCamera;
            set => targetCamera = value;
        }

        /// <summary>The provider; never null once the component is awake.</summary>
        public OverlayAnchorProvider Provider => _provider ?? (_provider = CreateProvider(null, null));

        /// <summary>
        /// Replaces the provider with one that forwards every sink and view call to
        /// <paramref name="innerSink"/> and <paramref name="innerView"/>. Call it before the binder is
        /// built: the old provider and the entities it tracked are dropped.
        /// </summary>
        public void Initialize(ITransformSink innerSink, IEntityView innerView = null) =>
            _provider = CreateProvider(innerSink, innerView);

        private void Awake() => _ = Provider;

        private void LateUpdate()
        {
            if (_provider == null)
            {
                return;
            }

            _projector.Camera = targetCamera != null ? targetCamera : Camera.main;
            _provider.Refresh();
        }

        private OverlayAnchorProvider CreateProvider(ITransformSink innerSink, IEntityView innerView) =>
            new OverlayAnchorProvider(
                _projector,
                new OverlayAnchorSettings(heightOffset, screenMargin, includeLocal),
                innerSink,
                innerView);
    }
}
