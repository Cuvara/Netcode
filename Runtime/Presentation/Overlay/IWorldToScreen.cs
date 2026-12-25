namespace Cuvara.Netcode.Presentation.Overlay
{
    /// <summary>
    /// The projector seam of the overlay: turns a point in the server's wire space into a point on
    /// the screen. The engine adapter implements it over its camera; the core never names a camera.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Wire space in.</b> Arguments are in the server's Z-up frame, exactly as
    /// <see cref="ITransformSink"/> takes them: X and Y are the ground plane, Z is height. The
    /// adapter maps them to its own space (the GameObjects adapter maps to Unity as
    /// <c>(x, z, y)</c>), so no caller converts axes.
    /// </para>
    /// <para>
    /// <b>Screen space out.</b> Pixels, origin at the bottom-left, Y up, which is what a Unity
    /// camera returns. The core only compares the result against <see cref="ScreenWidth"/> and
    /// <see cref="ScreenHeight"/>; it never flips an axis, so an adapter with another origin only
    /// has to keep the two consistent.
    /// </para>
    /// </remarks>
    public interface IWorldToScreen
    {
        /// <summary>The width of the screen rectangle, in pixels.</summary>
        float ScreenWidth { get; }

        /// <summary>The height of the screen rectangle, in pixels.</summary>
        float ScreenHeight { get; }

        /// <summary>Projects a wire-space point onto the screen.</summary>
        /// <param name="x">Wire X (ground plane).</param>
        /// <param name="y">Wire Y (ground plane).</param>
        /// <param name="z">Wire Z: height.</param>
        /// <param name="screenX">The projected X in pixels; undefined when the call returns false.</param>
        /// <param name="screenY">The projected Y in pixels; undefined when the call returns false.</param>
        /// <returns>
        /// False when the point is behind the camera or otherwise cannot be projected. A point that
        /// projects outside the screen rectangle still returns true; the provider flags it.
        /// </returns>
        bool TryProject(float x, float y, float z, out float screenX, out float screenY);
    }
}
