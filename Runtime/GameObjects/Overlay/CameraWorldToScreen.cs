using Cuvara.Netcode.Presentation.Overlay;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Overlay
{
    /// <summary>
    /// The GameObject <see cref="IWorldToScreen"/>: projects a wire-space point through a
    /// <see cref="UnityEngine.Camera"/>. Wire space comes in, Unity space is projected.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server's frame is Z-up, so wire <c>(x, y, z)</c> maps to Unity <c>(x, z, y)</c>, the
    /// same mapping as <see cref="GameObjectTransformSink"/>. The caller passes the point it wants
    /// projected (for a nameplate, the anchor above the head); no pivot height is added here.
    /// </para>
    /// <para>
    /// Screen space is the camera's own: pixels, origin at the bottom-left. The size is the
    /// camera's pixel rectangle, so a camera with a partial viewport reports that rectangle.
    /// </para>
    /// </remarks>
    public sealed class CameraWorldToScreen : IWorldToScreen
    {
        /// <summary>Creates a projector over <paramref name="camera"/>; the camera may be null and set later.</summary>
        public CameraWorldToScreen(Camera camera = null)
        {
            Camera = camera;
        }

        /// <summary>The camera to project through. While null or destroyed, nothing projects.</summary>
        public Camera Camera { get; set; }

        /// <inheritdoc />
        public float ScreenWidth => Camera != null ? Camera.pixelWidth : 0f;

        /// <inheritdoc />
        public float ScreenHeight => Camera != null ? Camera.pixelHeight : 0f;

        /// <inheritdoc />
        /// <remarks>False when the camera is null or destroyed, or when the point is behind it.</remarks>
        public bool TryProject(float x, float y, float z, out float screenX, out float screenY)
        {
            screenX = 0f;
            screenY = 0f;
            var camera = Camera;
            if (camera == null)
            {
                return false;
            }

            Vector3 screen = camera.WorldToScreenPoint(new Vector3(x, z, y));
            if (screen.z <= 0f)
            {
                return false;
            }

            screenX = screen.x;
            screenY = screen.y;
            return true;
        }
    }
}
