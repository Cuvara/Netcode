using System.Collections;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.GameObjects.Tests.PlayMode
{
    /// <summary>
    /// Drives <see cref="NetworkWorldPresenter"/> through real Unity frames: a synthetic snapshot
    /// stream is applied to a fake session's world, the presenter's own <c>Update</c> feeds the
    /// shared core, and the pooled GameObject views are asserted afterwards. No server, no network.
    /// </summary>
    public sealed class NetworkWorldPresenterPlayModeTests : EntityRig
    {
        private const string LocalId = "local-user";
        private const int SettleFrames = 3;

        private FakePresentationSession _session;
        private FixedViewClock _clock;
        private WorldViewBinder _binder;
        private GameObject _host;
        private NetworkWorldPresenter _presenter;

        [SetUp]
        public void SetUp()
        {
            _session = new FakePresentationSession(LocalId);
            _clock = new FixedViewClock();
            _binder = new WorldViewBinder(Views, null, _clock);
            _host = Track(new GameObject("presenter"));
            _presenter = _host.AddComponent<NetworkWorldPresenter>();
        }

        private static ResolvedEntity Entity(string id, string type, float x, float y) =>
            new ResolvedEntity(id, type, x, y, 100, 100);

        private void Apply(long tick, bool full, ResolvedEntity[] entities, string[] removed = null)
        {
            _clock.NowMs += 33.0;
            _session.World.Apply(new ResolvedSnapshot(tick, 0L, full, entities, removed ?? new string[0]));
        }

        [UnityTest]
        public IEnumerator LocalEntity_SpawnsThroughThePool_AndFollowsSnapshotsAcrossFrames()
        {
            Apply(1L, true, new[] { Entity(LocalId, "player", 0f, 0f) });
            _presenter.Initialize(_session, _binder);

            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(Registry.TryGet(LocalId, out var entity), Is.True, "the local entity must be spawned");
            Assert.That(entity.IsLocal, Is.True);
            Assert.That(entity.EntityType, Is.EqualTo("player"));
            Assert.That(entity.gameObject.activeSelf, Is.True, "a spawned view is active");
            Assert.That(Pool.ActiveCount, Is.EqualTo(1));
            Assert.That(entity.transform.position, Is.EqualTo(new Vector3(0f, 1f, 0f)));

            Apply(2L, false, new[] { Entity(LocalId, "player", 5f, 6f) });

            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(entity.transform.position, Is.EqualTo(new Vector3(5f, 1f, 6f)),
                "wire (x, y) must land at Unity (x, PivotHeight, y)");
            Assert.That(entity.X, Is.EqualTo(5f));
            Assert.That(entity.Y, Is.EqualTo(6f));
            Assert.That(Pool.InstantiateCount, Is.EqualTo(1), "moving must not create views");
        }

        [UnityTest]
        public IEnumerator RemoteEntity_SpawnsAtItsSnapshotPosition()
        {
            Apply(1L, true, new[]
            {
                Entity(LocalId, "player", 0f, 0f),
                Entity("mob-1", "mob", 2f, 3f),
            });
            _presenter.Initialize(_session, _binder);

            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(Registry.TryGet("mob-1", out var mob), Is.True, "a remote entity must be spawned");
            Assert.That(mob.IsLocal, Is.False);
            Assert.That(mob.EntityType, Is.EqualTo("mob"));
            Assert.That(mob.transform.position, Is.EqualTo(new Vector3(2f, 1f, 3f)));
            Assert.That(Registry.Count, Is.EqualTo(2));
            Assert.That(Sink.Count, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator RemovedEntity_Despawns_AndItsViewReturnsToThePool()
        {
            Apply(1L, true, new[]
            {
                Entity(LocalId, "player", 0f, 0f),
                Entity("mob-1", "mob", 2f, 3f),
            });
            _presenter.Initialize(_session, _binder);
            for (int i = 0; i < SettleFrames; i++) yield return null;
            Assert.That(Registry.TryGet("mob-1", out var mob), Is.True);
            var mobObject = mob.gameObject;

            Apply(2L, false, new ResolvedEntity[0], new[] { "mob-1" });
            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(Registry.TryGet("mob-1", out _), Is.False, "the entity must leave the registry");
            Assert.That(Registry.TryGet(LocalId, out _), Is.True, "the other entity is untouched");
            Assert.That(mob.IsSpawned, Is.False, "the pooled entity is cleared");
            Assert.That(mobObject != null, Is.True, "pooling parks the view; it does not destroy it");
            Assert.That(mobObject.activeSelf, Is.False, "a parked view is inactive");
            Assert.That(Pool.ActiveCount, Is.EqualTo(1));
            Assert.That(Pool.PooledCount, Is.EqualTo(1));
            Assert.That(Sink.Count, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ADespawnedView_IsReusedByTheNextSpawn_WithoutInstantiating()
        {
            Apply(1L, true, new[]
            {
                Entity(LocalId, "player", 0f, 0f),
                Entity("mob-1", "mob", 2f, 3f),
            });
            _presenter.Initialize(_session, _binder);
            for (int i = 0; i < SettleFrames; i++) yield return null;
            Assert.That(Registry.TryGet("mob-1", out var first), Is.True);
            var firstObject = first.gameObject;
            Assert.That(Pool.InstantiateCount, Is.EqualTo(2), "one player view and one mob view");

            Apply(2L, false, new ResolvedEntity[0], new[] { "mob-1" });
            for (int i = 0; i < SettleFrames; i++) yield return null;

            Apply(3L, false, new[] { Entity("mob-2", "mob", 7f, 8f) });
            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(Registry.TryGet("mob-2", out var second), Is.True);
            Assert.That(second.gameObject, Is.EqualTo(firstObject), "the parked mob view must be reused");
            Assert.That(second.Id, Is.EqualTo("mob-2"), "the reused view carries the new server id");
            Assert.That(Registry.TryGet("mob-1", out _), Is.False);
            Assert.That(second.transform.position, Is.EqualTo(new Vector3(7f, 1f, 8f)));
            Assert.That(Pool.InstantiateCount, Is.EqualTo(2), "reuse must not instantiate");
        }

        [UnityTest]
        public IEnumerator OutsideTheWorld_NothingSpawns_UntilTheSessionEntersTheWorld()
        {
            _session.InWorld = false;
            Apply(1L, true, new[] { Entity(LocalId, "player", 4f, 4f) });
            _presenter.Initialize(_session, _binder);

            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(Registry.Count, Is.EqualTo(0), "frames outside the world spawn nothing");
            Assert.That(Pool.ActiveCount, Is.EqualTo(0));

            _session.InWorld = true;
            for (int i = 0; i < SettleFrames; i++) yield return null;

            Assert.That(Registry.TryGet(LocalId, out var entity), Is.True);
            Assert.That(entity.transform.position, Is.EqualTo(new Vector3(4f, 1f, 4f)));
        }

        [UnityTest]
        public IEnumerator DestroyingThePresenter_ReleasesTheSessionSubscription()
        {
            Apply(1L, true, new[] { Entity(LocalId, "player", 0f, 0f) });
            _presenter.Initialize(_session, _binder);
            for (int i = 0; i < SettleFrames; i++) yield return null;
            Assert.That(_session.ReconnectedSubscribers, Is.EqualTo(1));
            Assert.That(_presenter.Core, Is.Not.Null);

            UnityEngine.Object.Destroy(_host);
            for (int i = 0; i < 2; i++) yield return null;

            Assert.That(_session.ReconnectedSubscribers, Is.EqualTo(0),
                "OnDestroy must dispose the core, which drops its Reconnected subscription");
        }
    }
}
