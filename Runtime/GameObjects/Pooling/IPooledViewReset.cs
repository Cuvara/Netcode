namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// Component-level reset hook. Implement it on any MonoBehaviour of a pooled view prefab
    /// (root or child) to clear per-entity state: trails, animator parameters, health bars,
    /// timers. The pool finds the implementations once, when it creates the instance, and calls
    /// them on every acquire and release.
    /// </summary>
    /// <remarks>
    /// Both calls run on the main thread. Do not call back into the pool from a hook. The pool
    /// has no per-call allocation here: it keeps the implementations in an array.
    /// </remarks>
    public interface IPooledViewReset
    {
        /// <summary>
        /// The instance was taken from the pool. It is already positioned, parented and active.
        /// Reset everything the previous entity left behind.
        /// </summary>
        void OnAcquiredFromPool();

        /// <summary>
        /// The instance is going back to the pool. It is still active when this runs; the pool
        /// deactivates and re-parents it afterwards.
        /// </summary>
        void OnReturnedToPool();
    }
}
