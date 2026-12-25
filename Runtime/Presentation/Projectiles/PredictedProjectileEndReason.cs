namespace Cuvara.Netcode.Presentation.Projectiles
{
    /// <summary>Why a held prediction stopped being held.</summary>
    public enum PredictedProjectileEndReason
    {
        /// <summary>
        /// The server's projectile entity took over the shot. The view should continue as that
        /// entity (see the entity id carried with the end callback), not vanish.
        /// </summary>
        HandedOver = 0,

        /// <summary>
        /// The server never confirmed the shot within the prediction's lifetime. The view should
        /// fade or disappear: nothing replaces it.
        /// </summary>
        Unconfirmed = 1,

        /// <summary>The prediction is no longer listed and nothing said why (expired or dropped).</summary>
        Removed = 2,

        /// <summary>The tracker was cleared (session boundary, reconnect, teardown).</summary>
        Reset = 3,
    }
}
