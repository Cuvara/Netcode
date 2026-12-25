namespace Cuvara.Netcode.Presentation.Overlay
{
    /// <summary>
    /// How an <see cref="OverlayAnchorProvider"/> places and culls its anchors.
    /// </summary>
    /// <remarks>
    /// A plain value with working defaults, so <c>default(OverlayAnchorSettings)</c> is not the
    /// intended starting point: use <see cref="Default"/>, or build one with the constructor.
    /// </remarks>
    public readonly struct OverlayAnchorSettings
    {
        /// <summary>The height, in wire Z, added above the entity's feet for the anchor point.</summary>
        public readonly float HeightOffset;

        /// <summary>
        /// How far outside the screen rectangle, in pixels, an anchor still counts as on screen.
        /// A name plate whose point sits just past the edge is still partly visible.
        /// </summary>
        public readonly float ScreenMargin;

        /// <summary>
        /// Whether the local player gets an anchor. The local player is usually shown in the HUD
        /// rather than above the character, so a build that wants no own name plate leaves this off.
        /// </summary>
        public readonly bool IncludeLocal;

        /// <summary>Creates settings.</summary>
        /// <param name="heightOffset">Wire Z added to the feet position.</param>
        /// <param name="screenMargin">Culling margin in pixels; a negative value is treated as zero.</param>
        /// <param name="includeLocal">Whether the local player gets an anchor.</param>
        public OverlayAnchorSettings(float heightOffset, float screenMargin, bool includeLocal)
        {
            HeightOffset = heightOffset;
            ScreenMargin = screenMargin < 0f ? 0f : screenMargin;
            IncludeLocal = includeLocal;
        }

        /// <summary>
        /// A name plate two wire units above the feet, a 32 pixel culling margin, and the local
        /// player included.
        /// </summary>
        public static OverlayAnchorSettings Default => new OverlayAnchorSettings(2f, 32f, true);
    }
}
