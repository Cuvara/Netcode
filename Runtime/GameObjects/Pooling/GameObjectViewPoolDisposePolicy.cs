namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// What <see cref="GameObjectViewPool.Dispose"/> does with instances that are still
    /// acquired (handed out and not yet released).
    /// </summary>
    public enum GameObjectViewPoolDisposePolicy
    {
        /// <summary>Destroy the instance with the pool. The default.</summary>
        Destroy = 0,

        /// <summary>
        /// Leave the instance alive and hand it to the host. The pool drops its ownership
        /// record, so a later release of that instance counts as foreign and does nothing.
        /// </summary>
        Detach = 1,
    }
}
