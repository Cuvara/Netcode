using System;

namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// Identifies one view prefab: an entity type plus an optional content id. This is the key
    /// of <see cref="IViewPrefabResolver"/> lookups and of every <see cref="GameObjectViewPool"/>
    /// bucket. It is built from the strings that travel on the wire (entity type, content id),
    /// never from a Unity object, so it stays valid across the Unity id changes described in
    /// ADR 0001.
    /// </summary>
    /// <remarks>
    /// Equality and hashing are ordinal. A null or empty content id is normalised to null, so
    /// <c>("npc", "")</c> and <c>("npc", null)</c> are the same key. A <c>default</c> key has no
    /// entity type and is not valid (<see cref="IsValid"/> is false).
    /// </remarks>
    public readonly struct ViewPrefabKey : IEquatable<ViewPrefabKey>
    {
        /// <summary>Entity type, for example <c>"npc"</c>. Never empty on a valid key.</summary>
        public readonly string EntityType;

        /// <summary>Content id within the type, for example <c>"goblin"</c>. Null when there is none.</summary>
        public readonly string ContentId;

        /// <summary>Creates a key. <paramref name="contentId"/> null or empty means no content id.</summary>
        /// <exception cref="ArgumentException"><paramref name="entityType"/> is null or empty.</exception>
        public ViewPrefabKey(string entityType, string contentId = null)
        {
            if (string.IsNullOrEmpty(entityType))
                throw new ArgumentException("Entity type cannot be empty.", nameof(entityType));

            EntityType = entityType;
            ContentId = string.IsNullOrEmpty(contentId) ? null : contentId;
        }

        private ViewPrefabKey(string entityType, string contentId, bool skipValidation)
        {
            EntityType = entityType;
            ContentId = string.IsNullOrEmpty(contentId) ? null : contentId;
        }

        /// <summary>
        /// Builds a key without validating the entity type. Lookup paths use it so unknown or
        /// empty input never throws; the result is invalid when the type is empty.
        /// </summary>
        internal static ViewPrefabKey Unchecked(string entityType, string contentId) =>
            new ViewPrefabKey(entityType, contentId, true);

        /// <summary>Key for a type with no content id.</summary>
        /// <exception cref="ArgumentException"><paramref name="entityType"/> is null or empty.</exception>
        public static ViewPrefabKey ForType(string entityType) => new ViewPrefabKey(entityType);

        /// <summary>True when the entity type is set.</summary>
        public bool IsValid => !string.IsNullOrEmpty(EntityType);

        /// <summary>True when the key carries a content id.</summary>
        public bool HasContent => ContentId != null;

        /// <summary>The same entity type with the content id dropped: the fallback key.</summary>
        public ViewPrefabKey WithoutContent() => new ViewPrefabKey(EntityType, null, true);

        /// <inheritdoc />
        public bool Equals(ViewPrefabKey other) =>
            string.Equals(EntityType, other.EntityType, StringComparison.Ordinal)
            && string.Equals(ContentId, other.ContentId, StringComparison.Ordinal);

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is ViewPrefabKey other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = EntityType != null ? EntityType.GetHashCode() : 0;
                return (hash * 397) ^ (ContentId != null ? ContentId.GetHashCode() : 0);
            }
        }

        /// <summary>Ordinal equality.</summary>
        public static bool operator ==(ViewPrefabKey left, ViewPrefabKey right) => left.Equals(right);

        /// <summary>Ordinal inequality.</summary>
        public static bool operator !=(ViewPrefabKey left, ViewPrefabKey right) => !left.Equals(right);

        /// <summary><c>"type"</c> or <c>"type/content"</c>. Allocates; for diagnostics only.</summary>
        public override string ToString() =>
            ContentId == null ? EntityType ?? string.Empty : EntityType + "/" + ContentId;
    }
}
