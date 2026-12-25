using System.Collections.Generic;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation.Projectiles;
using NUnit.Framework;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Projectiles.Tests.Editor
{
    /// <summary>
    /// EditMode tests of <see cref="PredictedProjectileViews"/> over a real
    /// <see cref="GameObjectViewPool"/> and a real <see cref="ProjectilePredictor"/>. The prefab is
    /// an inactive scene object used as the Instantiate template. Pool destroys are immediate in
    /// EditMode, so a destroyed instance compares equal to null at once.
    /// </summary>
    public sealed class PredictedProjectileViewsTests
    {
        private const int TickRate = 60;
        private const float Dt = 1f / TickRate;
        private const float Speed = 20f;
        private const float Radius = 0.2f;
        private const float Range = 30f;

        private static readonly ViewPrefabKey Key = new ViewPrefabKey("projectile", "bolt");
        private static readonly Vec3 Origin = new Vec3(0f, 0f, 1f);
        private static readonly Vec3 Aim = new Vec3(10f, 0f, 1f);

        private sealed class SingleResolver : IViewPrefabResolver
        {
            public GameObject Prefab;

            public bool TryResolve(string entityType, string contentId, out GameObject prefab)
            {
                prefab = Prefab;
                return prefab != null && entityType == "projectile";
            }
        }

        private GameObject _prefab;
        private SingleResolver _resolver;
        private GameObjectViewPool _pool;
        private ProjectilePredictor _predictor;
        private PredictedProjectileViews _views;
        private List<PredictedProjectileEnd> _ended;

        [SetUp]
        public void SetUp()
        {
            _prefab = new GameObject("projectile-prefab");
            _prefab.SetActive(false);
            _resolver = new SingleResolver { Prefab = _prefab };
            _pool = new GameObjectViewPool(_resolver, maxPoolSize: 16);
            _predictor = new ProjectilePredictor(TickRate);
            _views = new PredictedProjectileViews(_pool, Key, _predictor);
            _ended = new List<PredictedProjectileEnd>();
            _views.Ended += _ended.Add;
        }

        [TearDown]
        public void TearDown()
        {
            _views.Dispose();
            _pool.Dispose();
            if (_prefab != null) Object.DestroyImmediate(_prefab);
        }

        private uint Fire() => _predictor.Fire(Origin, Aim, Speed, Radius, Range);

        // ---- construction --------------------------------------------------------------

        [Test]
        public void Constructor_RejectsNullPoolNullPredictorAndInvalidKey()
        {
            Assert.Throws<System.ArgumentNullException>(() => new PredictedProjectileViews(null, Key, _predictor));
            Assert.Throws<System.ArgumentNullException>(() => new PredictedProjectileViews(_pool, Key, null));
            Assert.Throws<System.ArgumentException>(() => new PredictedProjectileViews(_pool, default, _predictor));
        }

        // ---- live view -----------------------------------------------------------------

        [Test]
        public void Fire_ThenSync_ShowsOnePooledViewAtTheRenderPositionScaledFromRadius()
        {
            uint seq = Fire();
            Assert.That(seq, Is.EqualTo(1u));

            _views.Sync();

            Assert.That(_views.LiveCount, Is.EqualTo(1));
            Assert.That(_pool.ActiveCount, Is.EqualTo(1));
            Assert.That(_views.TryGetView(seq, out var view), Is.True);
            Assert.That(view.activeSelf, Is.True);
            Assert.That(_pool.IsAcquired(view), Is.True);

            Assert.That(_predictor.TryGet(seq, out var predicted), Is.True);
            var expected = new Vector3(predicted.RenderPosition.X, predicted.RenderPosition.Z, predicted.RenderPosition.Y);
            Assert.That((view.transform.position - expected).sqrMagnitude, Is.LessThan(1e-8f));
            Assert.That(view.transform.localScale.x, Is.EqualTo(Radius * 2f).Within(1e-5f));
            Assert.That(view.transform.localScale.y, Is.EqualTo(Radius * 2f).Within(1e-5f));
            Assert.That(_ended, Is.Empty);
        }

        [Test]
        public void ASecondSync_MovesTheSameViewAlongTheFlight()
        {
            uint seq = Fire();
            _views.Sync();
            _views.TryGetView(seq, out var view);
            float startX = view.transform.position.x;

            for (int i = 0; i < 6; i++) _predictor.Advance(Dt);
            _views.Sync();

            Assert.That(_views.TryGetView(seq, out var again), Is.True);
            Assert.That(again, Is.SameAs(view), "the view follows the shot; it is not re-acquired");
            Assert.That(view.transform.position.x, Is.GreaterThan(startX + 1f), "flew along +X");
            Assert.That(_pool.ActiveCount, Is.EqualTo(1));
        }

        [Test]
        public void TwoShots_GetTwoDistinctViews()
        {
            uint a = Fire();
            uint b = _predictor.Fire(Origin, new Vec3(0f, 10f, 1f), Speed, Radius, Range);

            _views.Sync();

            Assert.That(_views.LiveCount, Is.EqualTo(2));
            _views.TryGetView(a, out var viewA);
            _views.TryGetView(b, out var viewB);
            Assert.That(viewA, Is.Not.SameAs(viewB));

            _predictor.TryHandOver(a, "proj_a");
            _views.Sync();

            Assert.That(_views.LiveCount, Is.EqualTo(1));
            Assert.That(_views.TryGetView(b, out var stillB), Is.True);
            Assert.That(stillB, Is.SameAs(viewB), "the other shot keeps its view");
            Assert.That(_pool.IsAcquired(viewA), Is.False);
        }

        // ---- HandedOver ----------------------------------------------------------------

        [Test]
        public void Fire_LiveView_HandedOver_ViewIsPooledWithReasonAndEntityId()
        {
            uint seq = Fire();
            _views.Sync();
            _views.TryGetView(seq, out var view);
            var lastDrawn = view.transform.position;

            Assert.That(_predictor.TryHandOver(seq, "proj_77"), Is.True);
            Assert.That(_ended, Is.Empty, "the end is reported on the next Sync, not from inside the predictor event");
            _views.Sync();

            Assert.That(_ended.Count, Is.EqualTo(1));
            var end = _ended[0];
            Assert.That(end.SpawnSeq, Is.EqualTo(seq));
            Assert.That(end.Reason, Is.EqualTo(PredictedProjectileEndReason.HandedOver));
            Assert.That(end.EntityId, Is.EqualTo("proj_77"));
            Assert.That(end.HadView, Is.True);
            Assert.That((end.LastPosition - lastDrawn).sqrMagnitude, Is.LessThan(1e-8f));

            Assert.That(_views.LiveCount, Is.Zero);
            Assert.That(_pool.ActiveCount, Is.Zero);
            Assert.That(_pool.PooledCount, Is.EqualTo(1));
            Assert.That(_pool.IsAcquired(view), Is.False);
            Assert.That(view.activeSelf, Is.False, "parked views are inactive");
            Assert.That(_views.TryGetView(seq, out _), Is.False);
        }

        [Test]
        public void HandedOver_OneOfTwoShots_EndsOnlyThatShot()
        {
            uint first = Fire();
            uint second = Fire();
            _views.Sync();

            _predictor.TryHandOver(second, "proj_2");
            _views.Sync();

            Assert.That(_ended.Count, Is.EqualTo(1));
            Assert.That(_ended[0].SpawnSeq, Is.EqualTo(second));
            Assert.That(_ended[0].EntityId, Is.EqualTo("proj_2"));
            Assert.That(_views.TryGetView(first, out _), Is.True);
        }

        // ---- Unconfirmed ---------------------------------------------------------------

        [Test]
        public void Fire_LiveView_Timeout_Unconfirmed_ViewIsPooledWithNoEntityId()
        {
            _predictor.HandoverTimeoutSeconds = 0.25f;
            uint seq = Fire();
            _views.Sync();
            _views.TryGetView(seq, out var view);

            for (int i = 0; i < TickRate / 2; i++) _predictor.Advance(Dt);   // 0.5 s, past the timeout
            Assert.That(_predictor.Count, Is.Zero, "the predictor dropped the unclaimed shot");
            Assert.That(_ended, Is.Empty);
            _views.Sync();

            Assert.That(_ended.Count, Is.EqualTo(1));
            Assert.That(_ended[0].SpawnSeq, Is.EqualTo(seq));
            Assert.That(_ended[0].Reason, Is.EqualTo(PredictedProjectileEndReason.Unconfirmed));
            Assert.That(_ended[0].EntityId, Is.Null);
            Assert.That(_ended[0].HadView, Is.True);

            Assert.That(_views.LiveCount, Is.Zero);
            Assert.That(_pool.ActiveCount, Is.Zero);
            Assert.That(_pool.PooledCount, Is.EqualTo(1));
            Assert.That(_pool.IsAcquired(view), Is.False);
        }

        [Test]
        public void ShotThatEndsBeforeTheFirstSync_NeverGetsAView()
        {
            _predictor.HandoverTimeoutSeconds = 0.1f;
            Fire();
            for (int i = 0; i < TickRate / 2; i++) _predictor.Advance(Dt);

            _views.Sync();

            Assert.That(_ended, Is.Empty);
            Assert.That(_pool.InstantiateCount, Is.Zero);
            Assert.That(_views.LiveCount, Is.Zero);
        }

        // ---- Removed / Reset -----------------------------------------------------------

        [Test]
        public void PredictorReset_EndsTheViewAsRemoved()
        {
            uint seq = Fire();
            _views.Sync();

            _predictor.Reset();
            _views.Sync();

            Assert.That(_ended.Count, Is.EqualTo(1));
            Assert.That(_ended[0].SpawnSeq, Is.EqualTo(seq));
            Assert.That(_ended[0].Reason, Is.EqualTo(PredictedProjectileEndReason.Removed));
            Assert.That(_pool.ActiveCount, Is.Zero);
        }

        [Test]
        public void Clear_EndsEveryViewWithReset_AndStaysUsable()
        {
            Fire();
            Fire();
            _views.Sync();

            _views.Clear();

            Assert.That(_ended.Count, Is.EqualTo(2));
            Assert.That(_ended.TrueForAll(e => e.Reason == PredictedProjectileEndReason.Reset), Is.True);
            Assert.That(_views.LiveCount, Is.Zero);
            Assert.That(_pool.ActiveCount, Is.Zero);

            Fire();
            _views.Sync();
            Assert.That(_views.LiveCount, Is.EqualTo(3), "predictions the predictor still holds begin again after a clear");
        }

        // ---- prewarm: no Instantiate per shot ------------------------------------------

        [Test]
        public void Prewarm_CreatesParkedViews_AndShotsThenMakeNoInstantiate()
        {
            const int shots = 4;
            Assert.That(_views.Prewarm(shots), Is.EqualTo(shots));
            Assert.That(_pool.PooledCount, Is.EqualTo(shots));
            int instantiated = _pool.InstantiateCount;
            int total = _pool.TotalInstanceCount;

            var seqs = new List<uint>();
            for (int i = 0; i < shots; i++) seqs.Add(Fire());
            _views.Sync();

            Assert.That(_views.LiveCount, Is.EqualTo(shots));
            Assert.That(_pool.ActiveCount, Is.EqualTo(shots));
            Assert.That(_pool.PooledCount, Is.Zero);
            Assert.That(_pool.InstantiateCount, Is.EqualTo(instantiated), "no Instantiate for the shots");

            foreach (uint seq in seqs) _predictor.TryHandOver(seq, "proj_" + seq);
            _views.Sync();

            Assert.That(_ended.Count, Is.EqualTo(shots));
            Assert.That(_pool.PooledCount, Is.EqualTo(shots));
            Assert.That(_pool.InstantiateCount, Is.EqualTo(instantiated));
            Assert.That(_pool.TotalInstanceCount, Is.EqualTo(total));
        }

        [Test]
        public void AfterPrewarm_ManySequentialShotsReuseTheSameInstances()
        {
            _views.Prewarm(2);
            int instantiated = _pool.InstantiateCount;
            var seen = new HashSet<GameObject>();

            for (int i = 0; i < 25; i++)
            {
                uint seq = Fire();
                _views.Sync();
                Assert.That(_views.TryGetView(seq, out var view), Is.True);
                seen.Add(view);

                if (i % 2 == 0) _predictor.TryHandOver(seq, "proj_" + i);
                else for (int t = 0; t < TickRate + 10; t++) _predictor.Advance(Dt);   // past the 1 s default timeout
                _views.Sync();
            }

            Assert.That(_ended.Count, Is.EqualTo(25));
            Assert.That(_pool.InstantiateCount, Is.EqualTo(instantiated), "no Instantiate per shot after prewarm");
            Assert.That(_pool.DestroyCount, Is.Zero);
            Assert.That(seen.Count, Is.LessThanOrEqualTo(2), "only the prewarmed instances were ever drawn");
        }

        // ---- pool refusal --------------------------------------------------------------

        [Test]
        public void UnresolvablePrefab_TracksTheShotWithoutAView_AndStillReportsTheEnd()
        {
            _resolver.Prefab = null;
            uint seq = Fire();

            _views.Sync();
            Assert.That(_views.LiveCount, Is.Zero);
            Assert.That(_views.RejectedCount, Is.EqualTo(1));
            Assert.That(_pool.InstantiateCount, Is.Zero);

            _predictor.TryHandOver(seq, "proj_9");
            _views.Sync();

            Assert.That(_ended.Count, Is.EqualTo(1));
            Assert.That(_ended[0].Reason, Is.EqualTo(PredictedProjectileEndReason.HandedOver));
            Assert.That(_ended[0].EntityId, Is.EqualTo("proj_9"));
            Assert.That(_ended[0].HadView, Is.False);
        }

        // ---- handler isolation ---------------------------------------------------------

        [Test]
        public void AThrowingEndedHandler_IsLogged_AndDoesNotBreakTheNextViewEnd()
        {
            _views.Ended += _ => throw new System.InvalidOperationException("handler boom");
            uint a = Fire();
            uint b = Fire();
            _views.Sync();

            _predictor.TryHandOver(a, "proj_a");
            _predictor.TryHandOver(b, "proj_b");

            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("handler boom"));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("handler boom"));
            _views.Sync();

            Assert.That(_ended.Count, Is.EqualTo(2), "the first subscriber ran for both shots");
            Assert.That(_pool.ActiveCount, Is.Zero, "both views were released before any handler ran");
        }

        [Test]
        public void AThrowingEndedHandler_SubscribedFirst_DoesNotSkipLaterSubscribers()
        {
            // Expected: the thrower is first in the list; the recording handler after it still gets
            // the end, and the exception is logged once.
            _views.Ended -= _ended.Add;
            _views.Ended += _ => throw new System.InvalidOperationException("first boom");
            _views.Ended += _ended.Add;
            uint seq = Fire();
            _views.Sync();

            _predictor.TryHandOver(seq, "proj_1");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("first boom"));
            Assert.DoesNotThrow(() => _views.Sync());

            Assert.That(_ended.Count, Is.EqualTo(1), "the second subscriber still ran");
            Assert.That(_ended[0].SpawnSeq, Is.EqualTo(seq));
            Assert.That(_ended[0].Reason, Is.EqualTo(PredictedProjectileEndReason.HandedOver));
            Assert.That(_pool.ActiveCount, Is.Zero);
        }

        [Test]
        public void AnEndedHandler_CanBeRemoved_AndStopsReceiving()
        {
            var extra = new List<PredictedProjectileEnd>();
            System.Action<PredictedProjectileEnd> handler = extra.Add;
            _views.Ended += handler;
            _views.Ended -= handler;
            uint seq = Fire();
            _views.Sync();

            _predictor.TryHandOver(seq, "proj_1");
            _views.Sync();

            Assert.That(extra, Is.Empty);
            Assert.That(_ended.Count, Is.EqualTo(1));
        }

        [Test]
        public void AnEndedHandlerThatDisposes_DuringSync_DoesNotThrow_AndReleasesTheRest()
        {
            // Expected: two shots end in one Sync. The first end reaches the recorder, then the
            // handler disposes; the second shot's view is released silently and Sync returns.
            _views.Ended += _ => _views.Dispose();
            uint a = Fire();
            uint b = Fire();
            _views.Sync();
            _predictor.TryHandOver(a, "proj_a");
            _predictor.TryHandOver(b, "proj_b");

            Assert.DoesNotThrow(() => _views.Sync());

            Assert.That(_views.IsDisposed, Is.True);
            Assert.That(_ended.Count, Is.EqualTo(1), "no end event after the dispose");
            Assert.That(_views.LiveCount, Is.Zero);
            Assert.That(_pool.ActiveCount, Is.Zero);
            Assert.That(_pool.PooledCount, Is.EqualTo(2));
        }

        [Test]
        public void AnEndedHandlerThatClears_DuringSync_EndsTheRestOnceWithReset()
        {
            bool cleared = false;
            _views.Ended += _ =>
            {
                if (cleared) return;
                cleared = true;
                _views.Clear();
            };
            uint a = Fire();
            uint b = Fire();
            _views.Sync();
            _predictor.TryHandOver(a, "proj_a");
            _predictor.TryHandOver(b, "proj_b");

            Assert.DoesNotThrow(() => _views.Sync());

            Assert.That(_ended.Count, Is.EqualTo(2));
            Assert.That(_ended.FindAll(e => e.SpawnSeq == a).Count, Is.EqualTo(1));
            Assert.That(_ended.FindAll(e => e.SpawnSeq == b).Count, Is.EqualTo(1));
            Assert.That(_ended.FindAll(e => e.Reason == PredictedProjectileEndReason.Reset).Count, Is.EqualTo(1));
            Assert.That(_views.LiveCount, Is.Zero);
            Assert.That(_pool.ActiveCount, Is.Zero);
        }

        // ---- Dispose -------------------------------------------------------------------

        [Test]
        public void Dispose_ReleasesEveryView_RaisesNothing_AndUnsubscribes()
        {
            uint a = Fire();
            Fire();
            _views.Sync();
            Assert.That(_pool.ActiveCount, Is.EqualTo(2));

            _views.Dispose();

            Assert.That(_views.IsDisposed, Is.True);
            Assert.That(_views.LiveCount, Is.Zero);
            Assert.That(_pool.ActiveCount, Is.Zero);
            Assert.That(_pool.PooledCount, Is.EqualTo(2), "views went back to the pool, which the owner still holds");
            Assert.That(_ended, Is.Empty, "teardown raises no end events");

            // The predictor still fires its events; a disposed view set must not react or throw.
            Assert.DoesNotThrow(() => _predictor.TryHandOver(a, "proj_a"));
            Assert.DoesNotThrow(() => _views.Sync());
            Assert.DoesNotThrow(() => _views.Clear());
            Assert.That(_ended, Is.Empty);
            Assert.That(_views.Prewarm(4), Is.Zero);
        }

        [Test]
        public void Dispose_IsIdempotent_AndSurvivesADisposedPool()
        {
            Fire();
            _views.Sync();
            _pool.Dispose();

            Assert.DoesNotThrow(() => _views.Dispose());
            Assert.DoesNotThrow(() => _views.Dispose());
        }
    }
}
