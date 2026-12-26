using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// Project asset that maps entity types (and optionally content ids) to view prefabs, with a
    /// prewarm count per entry. It is the default <see cref="IViewPrefabResolver"/> for a
    /// <see cref="GameObjectViewPool"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Resolution.</b> An exact (type, contentId) entry wins; otherwise the (type, no content)
    /// entry is the fallback. The lookup table is built lazily and rebuilt on enable, on
    /// validate and by <see cref="Rebuild"/>. Resolving does not allocate.
    /// </para>
    /// <para>
    /// <b>Duplicates.</b> When two entries have the same key, the first one wins. The later
    /// entries are reported by <see cref="Validate"/>, together with empty entity types, null
    /// prefabs and negative prewarm counts.
    /// </para>
    /// <para>
    /// <b>Editing from code.</b> Use <see cref="Add(Entry)"/>, <see cref="SetEntries"/> or
    /// <see cref="Clear"/>; they rebuild the table. If you change a field of an
    /// <see cref="Entry"/> you already added, call <see cref="Rebuild"/>.
    /// </para>
    /// </remarks>
    [CreateAssetMenu(menuName = "Cuvara/Netcode/Network Prefab Library")]
    public sealed class NetworkPrefabLibrary : ScriptableObject, IViewPrefabResolver
    {
        /// <summary>One row of the library.</summary>
        [Serializable]
        public sealed class Entry
        {
            /// <summary>Entity type this row serves. Required.</summary>
            public string entityType;

            /// <summary>Content id within the type. Empty means the type-wide fallback row.</summary>
            public string contentId;

            /// <summary>View prefab. Required.</summary>
            public GameObject prefab;

            /// <summary>Instances <see cref="GameObjectViewPool.Prewarm(NetworkPrefabLibrary)"/> creates for this row.</summary>
            public int prewarmCount;

            /// <summary>Creates an empty row, for the serializer.</summary>
            public Entry()
            {
            }

            /// <summary>Creates a row.</summary>
            public Entry(string entityType, string contentId, GameObject prefab, int prewarmCount = 0)
            {
                this.entityType = entityType;
                this.contentId = contentId;
                this.prefab = prefab;
                this.prewarmCount = prewarmCount;
            }

            /// <summary>
            /// The key this row serves. Not valid (<see cref="ViewPrefabKey.IsValid"/> false) when
            /// <see cref="entityType"/> is empty.
            /// </summary>
            public ViewPrefabKey Key => ViewPrefabKey.Unchecked(entityType, contentId);
        }

        [SerializeField] private List<Entry> _entries = new List<Entry>();

        private readonly Dictionary<ViewPrefabKey, Entry> _lookup = new Dictionary<ViewPrefabKey, Entry>();
        private bool _dirty = true;

        /// <summary>The rows in authoring order.</summary>
        public IReadOnlyList<Entry> Entries => _entries;

        /// <summary>Number of rows.</summary>
        public int Count => _entries.Count;

        private void OnEnable() => Rebuild();

        private void OnValidate() => Rebuild();

        /// <summary>
        /// Rebuilds the lookup table from the rows. Rows with an empty entity type are left out;
        /// of rows with the same key the first one is kept.
        /// </summary>
        public void Rebuild()
        {
            _lookup.Clear();
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null) continue;
                var key = entry.Key;
                if (!key.IsValid) continue;
                if (!_lookup.ContainsKey(key)) _lookup.Add(key, entry);
            }

            _dirty = false;
        }

        /// <summary>
        /// Resolves a prefab: exact (type, contentId) first, then (type, no content). Returns
        /// false, without throwing, for a null or empty type or an unknown key. A row whose
        /// prefab was destroyed or left empty does not resolve.
        /// </summary>
        public bool TryResolve(string entityType, string contentId, out GameObject prefab)
        {
            prefab = null;
            if (string.IsNullOrEmpty(entityType)) return false;
            if (_dirty) Rebuild();

            if (!string.IsNullOrEmpty(contentId)
                && _lookup.TryGetValue(ViewPrefabKey.Unchecked(entityType, contentId), out var exact)
                && exact.prefab != null)
            {
                prefab = exact.prefab;
                return true;
            }

            if (_lookup.TryGetValue(ViewPrefabKey.Unchecked(entityType, null), out var fallback)
                && fallback.prefab != null)
            {
                prefab = fallback.prefab;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Finds the row stored for exactly this key, with no fallback. Used by the pool to
        /// prewarm only the rows that win a duplicate.
        /// </summary>
        public bool TryGetEntry(ViewPrefabKey key, out Entry entry)
        {
            if (_dirty) Rebuild();
            if (key.IsValid && _lookup.TryGetValue(key, out entry)) return true;
            entry = null;
            return false;
        }

        /// <summary>Appends a row and rebuilds the table.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
        public void Add(Entry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            _entries.Add(entry);
            Rebuild();
        }

        /// <summary>Creates a row, appends it and rebuilds the table.</summary>
        /// <returns>The new row.</returns>
        public Entry Add(string entityType, string contentId, GameObject prefab, int prewarmCount = 0)
        {
            var entry = new Entry(entityType, contentId, prefab, prewarmCount);
            Add(entry);
            return entry;
        }

        /// <summary>Replaces every row and rebuilds the table. Null items are skipped.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
        public void SetEntries(IEnumerable<Entry> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            var copy = new List<Entry>();
            foreach (var entry in entries)
            {
                if (entry != null) copy.Add(entry);
            }

            _entries.Clear();
            _entries.AddRange(copy);
            Rebuild();
        }

        /// <summary>Removes every row.</summary>
        public void Clear()
        {
            _entries.Clear();
            Rebuild();
        }

        /// <summary>
        /// Checks the rows. Adds one message per problem to <paramref name="problems"/> when it
        /// is not null. Reported: empty entity type, null prefab, negative prewarm count and
        /// duplicate keys (the first row wins, the later ones are ignored).
        /// </summary>
        /// <returns>True when there is no problem.</returns>
        public bool Validate(List<string> problems)
        {
            bool ok = true;
            var seen = new Dictionary<ViewPrefabKey, int>();
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null)
                {
                    ok = false;
                    problems?.Add($"Entry {i}: row is null.");
                    continue;
                }

                var key = entry.Key;
                if (!key.IsValid)
                {
                    ok = false;
                    problems?.Add($"Entry {i}: entity type is empty.");
                    continue;
                }

                if (entry.prefab == null)
                {
                    ok = false;
                    problems?.Add($"Entry {i} ({key}): prefab is null.");
                }

                if (entry.prewarmCount < 0)
                {
                    ok = false;
                    problems?.Add($"Entry {i} ({key}): prewarm count {entry.prewarmCount} is negative.");
                }

                if (seen.TryGetValue(key, out var first))
                {
                    ok = false;
                    problems?.Add($"Entry {i} ({key}): duplicate of entry {first}; entry {first} wins.");
                }
                else
                {
                    seen.Add(key, i);
                }
            }

            return ok;
        }
    }
}
