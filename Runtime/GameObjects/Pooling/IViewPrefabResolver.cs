using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// Maps an entity type and content id to the view prefab that shows it. The
    /// <see cref="GameObjectViewPool"/> asks its resolver once per acquire; a host can implement
    /// this over <see cref="NetworkPrefabLibrary"/>, Addressables, or a test table.
    /// </summary>
    /// <remarks>
    /// The resolution rule every implementation follows: an exact (type, contentId) match first,
    /// then the (type, no content) fallback, else <c>false</c>. An implementation never throws
    /// for unknown input, and a null or empty <c>entityType</c> returns <c>false</c>. The call
    /// is on the acquire path, so it must not allocate.
    /// </remarks>
    public interface IViewPrefabResolver
    {
        /// <summary>
        /// Finds the prefab for an entity type and content id.
        /// </summary>
        /// <param name="entityType">Entity type. Null or empty returns false.</param>
        /// <param name="contentId">Content id. Null or empty means none; only the type match applies.</param>
        /// <param name="prefab">The prefab on success; null otherwise.</param>
        /// <returns>True when a prefab was found.</returns>
        bool TryResolve(string entityType, string contentId, out GameObject prefab);
    }
}
