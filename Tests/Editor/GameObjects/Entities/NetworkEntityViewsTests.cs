using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.View;
using NUnit.Framework;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities.Tests.Editor
{
    public sealed class NetworkEntityViewsTests : EntityTestRig
    {
        [Test]
        public void Spawn_AcquiresFromPool_AndRaisesSpawnedOnce()
        {
            // Expected: 1 active pooled view, 1 registered entity, Spawned raised once and the
            // entity already carried id "p1", isLocal true, type "player" when the handler ran.
            Views.Spawn("p1", true, "player");

            Assert.That(Pool.ActiveCount, Is.EqualTo(1));
            Assert.That(Registry.Count, Is.EqualTo(1));
            Assert.That(Registry.TryGet("p1", out var entity), Is.True);
            Assert.That(entity.IsSpawned, Is.True);
            Assert.That(entity.Id, Is.EqualTo("p1"));
            Assert.That(entity.IsLocal, Is.True);
            Assert.That(entity.EntityType, Is.EqualTo("player"));

            var recorder = RecorderOf(entity);
            Assert.That(recorder.Spawned, Is.EqualTo(1));
            Assert.That(recorder.SpawnId, Is.EqualTo("p1"));
            Assert.That(recorder.SpawnIsLocal, Is.True);
            Assert.That(recorder.SpawnType, Is.EqualTo("player"));
            Assert.That(Views.UnresolvedSpawns, Is.EqualTo(0));
        }

        [Test]
        public void SetState_WithHeight_RaisesStateChangedWithValues()
        {
            // Expected: x 1.5, y 2.5, z 3.5, hp 40, maxHp 50 stored; StateChanged raised once.
            var entity = Spawn("p1");

            Views.SetState("p1", 1.5f, 2.5f, 3.5f, 40, 50);

            var recorder = RecorderOf(entity);
            Assert.That(recorder.StateChanged, Is.EqualTo(1));
            Assert.That(entity.X, Is.EqualTo(1.5f));
            Assert.That(entity.Y, Is.EqualTo(2.5f));
            Assert.That(entity.Z, Is.EqualTo(3.5f));
            Assert.That(entity.Hp, Is.EqualTo(40));
            Assert.That(entity.MaxHp, Is.EqualTo(50));
        }

        [Test]
        public void SetState_WithoutHeight_RaisesNothing()
        {
            // The binder calls this overload and then the one with height. Expected: nothing raised
            // and nothing stored here, so each state change is seen once.
            var entity = Spawn("p1");

            ((IEntityView)Views).SetState("p1", 9f, 9f, 11, 12);

            Assert.That(RecorderOf(entity).StateChanged, Is.EqualTo(0));
            Assert.That(entity.X, Is.EqualTo(0f));
            Assert.That(entity.Hp, Is.EqualTo(0));
        }

        [Test]
        public void SetPose_RaisesPoseChangedWithValues()
        {
            // Expected: facing 1234, action Attacking, actionSeq 5 stored; PoseChanged raised once.
            var entity = Spawn("p1");

            Views.SetPose("p1", 1234u, EntityAction.Attacking, 5u);

            Assert.That(RecorderOf(entity).PoseChanged, Is.EqualTo(1));
            Assert.That(entity.FacingBrad, Is.EqualTo(1234u));
            Assert.That(entity.Action, Is.EqualTo(EntityAction.Attacking));
            Assert.That(entity.ActionSeq, Is.EqualTo(5u));
        }

        [Test]
        public void Despawn_RaisesOnce_Unregisters_AndReturnsViewToPool()
        {
            // Expected: Despawned once, with the last values still readable inside the handler (hp 40);
            // afterwards the entity is unbound, the registry is empty, the pool has 0 active and
            // 1 parked view, and a late state call raises nothing.
            var entity = Spawn("p1");
            Views.SetState("p1", 1f, 2f, 3f, 40, 50);

            Views.Despawn("p1");

            var recorder = RecorderOf(entity);
            Assert.That(recorder.Despawned, Is.EqualTo(1));
            Assert.That(recorder.DespawnId, Is.EqualTo("p1"));
            Assert.That(recorder.DespawnHp, Is.EqualTo(40));
            Assert.That(entity.IsSpawned, Is.False);
            Assert.That(entity.Id, Is.Null);
            Assert.That(Registry.Count, Is.EqualTo(0));
            Assert.That(Registry.TryGet("p1", out _), Is.False);
            Assert.That(Pool.ActiveCount, Is.EqualTo(0));
            Assert.That(Pool.PooledCount, Is.EqualTo(1));

            Views.SetState("p1", 5f, 5f, 5f, 1, 1);
            Assert.That(recorder.StateChanged, Is.EqualTo(1));
        }

        [Test]
        public void Despawn_OfUnknownId_IsIgnored()
        {
            // Expected: nothing happens, no exception, pool and registry unchanged.
            Spawn("p1");

            Assert.DoesNotThrow(() => Views.Despawn("never-spawned"));
            Assert.DoesNotThrow(() => Views.Despawn(null));

            Assert.That(Registry.Count, Is.EqualTo(1));
            Assert.That(Pool.ActiveCount, Is.EqualTo(1));
        }

        [Test]
        public void Spawn_OfUnresolvedOrEmptyType_CountsUnresolved_AndCreatesNothing()
        {
            // Expected: "dragon" has no prefab -> 1; empty type -> 2. No view, no entity.
            Views.Spawn("x", false, "dragon");
            Assert.That(Views.UnresolvedSpawns, Is.EqualTo(1));

            Views.Spawn("y", false, "");
            Assert.That(Views.UnresolvedSpawns, Is.EqualTo(2));

            Assert.That(Registry.Count, Is.EqualTo(0));
            Assert.That(Pool.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void PooledReuse_StartsWithCleanState()
        {
            // Expected: the second entity reuses the object (1 instantiate in total) and sees none of
            // the first one's id, flags, position, health, facing or action.
            var first = Spawn("a", "player", true);
            Views.SetState("a", 1f, 2f, 3f, 40, 50);
            Views.SetPose("a", 999u, EntityAction.Attacking, 7u);
            Views.Despawn("a");

            var second = Spawn("b", "player", false);

            Assert.That(second, Is.SameAs(first));
            Assert.That(Pool.InstantiateCount, Is.EqualTo(1));
            Assert.That(second.Id, Is.EqualTo("b"));
            Assert.That(second.IsLocal, Is.False);
            Assert.That(second.X, Is.EqualTo(0f));
            Assert.That(second.Y, Is.EqualTo(0f));
            Assert.That(second.Z, Is.EqualTo(0f));
            Assert.That(second.Hp, Is.EqualTo(0));
            Assert.That(second.MaxHp, Is.EqualTo(0));
            Assert.That(second.FacingBrad, Is.EqualTo(0u));
            Assert.That(second.Action, Is.EqualTo(EntityAction.Unspecified));
            Assert.That(second.ActionSeq, Is.EqualTo(0u));
        }

        [Test]
        public void SpawnOfLiveId_DespawnsTheOldViewFirst()
        {
            // Expected: Despawned 1, Spawned 2 on the (reused) object; one live entity, one active view.
            var entity = Spawn("a");

            Views.Spawn("a", false, "player");

            var recorder = RecorderOf(entity);
            Assert.That(recorder.Despawned, Is.EqualTo(1));
            Assert.That(recorder.Spawned, Is.EqualTo(2));
            Assert.That(Registry.Count, Is.EqualTo(1));
            Assert.That(Pool.ActiveCount, Is.EqualTo(1));
            Assert.That(Registry.TryGet("a", out var live), Is.True);
            Assert.That(live.IsSpawned, Is.True);
        }

        [Test]
        public void Clear_DespawnsEveryLiveEntity()
        {
            // Expected: three entities spawned, then 0 registered, 0 active views, 3 Despawned events.
            var a = Spawn("a");
            var b = Spawn("b", "mob");
            var c = Spawn("c");

            Views.Clear();

            Assert.That(Registry.Count, Is.EqualTo(0));
            Assert.That(Pool.ActiveCount, Is.EqualTo(0));
            Assert.That(RecorderOf(a).Despawned, Is.EqualTo(1));
            Assert.That(RecorderOf(b).Despawned, Is.EqualTo(1));
            Assert.That(RecorderOf(c).Despawned, Is.EqualTo(1));
        }

        [Test]
        public void Dispose_DespawnsEverything_AndIgnoresLaterSpawns()
        {
            // Expected: 0 registered, 0 active after Dispose; a spawn afterwards creates nothing.
            Spawn("a");

            Views.Dispose();
            Views.Spawn("late", false, "player");

            Assert.That(Registry.Count, Is.EqualTo(0));
            Assert.That(Pool.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void TransformSink_IsRegisteredOnSpawn_AndUnregisteredOnDespawn()
        {
            // Expected: sink.Count 1 after spawn, 0 after despawn.
            var sink = new GameObjectTransformSink();
            var views = new NetworkEntityViews(Pool, Registry, sink);

            views.Spawn("a", false, "player");
            Assert.That(sink.Count, Is.EqualTo(1));

            views.Despawn("a");
            Assert.That(sink.Count, Is.EqualTo(0));
        }

        [Test]
        public void SetState_WithHeight_MovesTheInstanceToUnity_XZPlusPivotY()
        {
            // Wire (x 10, y 20, z 30) maps to Unity (x, z + PivotHeight, y). PivotHeight is set to 0.5
            // so the expected height is 30.5 whatever the default is. Expected position (10, 30.5, 20).
            var sink = new GameObjectTransformSink { PivotHeight = 0.5f };
            var views = new NetworkEntityViews(Pool, Registry, sink);
            views.Spawn("a", false, "player");
            Assert.That(Registry.TryGet("a", out var entity), Is.True);

            views.SetState("a", 10f, 20f, 30f, 1, 1);

            var expected = new Vector3(10f, 30.5f, 20f);
            Assert.That((entity.transform.position - expected).sqrMagnitude, Is.LessThan(1e-8f),
                $"expected {expected}, was {entity.transform.position}");
            Assert.That(RecorderOf(entity).StateChanged, Is.EqualTo(1));
        }

        [Test]
        public void SetState_WithHeight_AlreadyMovedTheInstance_WhenTheStateHandlerRuns()
        {
            // Expected: the handler reads the new position, not the previous one (x 4, y 6, z 5, pivot 0).
            var sink = new GameObjectTransformSink { PivotHeight = 0f };
            var views = new NetworkEntityViews(Pool, Registry, sink);
            views.Spawn("a", false, "player");
            Assert.That(Registry.TryGet("a", out var entity), Is.True);
            Vector3 seen = Vector3.one * -1f;
            entity.StateChanged += e => seen = e.transform.position;

            views.SetState("a", 4f, 6f, 5f, 1, 1);

            Assert.That((seen - new Vector3(4f, 5f, 6f)).sqrMagnitude, Is.LessThan(1e-8f), $"was {seen}");
        }

        [Test]
        public void SetPose_WritesTheFacingToTheSink_AndZeroFacingWritesNothing()
        {
            // Expected: brad 16385 gives the yaw FacingCodec decodes; a following brad 0 ("not sent")
            // keeps that rotation. PoseChanged is raised for both calls.
            var sink = new GameObjectTransformSink();
            var views = new NetworkEntityViews(Pool, Registry, sink);
            views.Spawn("a", false, "player");
            Assert.That(Registry.TryGet("a", out var entity), Is.True);
            Assert.That(FacingCodec.TryToUnityYaw(16385u, out float yaw), Is.True);
            var expected = Quaternion.Euler(0f, yaw, 0f);

            views.SetPose("a", 16385u, EntityAction.Moving, 0u);
            Assert.That(Quaternion.Angle(entity.transform.rotation, expected), Is.LessThan(0.01f));

            views.SetPose("a", 0u, EntityAction.Idle, 0u);
            Assert.That(Quaternion.Angle(entity.transform.rotation, expected), Is.LessThan(0.01f));
            Assert.That(RecorderOf(entity).PoseChanged, Is.EqualTo(2));
        }

        [Test]
        public void WithoutASink_NoTransformIsWritten_ButEntitiesStillNotify()
        {
            // Expected: the Views from the rig has no sink: position stays at the spawn position
            // (0, 0, 0) and StateChanged is still raised once.
            var entity = Spawn("a");
            var before = entity.transform.position;

            Views.SetState("a", 10f, 20f, 30f, 1, 1);

            Assert.That(entity.transform.position, Is.EqualTo(before));
            Assert.That(RecorderOf(entity).StateChanged, Is.EqualTo(1));
        }

        [Test]
        public void PrefabWithoutEntityComponent_GetsOne()
        {
            // Expected: the spawn still produces a registered, bound entity.
            Resolver.Set("npc", MakePrefab("prefab-npc", withEntity: false));

            Views.Spawn("n1", false, "npc");

            Assert.That(Registry.TryGet("n1", out var entity), Is.True);
            Assert.That(entity.Id, Is.EqualTo("n1"));
            Assert.That(Views.UnresolvedSpawns, Is.EqualTo(0));
        }
    }
}
