namespace Cuvara.Netcode.Presentation.Overlay
{
    /// <summary>
    /// One entity's overlay point for one frame: where its name plate and health bar belong on
    /// the screen, and the health to draw there.
    /// </summary>
    /// <remarks>
    /// A value, copied out of <see cref="OverlayAnchorProvider.Anchors"/>; it does not update
    /// itself. A new one is produced by every <see cref="OverlayAnchorProvider.Refresh"/>.
    /// </remarks>
    public readonly struct OverlayAnchor
    {
        /// <summary>The server entity id.</summary>
        public readonly string Id;

        /// <summary>The server's entity kind (<c>"player"</c>, <c>"mob"</c>, ...); never null.</summary>
        public readonly string Type;

        /// <summary>Whether this is the local player.</summary>
        public readonly bool IsLocal;

        /// <summary>The anchor's X on the screen, in pixels.</summary>
        public readonly float ScreenX;

        /// <summary>The anchor's Y on the screen, in pixels.</summary>
        public readonly float ScreenY;

        /// <summary>
        /// Whether the anchor is inside the screen rectangle, grown by the settings' margin. An
        /// anchor that is not on screen still carries its projected position, so a UI can clamp it
        /// to the edge as an indicator.
        /// </summary>
        public readonly bool OnScreen;

        /// <summary>Current health.</summary>
        public readonly int Hp;

        /// <summary>Maximum health.</summary>
        public readonly int MaxHp;

        /// <summary>Creates an anchor.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="type">The entity kind; null is stored as empty.</param>
        /// <param name="isLocal">Whether this is the local player.</param>
        /// <param name="screenX">Screen X in pixels.</param>
        /// <param name="screenY">Screen Y in pixels.</param>
        /// <param name="onScreen">Whether the point is inside the screen rectangle plus margin.</param>
        /// <param name="hp">Current health.</param>
        /// <param name="maxHp">Maximum health.</param>
        public OverlayAnchor(string id, string type, bool isLocal, float screenX, float screenY, bool onScreen, int hp, int maxHp)
        {
            Id = id;
            Type = type ?? string.Empty;
            IsLocal = isLocal;
            ScreenX = screenX;
            ScreenY = screenY;
            OnScreen = onScreen;
            Hp = hp;
            MaxHp = maxHp;
        }

        /// <summary>
        /// <see cref="Hp"/> over <see cref="MaxHp"/>, clamped to 0..1. Zero when
        /// <see cref="MaxHp"/> is not positive, so an entity that sent no health shows an empty bar
        /// rather than a division by zero or a bar beyond its frame.
        /// </summary>
        public float HealthFraction
        {
            get
            {
                if (MaxHp <= 0)
                {
                    return 0f;
                }

                float fraction = (float)Hp / MaxHp;
                return fraction < 0f ? 0f : (fraction > 1f ? 1f : fraction);
            }
        }
    }
}
