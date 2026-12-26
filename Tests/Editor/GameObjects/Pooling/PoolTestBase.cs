using Cuvara.Netcode.GameObjects.Pooling.Tests.Support;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling.Tests.Editor
{
    /// <summary>
    /// Resolver backed by a plain table. Exact (type, content) first, then the type alone, like
    /// the documented <see cref="IViewPrefabResolver"/> rule. <see cref="Set"/> may store a null
    /// prefab: the resolver then answers true with null, which the pool must treat as unresolved.
    /// </summary>
    internal sealed class TestPrefabResolver : IViewPrefabResolver
    {
        private readonly Dictionary<string, GameObject> _map = new Dictionary<string, GameObject>();

        public int ResolveCalls { get; private set; }

        public void Set(ViewPrefabKey key, GameObject prefab) => _map[key.ToString()] = prefab;

        public void Remove(ViewPrefabKey key) => _map.Remove(key.ToString());

        public bool TryResolve(string entityType, string contentId, out GameObject prefab)
        {
            ResolveCalls++;
            prefab = null;
            if (string.IsNullOrEmpty(entityType)) return false;

            if (!string.IsNullOrEmpty(contentId) && _map.TryGetValue(entityType + "/" + contentId, out prefab))
                return true;

            return _map.TryGetValue(entityType, out prefab);
        }
    }

    /// <summary>Host hook that records what the pool told it.</summary>
    internal sealed class RecordingLifecycle : IGameObjectViewPoolLifecycle
    {
        public int AcquiredCalls;
        public int ReleasedCalls;
        public ViewPrefabKey LastKey;
        public GameObject LastInstance;
        public bool ActiveAtAcquire;
        public bool ActiveAtRelease;

        public void OnAcquired(ViewPrefabKey key, GameObject instance)
        {
            AcquiredCalls++;
            LastKey = key;
            LastInstance = instance;
            ActiveAtAcquire = instance.activeSelf;
            PoolingLifecycleProbe.Sink?.Add("lifecycle.acquired");
        }

        public void OnReleased(ViewPrefabKey key, GameObject instance)
        {
            ReleasedCalls++;
            LastKey = key;
            LastInstance = instance;
            ActiveAtRelease = instance.activeSelf;
            PoolingLifecycleProbe.Sink?.Add("lifecycle.released");
        }
    }

    /// <summary>
    /// Shared fixture plumbing. Everything a test creates goes through <see cref="Track{T}"/> or
    /// <see cref="NewPool"/>, and <see cref="TearDownTracked"/> disposes pools first and then
    /// destroys every tracked Unity object, so no test leaks into the next one. EditMode destroys
    /// are immediate, so a destroyed object compares equal to null at once.
    /// </summary>
    public abstract class PoolTestBase
    {
        private readonly List<UnityEngine.Object> _objects = new List<UnityEngine.Object>();
        private readonly List<GameObjectViewPool> _pools = new List<GameObjectViewPool>();

        [SetUp]
        public void SetUpTracked()
        {
            PoolingLifecycleProbe.Sink = new List<string>();
        }

        [TearDown]
        public void TearDownTracked()
        {
            for (int i = _pools.Count - 1; i >= 0; i--) _pools[i].Dispose();
            _pools.Clear();

            PoolingLifecycleProbe.Sink = null;

            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                if (_objects[i] != null) UnityEngine.Object.DestroyImmediate(_objects[i]);
            }

            _objects.Clear();
        }

        /// <summary>Registers an object for destruction in TearDown and returns it.</summary>
        protected T Track<T>(T obj) where T : UnityEngine.Object
        {
            _objects.Add(obj);
            return obj;
        }

        protected static ViewPrefabKey Key(string entityType, string contentId = null) =>
            new ViewPrefabKey(entityType, contentId);

        /// <summary>
        /// A prefab stand-in: an inactive scene object used as the Instantiate template. With a
        /// label it carries a <see cref="PoolingLifecycleProbe"/> on the root.
        /// </summary>
        protected GameObject MakePrefab(string name, string label = null)
        {
            var go = Track(new GameObject(name));
            go.SetActive(false);
            if (label != null) go.AddComponent<PoolingLifecycleProbe>().Label = label;
            return go;
        }

        /// <summary>Adds an (inactive, because the parent is) child that carries a probe.</summary>
        protected GameObject AddChildProbe(GameObject parent, string label)
        {
            var child = new GameObject("child-" + label);
            child.transform.SetParent(parent.transform, false);
            child.AddComponent<PoolingLifecycleProbe>().Label = label;
            return child;
        }

        protected NetworkPrefabLibrary NewLibrary() => Track(ScriptableObject.CreateInstance<NetworkPrefabLibrary>());

        protected GameObjectViewPool NewPool(
            IViewPrefabResolver resolver,
            Transform poolRoot = null,
            int maxPoolSize = 64,
            IGameObjectViewPoolLifecycle lifecycle = null,
            GameObjectViewPoolDisposePolicy disposePolicy = GameObjectViewPoolDisposePolicy.Destroy,
            int maxActivePerKey = 0)
        {
            var pool = new GameObjectViewPool(resolver, poolRoot, maxPoolSize, lifecycle, disposePolicy, maxActivePerKey);
            _pools.Add(pool);
            return pool;
        }

        /// <summary>Acquires at the origin with no parent.</summary>
        protected static GameObject Take(GameObjectViewPool pool, ViewPrefabKey key) =>
            pool.Acquire(key, Vector3.zero, Quaternion.identity);

        /// <summary>The probe with the given label on the instance or its children.</summary>
        protected static PoolingLifecycleProbe Probe(GameObject instance, string label)
        {
            foreach (var probe in instance.GetComponentsInChildren<PoolingLifecycleProbe>(true))
            {
                if (probe.Label == label) return probe;
            }

            return null;
        }

        /// <summary>The direct children of a transform, as a snapshot.</summary>
        protected static List<GameObject> ChildrenOf(Transform parent)
        {
            var list = new List<GameObject>(parent.childCount);
            for (int i = 0; i < parent.childCount; i++) list.Add(parent.GetChild(i).gameObject);
            return list;
        }

        /// <summary>
        /// Every probe in the scene, active or not. An independent census of live instances: it
        /// does not read any pool counter.
        /// </summary>
        protected static int CountProbes() =>
            UnityEngine.Object.FindObjectsByType<PoolingLifecycleProbe>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;

        protected static void AssertNear(Vector3 expected, Vector3 actual)
        {
            Assert.That((expected - actual).sqrMagnitude, Is.LessThan(1e-8f), $"expected {expected}, was {actual}");
        }

        protected static void AssertNear(Quaternion expected, Quaternion actual)
        {
            Assert.That(Quaternion.Angle(expected, actual), Is.LessThan(0.01f), $"expected {expected}, was {actual}");
        }
    }
}
