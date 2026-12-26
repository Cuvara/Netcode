using Cuvara.Netcode.GameObjects.Pooling.Tests.Support;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.GameObjects.Pooling.Tests.Editor
{
    /// <summary>
    /// EditMode tests of <see cref="GameObjectViewPool"/>. Pool destroys are immediate in the
    /// Editor outside Play Mode, so a destroyed instance compares equal to null at once. Prefabs
    /// are inactive scene objects used as Instantiate templates.
    /// </summary>
    public sealed class GameObjectViewPoolTests : PoolTestBase
    {
        private static readonly ViewPrefabKey Goblin = new ViewPrefabKey("npc", "goblin");

        private (TestPrefabResolver resolver, GameObject prefab) OneKey(ViewPrefabKey key, string label = "goblin")
        {
            var resolver = new TestPrefabResolver();
            var prefab = MakePrefab("prefab-" + key, label);
            resolver.Set(key, prefab);
            return (resolver, prefab);
        }

        // ---- construction --------------------------------------------------------------

        [Test]
        public void Constructor_NullResolver_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new GameObjectViewPool(null));
        }

        [Test]
        public void Constructor_ClampsLimits_AndOwnsDefaultRoot()
        {
            var (resolver, _) = OneKey(Goblin);

            var clamped = NewPool(resolver, maxPoolSize: 0, maxActivePerKey: -5);
            Assert.AreEqual(1, clamped.MaxPoolSize);
            Assert.AreEqual(0, clamped.MaxActivePerKey);
            Assert.IsTrue(clamped.OwnsPoolRoot);
            Assert.IsTrue(clamped.PoolRoot != null);
            Assert.IsFalse(clamped.PoolRoot.gameObject.activeSelf, "the owned root is hidden");

            var defaults = NewPool(resolver);
            Assert.AreEqual(64, defaults.MaxPoolSize);
            Assert.AreEqual(0, defaults.MaxActivePerKey);
            Assert.IsFalse(defaults.IsDisposed);
        }

        // ---- steady state (acceptance a) -------------------------------------------------

        [Test]
        public void SteadyState_AfterPrewarm_ChurnMakesNoInstantiate()
        {
            const int N = 8;
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);

            Assert.AreEqual(N, pool.Prewarm(Goblin, N));
            Assert.AreEqual(N, pool.InstantiateCount);
            Assert.AreEqual(N, pool.TotalInstanceCount);
            Assert.AreEqual(N, pool.PooledCount);

            int instantiateBefore = pool.InstantiateCount;
            int censusBefore = CountProbes();

            int cycles = 0;
            var held = new List<GameObject>(N + 1);
            for (int round = 0; round < 1200; round++)
            {
                int concurrent = 1 + (round % N); // 1..N views out at once, never more than prewarmed
                for (int i = 0; i < concurrent; i++)
                {
                    var go = Take(pool, Goblin);
                    Assert.IsTrue(go != null, "acquire returned null in round " + round);
                    held.Add(go);
                }

                Assert.AreEqual(concurrent, pool.ActiveCount);

                for (int i = 0; i < held.Count; i++)
                {
                    Assert.IsTrue(pool.Release(held[i]), "release refused in round " + round);
                    cycles++;
                }

                held.Clear();
            }

            Assert.GreaterOrEqual(cycles, 1000);
            Assert.AreEqual(0, pool.InstantiateCount - instantiateBefore, "steady state must not Instantiate");
            Assert.AreEqual(0, CountProbes() - censusBefore, "no new object appeared in the scene");
            Assert.AreEqual(N, pool.TotalInstanceCount);
            Assert.AreEqual(N, pool.PooledCount);
            Assert.AreEqual(0, pool.ActiveCount);
            Assert.AreEqual(0, pool.DestroyCount);
            Assert.AreEqual(0, pool.DuplicateReleaseCount);
            Assert.AreEqual(0, pool.ForeignReleaseCount);
        }

        [Test]
        public void SteadyState_OneMoreThanPrewarmed_InstantiatesExactlyOnce()
        {
            // The zero above is only meaningful if the counter can move: go one past the prewarm.
            const int N = 4;
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, N);

            int before = pool.InstantiateCount;
            int censusBefore = CountProbes();

            var held = new List<GameObject>();
            for (int i = 0; i < N; i++) held.Add(Take(pool, Goblin));
            Assert.AreEqual(before, pool.InstantiateCount, "N concurrent acquires are covered by the prewarm");

            held.Add(Take(pool, Goblin));
            Assert.AreEqual(1, pool.InstantiateCount - before);
            Assert.AreEqual(1, CountProbes() - censusBefore);
            Assert.AreEqual(N + 1, pool.TotalInstanceCount);

            foreach (var go in held) Assert.IsTrue(pool.Release(go));
            Assert.AreEqual(N + 1, pool.PooledCount, "the extra instance is kept: the cap is far above it");
        }

        [Test]
        public void Acquire_WithoutPrewarm_InstantiatesOnDemandThenReuses()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);

            var first = Take(pool, Goblin);
            Assert.AreEqual(1, pool.InstantiateCount);
            Assert.IsTrue(pool.Release(first));

            var second = Take(pool, Goblin);
            Assert.AreEqual(1, pool.InstantiateCount, "the second acquire reuses the parked instance");
            Assert.AreSame(first, second);
        }

        // ---- prewarm ---------------------------------------------------------------------

        [Test]
        public void Prewarm_IsIdempotent_AndTopsUp()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);

            Assert.AreEqual(3, pool.Prewarm(Goblin, 3));
            Assert.AreEqual(0, pool.Prewarm(Goblin, 3));
            Assert.AreEqual(2, pool.Prewarm(Goblin, 5));
            Assert.AreEqual(5, pool.GetPooledCount(Goblin));
            Assert.AreEqual(5, pool.InstantiateCount);

            Assert.AreEqual(0, pool.Prewarm(Goblin, 0));
            Assert.AreEqual(0, pool.Prewarm(Goblin, -2));
        }

        [Test]
        public void Prewarm_IsClampedToMaxPoolSize()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver, maxPoolSize: 4);

            Assert.AreEqual(4, pool.Prewarm(Goblin, 10));
            Assert.AreEqual(4, pool.GetPooledCount(Goblin));
            Assert.AreEqual(0, pool.DestroyCount);
        }

        [Test]
        public void Prewarm_PutsInstancesUnderPoolRoot_Inactive()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 3);

            var children = ChildrenOf(pool.PoolRoot);
            Assert.AreEqual(3, children.Count);
            foreach (var child in children)
            {
                Assert.IsFalse(child.activeSelf);
                Assert.IsTrue(pool.IsOwned(child));
                Assert.IsFalse(pool.IsAcquired(child));
            }
        }

        // ---- unresolved keys -------------------------------------------------------------

        [Test]
        public void UnresolvedKeys_AcquireReturnsNull_PrewarmCreatesNothing_AndCounts()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);

            Assert.IsTrue(Take(pool, Key("unknown")) == null);
            Assert.AreEqual(1, pool.UnresolvedCount);

            Assert.IsTrue(Take(pool, default) == null, "a default key has no entity type");
            Assert.AreEqual(2, pool.UnresolvedCount);

            Assert.AreEqual(0, pool.Prewarm(Key("unknown"), 5));
            Assert.AreEqual(3, pool.UnresolvedCount);

            resolver.Set(Key("ghost"), null); // resolver says true but gives no prefab
            Assert.IsTrue(Take(pool, Key("ghost")) == null);
            Assert.AreEqual(4, pool.UnresolvedCount);

            Assert.AreEqual(0, pool.InstantiateCount);
            Assert.AreEqual(0, pool.TotalInstanceCount);
            Assert.AreEqual(0, pool.ActiveCount);
        }

        [Test]
        public void Acquire_ContentIdFallsBackToTypeThroughTheResolver_EachKeyOwnsItsPool()
        {
            var resolver = new TestPrefabResolver();
            resolver.Set(Key("npc"), MakePrefab("npc", "npc"));
            var pool = NewPool(resolver);

            var orc = Key("npc", "orc");
            var imp = Key("npc", "imp");
            var a = Take(pool, orc);
            var b = Take(pool, imp);

            Assert.AreEqual("npc", Probe(a, "npc").Label);
            Assert.AreEqual(2, pool.InstantiateCount);
            Assert.IsTrue(pool.Release(a));
            Assert.AreEqual(1, pool.GetPooledCount(orc));
            Assert.AreEqual(0, pool.GetPooledCount(imp), "imp is still out; pools are per key");
            Assert.IsTrue(pool.Release(b));
        }

        // ---- parent, position ------------------------------------------------------------

        [Test]
        public void Acquire_ParentsUnderRequestedParent_ReleaseReturnsToPoolRoot()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            var parent = Track(new GameObject("parent")).transform;

            pool.Prewarm(Goblin, 1);
            var inst = pool.Acquire(Goblin, new Vector3(4, 5, 6), Quaternion.Euler(0, 45, 0), parent);

            Assert.AreSame(parent, inst.transform.parent);
            AssertNear(new Vector3(4, 5, 6), inst.transform.position);
            AssertNear(Quaternion.Euler(0, 45, 0), inst.transform.rotation);
            Assert.IsTrue(inst.activeSelf);

            Assert.IsTrue(pool.Release(inst));
            Assert.AreSame(pool.PoolRoot, inst.transform.parent);
            Assert.AreEqual(0, parent.childCount);
        }

        // ---- release resets state (acceptance b) ----------------------------------------

        [Test]
        public void Release_ResetsState_AndReacquireReturnsSameInstance()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 1);

            var firstPos = new Vector3(1, 2, 3);
            var firstRot = Quaternion.Euler(0, 90, 0);
            var inst = pool.Acquire(Goblin, firstPos, firstRot);
            var probe = inst.GetComponent<PoolingLifecycleProbe>();

            Assert.IsTrue(pool.IsAcquired(inst));
            Assert.IsTrue(inst.activeSelf);
            Assert.IsTrue(inst.transform.parent == null);
            AssertNear(firstPos, inst.transform.position);
            AssertNear(firstRot, inst.transform.rotation);
            Assert.AreEqual(1, probe.AcquiredCalls);
            Assert.AreEqual(0, probe.ReturnedCalls);
            Assert.IsTrue(probe.ActiveAtAcquire, "the instance is active when the acquire hook runs");
            AssertNear(firstPos, probe.PositionAtAcquire);

            for (int cycle = 1; cycle <= 5; cycle++)
            {
                probe.Mutable = 42; // the host or the view changed per-entity state

                Assert.IsTrue(pool.Release(inst));

                Assert.AreEqual(cycle, probe.ReturnedCalls, "return hook ran once for this cycle");
                Assert.AreEqual(cycle, probe.AcquiredCalls, "acquire hook did not run on release");
                Assert.IsTrue(probe.ActiveAtReturn, "the instance is still active when the return hook runs");
                Assert.AreEqual(0, probe.Mutable, "the return hook reset the field");
                Assert.IsFalse(inst.activeSelf, "pooled instance is inactive");
                Assert.AreSame(pool.PoolRoot, inst.transform.parent, "pooled instance lives under the pool root");
                Assert.IsFalse(pool.IsAcquired(inst));
                Assert.AreEqual(1, pool.GetPooledCount(Goblin));
                Assert.AreEqual(0, pool.ActiveCount);

                var pos = new Vector3(cycle, 0, -cycle);
                var rot = Quaternion.Euler(0, 10 * cycle, 0);
                var again = pool.Acquire(Goblin, pos, rot);

                Assert.AreSame(inst, again, "the pooled instance is reused, not replaced");
                Assert.AreEqual(cycle + 1, probe.AcquiredCalls, "acquire hook ran once for this cycle");
                Assert.AreEqual(cycle, probe.ReturnedCalls);
                Assert.AreEqual(0, probe.Mutable);
                Assert.IsTrue(again.activeSelf, "acquired instance is active");
                Assert.IsTrue(again.transform.parent == null, "acquired instance has the requested (null) parent");
                AssertNear(pos, again.transform.position);
                AssertNear(rot, again.transform.rotation);
                AssertNear(pos, probe.PositionAtAcquire);
                Assert.IsTrue(probe.ActiveAtAcquire);
                Assert.AreEqual(0, pool.GetPooledCount(Goblin));
                Assert.AreEqual(1, pool.ActiveCount);
            }

            Assert.AreEqual(1, pool.InstantiateCount);
            Assert.AreEqual(1, pool.TotalInstanceCount);
        }

        // ---- lifecycle hooks (c) -------------------------------------------------------------

        [Test]
        public void Hooks_RunInDocumentedOrder_ForEveryComponentThenTheHostHook()
        {
            var (resolver, prefab) = OneKey(Goblin, "root");
            AddChildProbe(prefab, "child");
            var lifecycle = new RecordingLifecycle();
            var pool = NewPool(resolver, lifecycle: lifecycle);

            var inst = Take(pool, Goblin);

            CollectionAssert.AreEqual(
                new[] { "reset.acquired:root", "reset.acquired:child", "lifecycle.acquired" },
                PoolingLifecycleProbe.Sink);
            Assert.AreEqual(1, lifecycle.AcquiredCalls);
            Assert.AreEqual(0, lifecycle.ReleasedCalls);
            Assert.AreSame(inst, lifecycle.LastInstance);
            Assert.IsTrue(lifecycle.LastKey == Goblin);
            Assert.IsTrue(lifecycle.ActiveAtAcquire, "the host hook sees the instance activated");

            PoolingLifecycleProbe.Sink.Clear();
            Assert.IsTrue(pool.Release(inst));

            CollectionAssert.AreEqual(
                new[] { "reset.returned:root", "reset.returned:child", "lifecycle.released" },
                PoolingLifecycleProbe.Sink);
            Assert.AreEqual(1, lifecycle.AcquiredCalls);
            Assert.AreEqual(1, lifecycle.ReleasedCalls);
            Assert.AreSame(inst, lifecycle.LastInstance);
            Assert.IsTrue(lifecycle.LastKey == Goblin);
            Assert.IsTrue(lifecycle.ActiveAtRelease, "the host hook sees the instance before it is parked");
            Assert.AreEqual(1, Probe(inst, "child").AcquiredCalls);
            Assert.AreEqual(1, Probe(inst, "child").ReturnedCalls);
        }

        [Test]
        public void Hooks_PrewarmRunsNoHooks()
        {
            var (resolver, _) = OneKey(Goblin);
            var lifecycle = new RecordingLifecycle();
            var pool = NewPool(resolver, lifecycle: lifecycle);

            pool.Prewarm(Goblin, 2);

            Assert.AreEqual(0, lifecycle.AcquiredCalls);
            Assert.AreEqual(0, lifecycle.ReleasedCalls);
            Assert.IsEmpty(PoolingLifecycleProbe.Sink);
        }

        [Test]
        public void Hooks_ThrowingHook_IsLoggedAndDoesNotStopTheOthersOrTheCall()
        {
            var (resolver, prefab) = OneKey(Goblin, "root");
            prefab.GetComponent<PoolingLifecycleProbe>().ThrowOnAcquire = true;
            prefab.GetComponent<PoolingLifecycleProbe>().ThrowOnReturn = true;
            AddChildProbe(prefab, "child");
            var lifecycle = new RecordingLifecycle();
            var pool = NewPool(resolver, lifecycle: lifecycle);

            LogAssert.Expect(LogType.Exception, new Regex("probe boom acquire"));
            var inst = Take(pool, Goblin);

            Assert.IsTrue(inst != null);
            Assert.AreEqual(1, Probe(inst, "child").AcquiredCalls, "the next hook still ran");
            Assert.AreEqual(1, lifecycle.AcquiredCalls, "the host hook still ran");

            LogAssert.Expect(LogType.Exception, new Regex("probe boom return"));
            Assert.IsTrue(pool.Release(inst));

            Assert.AreEqual(1, Probe(inst, "child").ReturnedCalls);
            Assert.AreEqual(1, lifecycle.ReleasedCalls);
            Assert.AreEqual(1, pool.GetPooledCount(Goblin), "the instance was still parked");
        }

        [Test]
        public void Hooks_NotRunForIgnoredCalls()
        {
            var (resolver, _) = OneKey(Goblin);
            var lifecycle = new RecordingLifecycle();
            var pool = NewPool(resolver, lifecycle: lifecycle, maxActivePerKey: 1);
            var plain = Track(new GameObject("plain"));

            var inst = Take(pool, Goblin);
            var probe = inst.GetComponent<PoolingLifecycleProbe>();
            Assert.IsTrue(Take(pool, Goblin) == null, "admission budget full");
            Assert.IsTrue(Take(pool, Key("unknown")) == null, "unresolved");
            Assert.IsFalse(pool.Release(plain), "foreign");
            Assert.IsFalse(pool.Release(null), "null");

            Assert.AreEqual(1, lifecycle.AcquiredCalls);
            Assert.AreEqual(0, lifecycle.ReleasedCalls);
            Assert.AreEqual(1, probe.AcquiredCalls);
            Assert.AreEqual(0, probe.ReturnedCalls);

            Assert.IsTrue(pool.Release(inst));
            Assert.IsFalse(pool.Release(inst), "duplicate");

            Assert.AreEqual(1, lifecycle.ReleasedCalls);
            Assert.AreEqual(1, probe.ReturnedCalls);
        }

        // ---- duplicate, foreign, disposed (d) ----------------------------------------------

        [Test]
        public void Release_Duplicate_IsIgnoredAndCounted_NeverSharesAnInstance()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);

            var inst = Take(pool, Goblin);
            Assert.IsTrue(pool.Release(inst));
            Assert.IsFalse(pool.Release(inst));
            Assert.IsFalse(pool.Release(inst));

            Assert.AreEqual(2, pool.DuplicateReleaseCount);
            Assert.AreEqual(0, pool.ForeignReleaseCount);
            Assert.AreEqual(1, pool.GetPooledCount(Goblin), "the instance was parked once");
            Assert.AreEqual(0, pool.ActiveCount);

            var a = Take(pool, Goblin);
            var b = Take(pool, Goblin);
            Assert.AreNotSame(a, b, "two acquires never share one object");
            Assert.AreEqual(2, pool.InstantiateCount);
        }

        [Test]
        public void Release_Foreign_IsIgnoredCountedAndLeftUntouched()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            var other = NewPool(resolver);

            var plain = Track(new GameObject("plain"));
            Assert.IsFalse(pool.Release(plain));
            Assert.AreEqual(1, pool.ForeignReleaseCount);
            Assert.IsTrue(plain != null);
            Assert.IsTrue(plain.activeSelf);
            Assert.IsTrue(plain.transform.parent == null);
            Assert.AreEqual(1, plain.GetComponents<Component>().Length, "no component was added to it");

            var theirs = Take(other, Goblin);
            Assert.IsFalse(pool.Release(theirs));
            Assert.AreEqual(2, pool.ForeignReleaseCount);
            Assert.IsTrue(other.IsAcquired(theirs), "the owning pool still counts it as acquired");
            Assert.IsTrue(theirs.activeSelf);
            Assert.AreEqual(1, other.ActiveCount);
            Assert.IsTrue(other.Release(theirs));

            Assert.AreEqual(0, pool.DuplicateReleaseCount);
            Assert.AreEqual(0, pool.ActiveCount);
        }

        [Test]
        public void Release_NullAndDestroyed_AreIgnoredWithoutCounting()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);

            Assert.IsFalse(pool.Release(null));

            var gone = Track(new GameObject("gone"));
            UnityEngine.Object.DestroyImmediate(gone);
            Assert.IsFalse(pool.Release(gone));

            Assert.AreEqual(0, pool.ForeignReleaseCount);
            Assert.AreEqual(0, pool.DuplicateReleaseCount);
        }

        [Test]
        public void Release_AfterDispose_IsANoOp()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver, disposePolicy: GameObjectViewPoolDisposePolicy.Detach);
            var inst = Track(Take(pool, Goblin)); // detached on dispose: the fixture must clean it up

            LogAssert.Expect(LogType.Warning, new Regex("still acquired"));
            pool.Dispose();

            Assert.IsFalse(pool.Release(inst));
            Assert.AreEqual(0, pool.ForeignReleaseCount);
            Assert.AreEqual(0, pool.DuplicateReleaseCount);
            Assert.IsTrue(inst != null);
            Assert.IsTrue(inst.activeSelf);
            Assert.IsTrue(inst.transform.parent == null);
        }

        [Test]
        public void AfterDispose_AcquireAndPrewarmThrow_DisposeIsIdempotent()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 2);
            var library = NewLibrary();

            pool.Dispose();
            int destroyed = pool.DestroyCount;

            Assert.IsTrue(pool.IsDisposed);
            Assert.AreEqual(2, destroyed);
            Assert.Throws<ObjectDisposedException>(() => pool.Acquire(Goblin, Vector3.zero, Quaternion.identity));
            Assert.Throws<ObjectDisposedException>(() => pool.Prewarm(Goblin, 1));
            Assert.Throws<ObjectDisposedException>(() => pool.Prewarm(library));
            Assert.DoesNotThrow(() => pool.Dispose());
            Assert.AreEqual(destroyed, pool.DestroyCount, "a second dispose destroys nothing more");
            Assert.AreEqual(0, pool.SweepDestroyed());
            Assert.IsFalse(pool.IsOwned(null));
        }

        [Test]
        public void ExternallyDestroyed_Pooled_AcquireSkipsTheDeadAndCounts()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 2);

            foreach (var child in ChildrenOf(pool.PoolRoot)) UnityEngine.Object.DestroyImmediate(child);
            Assert.AreEqual(2, pool.TotalInstanceCount, "destroyed instances stay counted until met or swept");

            var inst = Take(pool, Goblin);

            Assert.IsTrue(inst != null);
            Assert.AreEqual(2, pool.ExternallyDestroyedCount);
            Assert.AreEqual(3, pool.InstantiateCount, "both parked instances were dead, so one was created");
            Assert.AreEqual(1, pool.TotalInstanceCount);
            Assert.AreEqual(0, pool.PooledCount);
            Assert.AreEqual(1, pool.ActiveCount);
            Assert.AreEqual(0, pool.DestroyCount, "the pool did not destroy them; something else did");
        }

        [Test]
        public void ExternallyDestroyed_Pooled_SweepReconciles()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 3);

            var children = ChildrenOf(pool.PoolRoot);
            UnityEngine.Object.DestroyImmediate(children[0]);
            UnityEngine.Object.DestroyImmediate(children[2]);
            Assert.AreEqual(3, pool.TotalInstanceCount);

            Assert.AreEqual(2, pool.SweepDestroyed());

            Assert.AreEqual(1, pool.TotalInstanceCount);
            Assert.AreEqual(1, pool.PooledCount);
            Assert.AreEqual(1, pool.GetPooledCount(Goblin));
            Assert.AreEqual(2, pool.ExternallyDestroyedCount);
            Assert.AreEqual(0, pool.SweepDestroyed(), "nothing left to find");

            var inst = Take(pool, Goblin);
            Assert.IsTrue(inst != null);
            Assert.AreEqual(3, pool.InstantiateCount, "the surviving instance was reused");
            Assert.AreSame(children[1], inst);
        }

        [Test]
        public void ExternallyDestroyed_Acquired_ReleaseIgnoredAndSweepReconciles()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);

            var a = Take(pool, Goblin);
            var b = Take(pool, Goblin);
            UnityEngine.Object.DestroyImmediate(a);

            Assert.IsFalse(pool.Release(a), "a destroyed object cannot be identified");
            Assert.AreEqual(2, pool.ActiveCount, "counts are unchanged until the sweep");
            Assert.AreEqual(0, pool.ForeignReleaseCount);

            Assert.AreEqual(1, pool.SweepDestroyed());

            Assert.AreEqual(1, pool.ActiveCount);
            Assert.AreEqual(1, pool.GetActiveCount(Goblin));
            Assert.AreEqual(1, pool.TotalInstanceCount);
            Assert.AreEqual(1, pool.ExternallyDestroyedCount);

            Assert.IsTrue(pool.Release(b));
            Assert.AreEqual(1, pool.GetPooledCount(Goblin));
            Assert.AreEqual(0, pool.ActiveCount);
        }

        // ---- caps and admission (e) ---------------------------------------------------------

        [Test]
        public void MaxPoolSize_ReleaseBeyondTheCapDestroysTheSurplus()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver, maxPoolSize: 2);

            var held = new List<GameObject>();
            for (int i = 0; i < 4; i++) held.Add(Take(pool, Goblin));
            Assert.AreEqual(4, pool.InstantiateCount, "the cap does not bound acquired instances");

            for (int i = 0; i < 4; i++) Assert.IsTrue(pool.Release(held[i]));

            Assert.AreEqual(2, pool.GetPooledCount(Goblin));
            Assert.AreEqual(2, pool.DestroyCount);
            Assert.AreEqual(2, pool.TotalInstanceCount);
            Assert.IsTrue(held[0] != null);
            Assert.IsTrue(held[1] != null);
            Assert.IsTrue(held[2] == null, "the third release exceeded the cap and was destroyed");
            Assert.IsTrue(held[3] == null);

            Take(pool, Goblin);
            Take(pool, Goblin);
            Assert.AreEqual(4, pool.InstantiateCount, "the two kept instances serve the next two acquires");
        }

        [Test]
        public void MaxActivePerKey_FullBudgetReturnsNullAndCounts_ReleaseFreesASlot()
        {
            var other = Key("npc", "orc");
            var (resolver, _) = OneKey(Goblin);
            resolver.Set(other, MakePrefab("orc", "orc"));
            var pool = NewPool(resolver, maxActivePerKey: 2);

            var a = Take(pool, Goblin);
            var b = Take(pool, Goblin);
            Assert.IsTrue(a != null && b != null);

            Assert.IsTrue(Take(pool, Goblin) == null);
            Assert.AreEqual(1, pool.AdmissionRejectedCount);
            Assert.IsTrue(Take(pool, Goblin) == null);
            Assert.AreEqual(2, pool.AdmissionRejectedCount);
            Assert.AreEqual(2, pool.InstantiateCount, "a rejected acquire creates nothing");
            Assert.AreEqual(2, pool.ActiveCount);
            Assert.AreEqual(0, pool.UnresolvedCount, "rejected is not unresolved");

            Assert.IsTrue(Take(pool, other) != null, "the budget is per key");

            Assert.IsTrue(pool.Release(a));
            var c = Take(pool, Goblin);
            Assert.IsTrue(c != null);
            Assert.AreSame(a, c);
            Assert.AreEqual(2, pool.AdmissionRejectedCount);
            Assert.AreEqual(2, pool.GetActiveCount(Goblin));
        }

        // ---- resolver change (f) -------------------------------------------------------------

        [Test]
        public void ResolverChange_AcquireDestroysParkedOldInstances_AndOldAcquiredIsDestroyedOnRelease()
        {
            var resolver = new TestPrefabResolver();
            var prefabA = MakePrefab("A", "A");
            var prefabB = MakePrefab("B", "B");
            resolver.Set(Goblin, prefabA);
            var pool = NewPool(resolver);

            pool.Prewarm(Goblin, 3);
            var oldAcquired = Take(pool, Goblin);
            var oldParked = ChildrenOf(pool.PoolRoot);
            Assert.AreEqual(2, oldParked.Count);

            // Same prefab again: nothing is destroyed.
            Assert.IsTrue(pool.Release(oldAcquired));
            oldAcquired = Take(pool, Goblin);
            Assert.AreEqual(0, pool.DestroyCount);

            resolver.Set(Goblin, prefabB);
            var fresh = Take(pool, Goblin);

            Assert.AreEqual("B", fresh.GetComponent<PoolingLifecycleProbe>().Label, "the new acquire uses the new prefab");
            foreach (var old in oldParked) Assert.IsTrue(old == null, "parked instances of the old prefab are destroyed");
            Assert.AreEqual(2, pool.DestroyCount);
            Assert.AreEqual(4, pool.InstantiateCount);
            Assert.AreEqual(2, pool.TotalInstanceCount, "the old acquired instance and the new one");
            Assert.AreEqual(0, pool.PooledCount);

            Assert.IsTrue(oldAcquired != null, "an acquired old instance keeps running");
            Assert.AreEqual("A", oldAcquired.GetComponent<PoolingLifecycleProbe>().Label);

            Assert.IsTrue(pool.Release(oldAcquired), "the release is accepted");
            Assert.IsTrue(oldAcquired == null, "but the old-prefab instance is destroyed, not pooled");
            Assert.AreEqual(3, pool.DestroyCount);
            Assert.AreEqual(0, pool.PooledCount);
            Assert.AreEqual(1, pool.TotalInstanceCount);
            Assert.AreEqual(1, pool.ActiveCount);

            Assert.IsTrue(pool.Release(fresh));
            Assert.AreSame(fresh, Take(pool, Goblin), "the new-prefab instance is pooled normally");
        }

        [Test]
        public void ResolverChange_PrewarmReplacesTheParkedInstances()
        {
            var resolver = new TestPrefabResolver();
            var prefabA = MakePrefab("A", "A");
            var prefabB = MakePrefab("B", "B");
            resolver.Set(Goblin, prefabA);
            var pool = NewPool(resolver);

            pool.Prewarm(Goblin, 2);
            var oldParked = ChildrenOf(pool.PoolRoot);

            resolver.Set(Goblin, prefabB);
            Assert.AreEqual(2, pool.Prewarm(Goblin, 2));

            foreach (var old in oldParked) Assert.IsTrue(old == null);
            Assert.AreEqual(2, pool.DestroyCount);
            Assert.AreEqual(4, pool.InstantiateCount);
            Assert.AreEqual(2, pool.TotalInstanceCount);

            var now = ChildrenOf(pool.PoolRoot);
            Assert.AreEqual(2, now.Count);
            foreach (var go in now) Assert.AreEqual("B", go.GetComponent<PoolingLifecycleProbe>().Label);
        }

        [Test]
        public void ResolverLosingTheKey_AcquireReturnsNullButParkedInstancesStay()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 2);

            resolver.Remove(Goblin);

            Assert.IsTrue(Take(pool, Goblin) == null);
            Assert.AreEqual(1, pool.UnresolvedCount);
            Assert.AreEqual(2, pool.GetPooledCount(Goblin));
            Assert.AreEqual(0, pool.DestroyCount);
        }

        // ---- ownership queries ---------------------------------------------------------------

        [Test]
        public void OwnershipQueries_FollowTheInstanceThroughItsLifeAndRenames()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            var plain = Track(new GameObject("plain"));
            var elsewhere = Track(new GameObject("elsewhere")).transform;

            var inst = Take(pool, Goblin);
            Assert.IsTrue(pool.IsOwned(inst));
            Assert.IsTrue(pool.IsAcquired(inst));
            Assert.IsTrue(pool.TryGetKey(inst, out var key));
            Assert.IsTrue(key == Goblin);

            inst.name = "renamed by the host";
            inst.transform.SetParent(elsewhere, false);
            Assert.IsTrue(pool.IsOwned(inst), "ownership is a component, not a name or a parent");

            Assert.IsTrue(pool.Release(inst));
            Assert.IsTrue(pool.IsOwned(inst));
            Assert.IsFalse(pool.IsAcquired(inst));

            Assert.IsFalse(pool.IsOwned(plain));
            Assert.IsFalse(pool.IsAcquired(plain));
            Assert.IsFalse(pool.TryGetKey(plain, out var none));
            Assert.IsFalse(none.IsValid);
            Assert.IsFalse(pool.IsOwned(null));

            Assert.AreEqual(0, pool.GetPooledCount(default));
            Assert.AreEqual(0, pool.GetActiveCount(default));
            Assert.AreEqual(0, pool.GetPooledCount(Key("unknown")));
        }

        // ---- dispose (i) ------------------------------------------------------------------

        [Test]
        public void Dispose_DestroyPolicy_DestroysOutstandingAcquiredAndParkedInstances()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 1);
            var acquired = Take(pool, Goblin);
            var parked = Take(pool, Goblin);
            Assert.IsTrue(pool.Release(parked));

            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape("disposed with 1 instance(s) still acquired; policy Destroy")));
            pool.Dispose();

            Assert.IsTrue(acquired == null);
            Assert.IsTrue(parked == null);
            Assert.AreEqual(2, pool.DestroyCount);
            Assert.AreEqual(0, pool.TotalInstanceCount);
            Assert.AreEqual(0, pool.ActiveCount);
            Assert.AreEqual(0, pool.PooledCount);
            Assert.IsTrue(pool.IsDisposed);
        }

        [Test]
        public void Dispose_DetachPolicy_LeavesOutstandingAcquiredAlive_DestroysParked()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver, disposePolicy: GameObjectViewPoolDisposePolicy.Detach);
            var other = NewPool(resolver);
            var acquired = Track(Take(pool, Goblin)); // detached on dispose: the fixture must clean it up
            var parked = Take(pool, Goblin);
            Assert.IsTrue(pool.Release(parked));

            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape("disposed with 1 instance(s) still acquired; policy Detach")));
            pool.Dispose();

            Assert.IsTrue(acquired != null, "the host owns the detached instance now");
            Assert.IsTrue(acquired.activeSelf);
            Assert.IsTrue(parked == null);
            Assert.AreEqual(1, pool.DestroyCount, "only the parked instance was destroyed");

            foreach (var behaviour in acquired.GetComponents<MonoBehaviour>())
                Assert.AreNotEqual("PooledViewInstance", behaviour.GetType().Name, "the pool dropped its record");

            Assert.IsFalse(other.Release(acquired), "another pool sees it as foreign");
            Assert.AreEqual(1, other.ForeignReleaseCount);
            Assert.IsTrue(acquired != null);
            Assert.IsTrue(acquired.activeSelf);
        }

        [Test]
        public void Dispose_OwnedRoot_IsDestroyed()
        {
            var (resolver, _) = OneKey(Goblin);
            var pool = NewPool(resolver);
            pool.Prewarm(Goblin, 2);
            var root = pool.PoolRoot;
            Assert.IsTrue(pool.OwnsPoolRoot);
            Assert.IsTrue(root != null);

            pool.Dispose();

            Assert.IsTrue(root == null, "the pool destroys the root it created");
            Assert.AreEqual(2, pool.DestroyCount);
        }

        [Test]
        public void Dispose_CallerRoot_IsKeptAndEmptied()
        {
            var (resolver, _) = OneKey(Goblin);
            var callerRoot = Track(new GameObject("callerRoot"));
            var pool = NewPool(resolver, callerRoot.transform);
            pool.Prewarm(Goblin, 2);

            Assert.IsFalse(pool.OwnsPoolRoot);
            Assert.AreSame(callerRoot.transform, pool.PoolRoot);
            Assert.AreEqual(2, callerRoot.transform.childCount);

            pool.Dispose();

            Assert.IsTrue(callerRoot != null, "a caller-supplied root belongs to the caller");
            Assert.AreEqual(0, callerRoot.transform.childCount, "but the pool removed its own instances");
        }
    }
}
