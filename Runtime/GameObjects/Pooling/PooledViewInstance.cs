using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// Ownership record the <see cref="GameObjectViewPool"/> adds to the root of every instance
    /// it creates. It holds the owning pool, the key, the registration generation, the acquired
    /// flag and the cached <see cref="IPooledViewReset"/> hooks.
    /// </summary>
    /// <remarks>
    /// Per ADR 0001 rule 4 the pool never keys a dictionary by a Unity object. Identity of a
    /// pooled instance is this component: <c>TryGetComponent</c> on the instance, then compare
    /// <see cref="Owner"/>. Renaming, re-parenting or deactivating the object changes nothing.
    /// None of the fields is serialized, so cloning an instance yields a record with no owner.
    /// </remarks>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    internal sealed class PooledViewInstance : MonoBehaviour
    {
        private static readonly IPooledViewReset[] NoHooks = new IPooledViewReset[0];

        /// <summary>The pool that created and tracks this instance; null once untracked.</summary>
        internal GameObjectViewPool Owner;

        /// <summary>Key the instance was created for.</summary>
        internal ViewPrefabKey Key;

        /// <summary>Registration generation of the prefab this instance was made from.</summary>
        internal int Generation;

        /// <summary>True while handed out; false while parked in the pool.</summary>
        internal bool Acquired;

        /// <summary>Position in the pool's tracking list, for O(1) removal. -1 when untracked.</summary>
        internal int TrackIndex = -1;

        /// <summary>Reset hooks found once at creation, root and children, including inactive ones.</summary>
        internal IPooledViewReset[] Hooks = NoHooks;

        /// <summary>Finds the reset hooks. Allocates once per instance, at creation.</summary>
        internal void CacheHooks()
        {
            var found = GetComponentsInChildren<IPooledViewReset>(true);
            Hooks = found.Length == 0 ? NoHooks : found;
        }
    }
}
