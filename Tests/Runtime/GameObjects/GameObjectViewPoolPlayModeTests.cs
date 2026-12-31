using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Cuvara.Netcode.GameObjects.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.GameObjects.Tests.PlayMode
{
    /// <summary>
    /// Covers <see cref="GameObjectViewPool"/>, <see cref="NetworkPrefabLibrary"/> and the entity
    /// views' id keying across real frames. PlayMode matters here because the pool destroys with
    /// <c>Object.Destroy</c> while playing, which only takes effect at the end of a frame.
    /// </summary>
    public sealed class GameObjectViewPoolPlayModeTests : EntityRig
    {
        private static readonly ViewPrefabKey ProbeKey = ViewPrefabKey.ForType("probe");

        private readonly List<GameObjectViewPool> _extraPools = new List<GameObjectViewPool>();
        private GameObject _probePrefab;

        [SetUp]
        public void SetUp()
        {
            _probePrefab = MakePrefab("prefab-probe", withEntity: false);
            _probePrefab.AddComponent<PooledViewProbe>();
            Resolver.Set("probe", _probePrefab);
        }

        [TearDown]
        public void TearDownPools()
        {
            foreach (var pool in _extraPools)
            {
                pool.Dispose();
            }

            _extraPools.Clear();
        }

        private GameObjectViewPool NewPool(
            IViewPrefabResolver resolver,
            GameObjectViewPoolDisposePolicy policy = GameObjectViewPoolDisposePolicy.Destroy)
        {
            var pool = new GameObjectViewPool(resolver, null, 8, null, policy);
            _extraPools.Add(pool);
            return pool;
        }

        [Test]
        public void AcquireReleaseAcquire_ReusesTheSameInstance_WithoutInstantiating()
        {
            var first = Pool.Acquire(ProbeKey, new Vector3(1f, 2f, 3f), Quaternion.identity);

            Assert.That(first, Is.Not.Null);
            Assert.That(Pool.InstantiateCount, Is.EqualTo(1));
            Assert.That(Pool.ActiveCount, Is.EqualTo(1));
            Assert.That(Pool.IsAcquired(first), Is.True);
            Assert.That(first.transform.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));

            Assert.That(Pool.Release(first), Is.True);
            Assert.That(Pool.ActiveCount, Is.EqualTo(0));
            Assert.That(Pool.PooledCount, Is.EqualTo(1));
            Assert.That(Pool.IsAcquired(first), Is.False);

            var second = Pool.Acquire(ProbeKey, new Vector3(4f, 5f, 6f), Quaternion.identity);

            Assert.That(second, Is.EqualTo(first), "a released instance is the next one handed out");
            Assert.That(Pool.InstantiateCount, Is.EqualTo(1), "reuse must not instantiate");
            Assert.That(second.transform.position, Is.EqualTo(new Vector3(4f, 5f, 6f)));
        }

        [Test]
        public void ResetHooks_RunOnAcquireAndRelease_AndClearStateBetweenUses()
        {
            var instance = Pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);
            var probe = instance.GetComponent<PooledViewProbe>();

            Assert.That(probe.AcquiredCalls, Is.EqualTo(1));
            Assert.That(probe.ReturnedCalls, Is.EqualTo(0));

            probe.Mutable = 9;
            Pool.Release(instance);

            Assert.That(probe.ReturnedCalls, Is.EqualTo(1));
            Assert.That(probe.Mutable, Is.EqualTo(0), "OnReturnedToPool must have cleared the per-entity state");

            Pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);

            Assert.That(probe.AcquiredCalls, Is.EqualTo(2), "a reused instance gets its acquire hook again");
        }

        [UnityTest]
        public IEnumerator ActiveState_FollowsAcquireAndRelease_AcrossFrames()
        {
            var instance = Pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);
            for (int i = 0; i < 3; i++) yield return null;

            Assert.That(instance.activeSelf, Is.True, "an acquired view stays active across frames");
            Assert.That(instance.transform.parent, Is.Null, "an acquired view is parented where the caller asked");

            Pool.Release(instance);
            for (int i = 0; i < 3; i++) yield return null;

            Assert.That(instance != null, Is.True, "release parks the view; it does not destroy it");
            Assert.That(instance.activeSelf, Is.False, "a parked view is inactive");
            Assert.That(instance.transform.parent, Is.EqualTo(Pool.PoolRoot));

            var again = Pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);
            for (int i = 0; i < 3; i++) yield return null;

            Assert.That(again, Is.EqualTo(instance));
            Assert.That(again.activeSelf, Is.True);
            Assert.That(again.transform.parent, Is.Null);
        }

        [Test]
        public void ReleaseOfAForeignOrAlreadyParkedInstance_IsIgnoredAndCounted()
        {
            var foreign = Track(new GameObject("not-from-the-pool"));
            var instance = Pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);

            Assert.That(Pool.Release(foreign), Is.False);
            Assert.That(Pool.ForeignReleaseCount, Is.EqualTo(1));
            Assert.That(foreign.activeSelf, Is.True, "the pool must not touch what it did not create");

            Assert.That(Pool.Release(instance), Is.True);
            Assert.That(Pool.Release(instance), Is.False);
            Assert.That(Pool.DuplicateReleaseCount, Is.EqualTo(1));
            Assert.That(Pool.PooledCount, Is.EqualTo(1), "a duplicate release must not park the view twice");
        }

        [UnityTest]
        public IEnumerator Views_KeyInstancesByServerEntityId_AcrossSpawnAndDespawnFrames()
        {
            var e1 = Spawn("e1");
            var e2 = Spawn("e2");
            var firstObject = e1.gameObject;
            for (int i = 0; i < 2; i++) yield return null;

            Assert.That(e2.gameObject, Is.Not.EqualTo(firstObject), "two ids must not share a view");
            Assert.That(Registry.TryGet("e1", out var found1), Is.True);
            Assert.That(found1.gameObject, Is.EqualTo(firstObject));
            Assert.That(Registry.TryGet("e2", out var found2), Is.True);
            Assert.That(found2.gameObject, Is.EqualTo(e2.gameObject));
            Assert.That(Pool.TryGetKey(firstObject, out var key), Is.True);
            Assert.That(key, Is.EqualTo(ViewPrefabKey.ForType("player")));

            Views.Despawn("e1");
            for (int i = 0; i < 2; i++) yield return null;

            Assert.That(Registry.TryGet("e1", out _), Is.False, "a despawned id no longer resolves");
            Assert.That(Registry.TryGet("e2", out _), Is.True, "the other id is untouched");
            Assert.That(e1.IsSpawned, Is.False);

            var e3 = Spawn("e3");
            for (int i = 0; i < 2; i++) yield return null;

            Assert.That(e3.gameObject, Is.EqualTo(firstObject), "the parked view is reused for the next id");
            Assert.That(e3.Id, Is.EqualTo("e3"));
            Assert.That(Registry.TryGet("e1", out _), Is.False, "the old id must not resolve to the reused view");
            Assert.That(Pool.InstantiateCount, Is.EqualTo(2));
        }

        [Test]
        public void PrefabLibrary_ResolvesExactThenFallback_AndPrewarmMakesAcquireInstantiateFree()
        {
            var library = Track(ScriptableObject.CreateInstance<NetworkPrefabLibrary>());
            var specific = MakePrefab("prefab-probe-special", withEntity: false);
            library.Add("probe", null, _probePrefab, 3);
            library.Add("probe", "special", specific, 0);

            Assert.That(library.TryResolve("probe", "special", out var exact), Is.True);
            Assert.That(exact, Is.EqualTo(specific), "an exact (type, content) row wins");
            Assert.That(library.TryResolve("probe", "unknown", out var fallback), Is.True);
            Assert.That(fallback, Is.EqualTo(_probePrefab), "an unknown content id falls back to the type row");
            Assert.That(library.TryResolve("missing", null, out _), Is.False);

            var pool = NewPool(library);
            Assert.That(pool.Prewarm(library), Is.EqualTo(3));
            Assert.That(pool.InstantiateCount, Is.EqualTo(3));
            Assert.That(pool.PooledCount, Is.EqualTo(3));

            var a = pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);
            var b = pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);

            Assert.That(a, Is.Not.Null);
            Assert.That(b, Is.Not.EqualTo(a));
            Assert.That(pool.InstantiateCount, Is.EqualTo(3), "prewarmed views serve acquires without instantiating");
            Assert.That(pool.GetPooledCount(ProbeKey), Is.EqualTo(1));
        }

        [Test]
        public void AcquireOfAnUnresolvedKey_ReturnsNull_AndIsCounted()
        {
            var view = Pool.Acquire(ViewPrefabKey.ForType("nobody"), Vector3.zero, Quaternion.identity);

            Assert.That(view, Is.Null);
            Assert.That(Pool.UnresolvedCount, Is.EqualTo(1));
            Assert.That(Pool.InstantiateCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Dispose_WithTheDestroyPolicy_DestroysParkedAndAcquiredViewsAndTheOwnedRoot()
        {
            var pool = NewPool(Resolver);
            var acquired = pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);
            var parked = pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);
            pool.Release(parked);
            var root = pool.PoolRoot.gameObject;
            Assert.That(pool.OwnsPoolRoot, Is.True);

            LogAssert.Expect(LogType.Warning, new Regex("GameObjectViewPool disposed with 1 instance"));
            pool.Dispose();
            for (int i = 0; i < 2; i++) yield return null;

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(acquired == null, Is.True, "the Destroy policy destroys views still acquired");
            Assert.That(parked == null, Is.True, "parked views are destroyed");
            Assert.That(root == null, Is.True, "a root the pool created is destroyed with it");
            Assert.That(pool.Release(acquired), Is.False, "release after dispose is a no-op");
            Assert.Throws<System.ObjectDisposedException>(
                () => pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity));
        }

        [UnityTest]
        public IEnumerator Dispose_WithTheDetachPolicy_LeavesAcquiredViewsToTheHost()
        {
            var pool = NewPool(Resolver, GameObjectViewPoolDisposePolicy.Detach);
            var acquired = Track(pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity));
            var parked = pool.Acquire(ProbeKey, Vector3.zero, Quaternion.identity);
            pool.Release(parked);

            LogAssert.Expect(LogType.Warning, new Regex("GameObjectViewPool disposed with 1 instance"));
            pool.Dispose();
            for (int i = 0; i < 2; i++) yield return null;

            Assert.That(acquired != null, Is.True, "the Detach policy keeps views still acquired");
            Assert.That(acquired.activeSelf, Is.True);
            Assert.That(pool.IsOwned(acquired), Is.False, "a detached view belongs to the host now");
            Assert.That(parked == null, Is.True, "parked views are destroyed under either policy");
        }
    }
}
