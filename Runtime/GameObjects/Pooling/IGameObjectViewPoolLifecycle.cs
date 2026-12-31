using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// Pool-level host hook, called for every instance a <see cref="GameObjectViewPool"/> hands
    /// out or takes back. Use it for cross-cutting reset that does not belong on the prefab
    /// (layer, material overrides, registering the instance in a host table). Per-prefab reset
    /// belongs in <see cref="IPooledViewReset"/>.
    /// </summary>
    /// <remarks>Main thread only. Do not call back into the pool from a hook.</remarks>
    public interface IGameObjectViewPoolLifecycle
    {
        /// <summary>
        /// The instance was just taken from the pool, positioned and activated, and the
        /// prefab's <see cref="IPooledViewReset"/> hooks have run.
        /// </summary>
        void OnAcquired(ViewPrefabKey key, GameObject instance);

        /// <summary>
        /// The instance is being returned. The prefab's <see cref="IPooledViewReset"/> hooks
        /// have run and the instance is still active; the pool then parks or destroys it.
        /// </summary>
        void OnReleased(ViewPrefabKey key, GameObject instance);
    }
}
