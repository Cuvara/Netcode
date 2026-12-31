using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling
{
    /// <summary>
    /// GameObject view pool keyed by <see cref="ViewPrefabKey"/>. Acquire reactivates a pooled
    /// instance; release deactivates and parks it. After <see cref="Prewarm(ViewPrefabKey, int)"/>
    /// the steady state makes no <c>Object.Instantiate</c> call and allocates nothing per
    /// acquire or release.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This class mirrors the policies of <c>PooledViewAssetProvider</c> in <c>com.cuvara.dots</c>
    /// without referencing it, so the GameObject path has no Entities dependency. An RPG MMO
    /// spawns and despawns hundreds of views per minute as entities enter and leave the area of
    /// interest; with pooling each churn cycle is <c>SetActive(true)</c> plus
    /// <c>SetActive(false)</c> instead of an Instantiate and Destroy pair.
    /// </para>
    /// <para>
    /// <b>Prefabs are resolved, not loaded.</b> The pool asks its <see cref="IViewPrefabResolver"/>
    /// once per <see cref="Acquire"/> or <see cref="Prewarm(ViewPrefabKey, int)"/>. It never
    /// touches Addressables or Resources. If the resolver returns a different prefab for a key
    /// than before, the key's pooled instances are destroyed (they would show the old prefab) and
    /// the key's generation increases. Instances of the old prefab that are still acquired keep
    /// running and are destroyed instead of pooled when released.
    /// </para>
    /// <para>
    /// <b>Ownership.</b> Every instance the pool creates gets a <c>PooledViewInstance</c>
    /// component on its root. The pool finds ownership with <c>TryGetComponent</c> and compares
    /// the owner; it never keys a dictionary by a Unity object (ADR 0001, identity rule). Only
    /// instances the pool created are ever deactivated, re-parented or destroyed by it. The pool
    /// root is owned only when the pool created it (<c>poolRoot == null</c>); a caller-supplied
    /// root is never destroyed, only emptied of the pool's own instances.
    /// </para>
    /// <para>
    /// <b>Return policies.</b> Releasing an instance that is already pooled is ignored and
    /// counted in <see cref="DuplicateReleaseCount"/>. Releasing an instance this pool did not
    /// create is ignored and counted in <see cref="ForeignReleaseCount"/>. Releasing after
    /// <see cref="Dispose"/> is a no-op. Releasing an instance that was destroyed externally is
    /// ignored (the pool cannot identify it); <see cref="SweepDestroyed"/> reconciles it.
    /// </para>
    /// <para>
    /// <b>Pool cap versus admission budget.</b> <c>maxPoolSize</c> bounds the inactive instances
    /// kept per key; a release beyond it destroys the instance. <c>maxActivePerKey</c> bounds the
    /// acquired instances per key; with 0 (the default) the pool instantiates as many views as
    /// callers ask for. When the budget is full, <see cref="Acquire"/> returns null and
    /// <see cref="AdmissionRejectedCount"/> increases.
    /// </para>
    /// <para>
    /// <b>Hooks.</b> On acquire the pool calls <see cref="IPooledViewReset.OnAcquiredFromPool"/>
    /// on each cached component, then <see cref="IGameObjectViewPoolLifecycle.OnAcquired"/>. On
    /// release it calls <see cref="IPooledViewReset.OnReturnedToPool"/>, then
    /// <see cref="IGameObjectViewPoolLifecycle.OnReleased"/>. A prefab that is active when
    /// instantiated runs its <c>Awake</c> and <c>OnEnable</c> at creation, before the pool
    /// deactivates it.
    /// </para>
    /// <para>Not thread-safe. Main thread only, like every Unity object operation.</para>
    /// </remarks>
    public sealed class GameObjectViewPool : IDisposable
    {
        /// <summary>Everything the pool knows about one key.</summary>
        private sealed class KeyState
        {
            public GameObject Prefab;

            /// <summary>Increases each time the resolver returns a different prefab for the key.</summary>
            public int Generation;

            /// <summary>Parked instances, used as a stack: the most recently released is reused first.</summary>
            public readonly List<PooledViewInstance> Pool = new List<PooledViewInstance>();

            public int Active;
        }

        private readonly IViewPrefabResolver _resolver;
        private readonly Transform _poolRoot;
        private readonly bool _ownsPoolRoot;
        private readonly int _maxPoolSize;
        private readonly int _maxActivePerKey;
        private readonly IGameObjectViewPoolLifecycle _lifecycle;
        private readonly GameObjectViewPoolDisposePolicy _disposePolicy;

        private readonly Dictionary<ViewPrefabKey, KeyState> _states = new Dictionary<ViewPrefabKey, KeyState>();

        /// <summary>Every instance the pool created and still tracks, acquired or parked.</summary>
        private readonly List<PooledViewInstance> _all = new List<PooledViewInstance>();

        private int _activeCount;
        private bool _disposed;

        /// <summary>Creates a pool.</summary>
        /// <param name="resolver">Maps keys to prefabs. Required.</param>
        /// <param name="poolRoot">
        /// Parent for deactivated instances. If null, a hidden root is created and owned by the
        /// pool; it is destroyed on <see cref="Dispose"/>. A supplied root is caller-owned and
        /// survives <see cref="Dispose"/>.
        /// </param>
        /// <param name="maxPoolSize">
        /// Maximum parked (inactive) instances per key, at least 1. A release beyond it destroys
        /// the instance. Does not bound acquired instances; see <paramref name="maxActivePerKey"/>.
        /// </param>
        /// <param name="lifecycle">Optional host hook called on every acquire and release.</param>
        /// <param name="disposePolicy">What <see cref="Dispose"/> does with instances still acquired.</param>
        /// <param name="maxActivePerKey">
        /// Admission budget: maximum acquired instances per key, 0 for unlimited. When reached,
        /// <see cref="Acquire"/> returns null and <see cref="AdmissionRejectedCount"/> increases.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="resolver"/> is null.</exception>
        public GameObjectViewPool(
            IViewPrefabResolver resolver,
            Transform poolRoot = null,
            int maxPoolSize = 64,
            IGameObjectViewPoolLifecycle lifecycle = null,
            GameObjectViewPoolDisposePolicy disposePolicy = GameObjectViewPoolDisposePolicy.Destroy,
            int maxActivePerKey = 0)
        {
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
            _maxPoolSize = Math.Max(1, maxPoolSize);
            _maxActivePerKey = Math.Max(0, maxActivePerKey);
            _lifecycle = lifecycle;
            _disposePolicy = disposePolicy;

            if (poolRoot != null)
            {
                _poolRoot = poolRoot;
                _ownsPoolRoot = false;
            }
            else
            {
                var go = new GameObject("[GameObjectViewPool]");
                go.SetActive(false);
                if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(go);
                _poolRoot = go.transform;
                _ownsPoolRoot = true;
            }
        }

        /// <summary>Total active (acquired) instances across all keys.</summary>
        public int ActiveCount => _activeCount;

        /// <summary>Total parked (inactive, ready to reuse) instances across all keys.</summary>
        public int PooledCount
        {
            get
            {
                int count = 0;
                foreach (var state in _states.Values) count += state.Pool.Count;
                return count;
            }
        }

        /// <summary>
        /// Every instance the pool tracks: acquired plus parked. Instances destroyed externally
        /// stay counted until they are met on acquire or <see cref="SweepDestroyed"/> runs.
        /// </summary>
        public int TotalInstanceCount => _all.Count;

        /// <summary>
        /// Total <c>Object.Instantiate</c> calls this pool made. The steady-state metric: after
        /// prewarm it must not change while views churn within the prewarmed size.
        /// </summary>
        public int InstantiateCount { get; private set; }

        /// <summary>Instances this pool destroyed: over the pool cap, stale prefab, or dispose.</summary>
        public int DestroyCount { get; private set; }

        /// <summary>Releases of an instance that was already parked. Each was ignored.</summary>
        public int DuplicateReleaseCount { get; private set; }

        /// <summary>Releases of an instance this pool did not create. Each was left untouched.</summary>
        public int ForeignReleaseCount { get; private set; }

        /// <summary>Acquires refused because the key's admission budget was full.</summary>
        public int AdmissionRejectedCount { get; private set; }

        /// <summary>Acquires and prewarms refused because the resolver had no prefab for the key.</summary>
        public int UnresolvedCount { get; private set; }

        /// <summary>Tracked instances found destroyed externally and dropped from tracking.</summary>
        public int ExternallyDestroyedCount { get; private set; }

        /// <summary>True once <see cref="Dispose"/> has run.</summary>
        public bool IsDisposed => _disposed;

        /// <summary>True when the pool created its own root and destroys it on dispose.</summary>
        public bool OwnsPoolRoot => _ownsPoolRoot;

        /// <summary>The transform parked instances live under. Null after dispose of an owned root.</summary>
        public Transform PoolRoot => _poolRoot;

        /// <summary>Admission budget per key; 0 means unlimited.</summary>
        public int MaxActivePerKey => _maxActivePerKey;

        /// <summary>Parked-instance cap per key.</summary>
        public int MaxPoolSize => _maxPoolSize;

        /// <summary>
        /// Tops the key's pool up to <paramref name="count"/> parked instances (at most
        /// <see cref="MaxPoolSize"/>, because a larger pool would shrink back on release).
        /// </summary>
        /// <returns>Instances created; 0 when the pool already holds enough or the key does not resolve.</returns>
        /// <exception cref="ObjectDisposedException">The pool is disposed.</exception>
        public int Prewarm(ViewPrefabKey key, int count)
        {
            ThrowIfDisposed();
            if (!TryGetState(key, out var state)) return 0;

            int target = Math.Min(count, _maxPoolSize);
            int created = 0;
            while (state.Pool.Count < target)
            {
                var record = CreateInstance(key, state);
                Park(record, state);
                created++;
            }

            return created;
        }

        /// <summary>
        /// Prewarms every row of <paramref name="library"/> with its <c>prewarmCount</c>. Keys are
        /// resolved through this pool's resolver, which is normally the same library. Duplicate
        /// rows that lose to an earlier row are skipped.
        /// </summary>
        /// <returns>Instances created.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="library"/> is null.</exception>
        /// <exception cref="ObjectDisposedException">The pool is disposed.</exception>
        public int Prewarm(NetworkPrefabLibrary library)
        {
            ThrowIfDisposed();
            if (library == null) throw new ArgumentNullException(nameof(library));

            int created = 0;
            var entries = library.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null || entry.prewarmCount <= 0) continue;

                var key = entry.Key;
                if (!library.TryGetEntry(key, out var winner) || !ReferenceEquals(winner, entry)) continue;
                created += Prewarm(key, entry.prewarmCount);
            }

            return created;
        }

        /// <summary>
        /// Takes an instance for <paramref name="key"/>: a parked one when available, else a new
        /// one. The instance is parented under <paramref name="parent"/> (null for the scene
        /// root), positioned, activated, and its reset hooks have run.
        /// </summary>
        /// <returns>
        /// The instance, or null when the key does not resolve or the admission budget is full.
        /// </returns>
        /// <exception cref="ObjectDisposedException">The pool is disposed.</exception>
        public GameObject Acquire(ViewPrefabKey key, Vector3 position, Quaternion rotation, Transform parent = null)
        {
            ThrowIfDisposed();
            if (!TryGetState(key, out var state)) return null;

            if (_maxActivePerKey > 0 && state.Active >= _maxActivePerKey)
            {
                AdmissionRejectedCount++;
                return null;
            }

            PooledViewInstance record = null;
            var pool = state.Pool;
            while (pool.Count > 0)
            {
                int last = pool.Count - 1;
                var candidate = pool[last];
                pool.RemoveAt(last);

                if (candidate == null)
                {
                    // Destroyed while parked. Drop its tracking; the C# object is still readable.
                    Untrack(candidate);
                    ExternallyDestroyedCount++;
                    continue;
                }

                record = candidate;
                break;
            }

            if (record == null) record = CreateInstance(key, state);

            record.Acquired = true;
            state.Active++;
            _activeCount++;

            var instance = record.gameObject;
            var t = instance.transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(position, rotation);
            instance.SetActive(true);

            RunAcquiredHooks(record);
            _lifecycle?.OnAcquired(key, instance);
            return instance;
        }

        /// <summary>
        /// Returns an acquired instance. It is parked if the key's pool has room and its prefab is
        /// current; otherwise it is destroyed. Instances this pool did not create, instances
        /// already parked and null or destroyed objects are ignored. A no-op after
        /// <see cref="Dispose"/>.
        /// </summary>
        /// <returns>True when an acquired instance was taken back; false when the call was ignored.</returns>
        public bool Release(GameObject instance)
        {
            if (_disposed) return false;
            // Reference-null and Unity-null (destroyed) alike: a destroyed object has no
            // component to read, so there is nothing to identify. SweepDestroyed reconciles it.
            if (instance == null) return false;

            if (!instance.TryGetComponent(out PooledViewInstance record) || record.Owner != this)
            {
                // Not ours. Never deactivate, re-parent or destroy something we did not create.
                ForeignReleaseCount++;
                return false;
            }

            if (!record.Acquired)
            {
                // Already parked. Pushing again would let two later acquires share one object.
                DuplicateReleaseCount++;
                return false;
            }

            // Bookkeeping first, so the state is consistent whatever happens to the object below.
            record.Acquired = false;
            _activeCount--;
            _states.TryGetValue(record.Key, out var state);
            if (state != null && state.Active > 0) state.Active--;

            RunReturnedHooks(record);
            _lifecycle?.OnReleased(record.Key, instance);

            // A hook may have destroyed the instance; nothing is left to park.
            if (record == null)
            {
                Untrack(record);
                ExternallyDestroyedCount++;
                return true;
            }

            if (state != null && record.Generation == state.Generation && state.Pool.Count < _maxPoolSize)
            {
                Park(record, state);
            }
            else
            {
                // Stale prefab or pool at cap: the instance is ours and goes away.
                DestroyInstance(record);
            }

            return true;
        }

        /// <summary>
        /// Drops tracking for every instance that was destroyed externally, parked or acquired.
        /// Counts reconcile afterwards. Call after a scene unload that may have taken views with
        /// it. Does not allocate.
        /// </summary>
        /// <returns>Instances found destroyed.</returns>
        public int SweepDestroyed()
        {
            if (_disposed) return 0;

            int dead = 0;
            for (int i = _all.Count - 1; i >= 0; i--)
            {
                var record = _all[i];
                if (record != null) continue;

                dead++;
                if (record.Acquired)
                {
                    _activeCount--;
                    if (_states.TryGetValue(record.Key, out var state) && state.Active > 0) state.Active--;
                }

                Untrack(record);
            }

            // Dead references parked in the stacks: compact each one in place.
            foreach (var state in _states.Values)
            {
                var pool = state.Pool;
                int write = 0;
                for (int read = 0; read < pool.Count; read++)
                {
                    var record = pool[read];
                    if (record != null) pool[write++] = record;
                }

                if (write < pool.Count) pool.RemoveRange(write, pool.Count - write);
            }

            ExternallyDestroyedCount += dead;
            return dead;
        }

        /// <summary>
        /// Whether this pool created <paramref name="instance"/> and still tracks it, parked or
        /// acquired. Renaming, re-parenting or deactivating the object does not change the answer.
        /// </summary>
        public bool IsOwned(GameObject instance) => TryGetRecord(instance, out _);

        /// <summary>True while the owned instance is handed out; false if parked or not owned.</summary>
        public bool IsAcquired(GameObject instance) => TryGetRecord(instance, out var record) && record.Acquired;

        /// <summary>The key an owned instance was created for; false for foreign or untracked instances.</summary>
        public bool TryGetKey(GameObject instance, out ViewPrefabKey key)
        {
            if (TryGetRecord(instance, out var record))
            {
                key = record.Key;
                return true;
            }

            key = default;
            return false;
        }

        /// <summary>Number of parked (inactive) instances for a key.</summary>
        public int GetPooledCount(ViewPrefabKey key) =>
            key.IsValid && _states.TryGetValue(key, out var state) ? state.Pool.Count : 0;

        /// <summary>Number of active (acquired) instances for a key.</summary>
        public int GetActiveCount(ViewPrefabKey key) =>
            key.IsValid && _states.TryGetValue(key, out var state) ? state.Active : 0;

        /// <summary>
        /// Destroys every parked instance, reclaims instances still acquired per the
        /// <see cref="GameObjectViewPoolDisposePolicy"/>, destroys the pool root if the pool
        /// created it, and clears all state. Idempotent. <see cref="Acquire"/> and
        /// <see cref="Prewarm(ViewPrefabKey, int)"/> throw <see cref="ObjectDisposedException"/>
        /// afterwards; releases are no-ops.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            int outstanding = 0;
            for (int i = 0; i < _all.Count; i++)
            {
                var record = _all[i];
                if (record == null) continue;

                bool acquired = record.Acquired;
                if (acquired) outstanding++;

                var go = record.gameObject;
                record.Owner = null;
                record.TrackIndex = -1;
                if (!acquired || _disposePolicy == GameObjectViewPoolDisposePolicy.Destroy)
                {
                    DestroyCount++;
                    SafeDestroy(go);
                }
                else
                {
                    // Detach: the instance now belongs to the host. Drop our record from it.
                    SafeDestroy(record);
                }
            }

            if (outstanding > 0)
            {
                Debug.LogWarning(
                    $"[Cuvara.Netcode] GameObjectViewPool disposed with {outstanding} instance(s) still " +
                    $"acquired; policy {_disposePolicy}. Each is a despawn the host did not run.");
            }

            _states.Clear();
            _all.Clear();
            _activeCount = 0;

            // Only what we created. A caller-supplied root belongs to the caller; it has been
            // emptied of our instances above and is otherwise untouched.
            if (_ownsPoolRoot && _poolRoot != null)
                SafeDestroy(_poolRoot.gameObject);
        }

        /// <summary>
        /// Resolves the key's prefab and returns its state, creating the state on first use. When
        /// the resolver now returns a different prefab, destroys the parked instances of the old
        /// one and bumps the generation.
        /// </summary>
        private bool TryGetState(ViewPrefabKey key, out KeyState state)
        {
            state = null;
            if (!key.IsValid
                || !_resolver.TryResolve(key.EntityType, key.ContentId, out var prefab)
                || prefab == null)
            {
                UnresolvedCount++;
                return false;
            }

            if (!_states.TryGetValue(key, out state))
            {
                state = new KeyState { Prefab = prefab };
                _states.Add(key, state);
            }
            else if (state.Prefab != prefab)
            {
                // The pool belongs to the new prefab from here on. Parked instances would show
                // the wrong thing on their next acquire, so they go now; acquired ones are caught
                // by their generation stamp when they come back.
                DestroyParked(state);
                state.Prefab = prefab;
                state.Generation++;
            }

            return true;
        }

        private PooledViewInstance CreateInstance(ViewPrefabKey key, KeyState state)
        {
            var prefab = state.Prefab;
            var instance = UnityEngine.Object.Instantiate(prefab);
            InstantiateCount++;

            // Diagnostic only. Nothing reads this back; the PooledViewInstance record is the identity.
            instance.name = prefab.name + " [pool:" + key.ToString() + "]";

            if (!instance.TryGetComponent(out PooledViewInstance record))
                record = instance.AddComponent<PooledViewInstance>();

            record.Owner = this;
            record.Key = key;
            record.Generation = state.Generation;
            record.Acquired = false;
            record.CacheHooks();

            record.TrackIndex = _all.Count;
            _all.Add(record);
            return record;
        }

        private void Park(PooledViewInstance record, KeyState state)
        {
            var go = record.gameObject;
            go.SetActive(false);
            // A caller-owned root may have been destroyed under us; parking at the scene root is
            // still correct, just less tidy.
            go.transform.SetParent(_poolRoot != null ? _poolRoot : null, false);
            state.Pool.Add(record);
        }

        private void DestroyParked(KeyState state)
        {
            var pool = state.Pool;
            for (int i = 0; i < pool.Count; i++)
            {
                var record = pool[i];
                if (record == null)
                {
                    Untrack(record);
                    ExternallyDestroyedCount++;
                    continue;
                }

                DestroyInstance(record);
            }

            pool.Clear();
        }

        /// <summary>Untracks a live instance and destroys its GameObject.</summary>
        private void DestroyInstance(PooledViewInstance record)
        {
            var go = record.gameObject;
            Untrack(record);
            DestroyCount++;
            SafeDestroy(go);
        }

        /// <summary>Removes a record from <c>_all</c> in O(1) by swapping the last one into its slot.</summary>
        private void Untrack(PooledViewInstance record)
        {
            int index = record.TrackIndex;
            if (index < 0 || index >= _all.Count || !ReferenceEquals(_all[index], record)) return;

            int last = _all.Count - 1;
            var moved = _all[last];
            _all[index] = moved;
            moved.TrackIndex = index;
            _all.RemoveAt(last);

            record.TrackIndex = -1;
            record.Owner = null;
        }

        private bool TryGetRecord(GameObject instance, out PooledViewInstance record)
        {
            record = null;
            if (_disposed || instance == null) return false;
            return instance.TryGetComponent(out record) && record.Owner == this && record.TrackIndex >= 0;
        }

        private static void RunAcquiredHooks(PooledViewInstance record)
        {
            var hooks = record.Hooks;
            for (int i = 0; i < hooks.Length; i++)
            {
                try
                {
                    hooks[i].OnAcquiredFromPool();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        private static void RunReturnedHooks(PooledViewInstance record)
        {
            var hooks = record.Hooks;
            for (int i = 0; i < hooks.Length; i++)
            {
                try
                {
                    hooks[i].OnReturnedToPool();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameObjectViewPool));
        }

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEngine.Object.DestroyImmediate(obj);
                return;
            }
#endif
            UnityEngine.Object.Destroy(obj);
        }
    }
}
