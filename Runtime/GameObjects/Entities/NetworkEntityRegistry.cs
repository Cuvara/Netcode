using System;
using System.Collections.Generic;

namespace Cuvara.Netcode.GameObjects.Entities
{
    /// <summary>
    /// Server entity id to live <see cref="NetworkEntity"/>. This is how a game event addressed
    /// by id finds the GameObject that shows that entity.
    /// </summary>
    /// <remarks>
    /// The key is the server entity id and nothing else, compared ordinally. Never key on
    /// <c>GetInstanceID</c> or an object hash: a pooled view is reused by a different entity
    /// after a despawn, so an object identity says nothing about which entity an event meant.
    /// </remarks>
    public sealed class NetworkEntityRegistry
    {
        private readonly Dictionary<string, NetworkEntity> _entities =
            new Dictionary<string, NetworkEntity>(StringComparer.Ordinal);

        /// <summary>Number of registered entities.</summary>
        public int Count => _entities.Count;

        /// <summary>
        /// Registers <paramref name="entity"/> under its current <see cref="NetworkEntity.Id"/>.
        /// A second registration of the same id replaces the first.
        /// </summary>
        /// <returns>False, and nothing changes, for a null entity or an entity with no id.</returns>
        public bool Register(NetworkEntity entity)
        {
            if (entity == null || string.IsNullOrEmpty(entity.Id))
            {
                return false;
            }

            _entities[entity.Id] = entity;
            return true;
        }

        /// <summary>Removes <paramref name="id"/>. Unknown, null and empty ids are ignored.</summary>
        /// <returns>True when an entry was removed.</returns>
        public bool Unregister(string id) => !string.IsNullOrEmpty(id) && _entities.Remove(id);

        /// <summary>
        /// Looks up the entity for <paramref name="id"/>.
        /// </summary>
        /// <returns>
        /// False for a null or empty id, an unknown id, or an entry whose GameObject was destroyed
        /// without a despawn. The dead entry is left for <see cref="Unregister"/> or
        /// <see cref="Clear"/>; a lookup does not mutate.
        /// </returns>
        public bool TryGet(string id, out NetworkEntity entity)
        {
            entity = null;
            if (string.IsNullOrEmpty(id) || !_entities.TryGetValue(id, out var found))
            {
                return false;
            }

            // Unity null: a destroyed component compares equal to null but is not a null reference.
            if (found == null)
            {
                return false;
            }

            entity = found;
            return true;
        }

        /// <summary>Forgets every entry. The entities themselves are not touched.</summary>
        public void Clear() => _entities.Clear();
    }
}
