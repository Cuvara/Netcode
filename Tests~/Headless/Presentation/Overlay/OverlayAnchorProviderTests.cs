using System;
using System.Collections.Generic;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Presentation.Overlay;
using Cuvara.Netcode.View;
using NUnit.Framework;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Tests.Headless.Presentation
{
    /// <summary>
    /// The overlay anchor provider: forwarding on both seams, projection with the height offset,
    /// culling, the lifecycle (despawn, reset) and the health fraction.
    /// </summary>
    public sealed class OverlayAnchorProviderTests
    {
        private static readonly OverlayAnchorSettings NoMargin = new OverlayAnchorSettings(2f, 0f, true);

        [Test]
        public void SinkCalls_AreForwardedToTheInnerSink()
        {
            var log = new List<string>();
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin, new LogSink(log));

            provider.SetPosition("a", 1f, 2f, 3f);
            provider.SetFacing("a", 9u);
            provider.Remove("a");

            Assert.That(log, Is.EqualTo(new[] { "sink.SetPosition:a:1:2:3", "sink.SetFacing:a:9", "sink.Remove:a" }));
        }

        [Test]
        public void ViewCalls_AreForwardedToTheInnerView()
        {
            var log = new List<string>();
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin, null, new LogView(log));

            provider.Spawn("a", true, "player");
            ((IEntityView)provider).SetState("a", 1f, 2f, 40, 50);
            provider.Despawn("a");

            Assert.That(log, Is.EqualTo(new[] { "view.Spawn:a:True:player", "view.SetState:a:40/50", "view.Despawn:a" }));
        }

        [Test]
        public void WithoutInnerSeams_EveryCallIsStillSafe()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);

            Assert.DoesNotThrow(() =>
            {
                provider.Spawn("a", false, "mob");
                ((IEntityView)provider).SetState("a", 0f, 0f, 1, 2);
                provider.SetPosition("a", 0f, 0f, 0f);
                provider.SetFacing("a", 1u);
                provider.Remove("a");
                provider.Despawn("a");
            });
        }

        [Test]
        public void NullProjector_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new OverlayAnchorProvider(null, NoMargin));
        }

        [Test]
        public void HeightOffset_IsAddedToTheFeetBeforeProjecting()
        {
            var projector = new FakeProjector();
            var provider = new OverlayAnchorProvider(projector, new OverlayAnchorSettings(2.5f, 0f, true));
            Spawn(provider, "a", false, "mob", 4f, 5f, 1f, 10, 10);

            provider.Refresh();

            Assert.That(projector.LastProjected, Is.EqualTo(new[] { 4f, 5f, 3.5f }));
        }

        [Test]
        public void ProjectedPoint_BecomesTheAnchor_WithTypeLocalityAndHealth()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            Spawn(provider, "a", true, "player", 100f, 200f, 0f, 30, 60);

            provider.Refresh();

            Assert.That(provider.Anchors.Count, Is.EqualTo(1));
            OverlayAnchor anchor = provider.Anchors[0];
            Assert.That(anchor.Id, Is.EqualTo("a"));
            Assert.That(anchor.Type, Is.EqualTo("player"));
            Assert.That(anchor.IsLocal, Is.True);
            Assert.That(anchor.ScreenX, Is.EqualTo(100f));
            Assert.That(anchor.ScreenY, Is.EqualTo(200f));
            Assert.That(anchor.OnScreen, Is.True);
            Assert.That(anchor.Hp, Is.EqualTo(30));
            Assert.That(anchor.MaxHp, Is.EqualTo(60));
            Assert.That(anchor.HealthFraction, Is.EqualTo(0.5f));
        }

        [Test]
        public void BehindTheCamera_HasNoAnchor()
        {
            var projector = new FakeProjector { Behind = true };
            var provider = new OverlayAnchorProvider(projector, NoMargin);
            Spawn(provider, "a", false, "mob", 1f, 1f, 0f, 1, 1);

            provider.Refresh();

            Assert.That(provider.Anchors, Is.Empty);
            Assert.That(provider.TryGetAnchor("a", out _), Is.False);
        }

        [Test]
        public void OutsideTheScreen_IsFlaggedNotDropped()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            Spawn(provider, "in", false, "mob", 100f, 100f, 0f, 1, 1);
            Spawn(provider, "out", false, "mob", 5000f, 100f, 0f, 1, 1);

            provider.Refresh();

            Assert.That(provider.Anchors.Count, Is.EqualTo(2));
            Assert.That(provider.TryGetAnchor("in", out OverlayAnchor inside) && inside.OnScreen, Is.True);
            Assert.That(provider.TryGetAnchor("out", out OverlayAnchor outside), Is.True);
            Assert.That(outside.OnScreen, Is.False);
            Assert.That(outside.ScreenX, Is.EqualTo(5000f), "an off-screen anchor keeps its projected position");
        }

        [Test]
        public void ScreenMargin_KeepsAnAnchorJustPastTheEdgeOnScreen()
        {
            var projector = new FakeProjector(); // 1000 x 500
            var provider = new OverlayAnchorProvider(projector, new OverlayAnchorSettings(0f, 20f, true));
            Spawn(provider, "edge", false, "mob", 1010f, 250f, 0f, 1, 1);
            Spawn(provider, "far", false, "mob", 1030f, 250f, 0f, 1, 1);

            provider.Refresh();

            Assert.That(Get(provider, "edge").OnScreen, Is.True);
            Assert.That(Get(provider, "far").OnScreen, Is.False);
        }

        [Test]
        public void NegativeMargin_IsTreatedAsZero()
        {
            Assert.That(new OverlayAnchorSettings(0f, -5f, true).ScreenMargin, Is.EqualTo(0f));
        }

        [Test]
        public void Despawn_RemovesTheAnchor()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            Spawn(provider, "a", false, "mob", 1f, 1f, 0f, 1, 1);
            provider.Refresh();
            Assert.That(provider.Anchors.Count, Is.EqualTo(1));

            provider.Despawn("a");
            provider.Refresh();

            Assert.That(provider.Anchors, Is.Empty);
            Assert.That(provider.TrackedCount, Is.EqualTo(0));
        }

        [Test]
        public void SinkRemove_RemovesTheAnchor()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            Spawn(provider, "a", false, "mob", 1f, 1f, 0f, 1, 1);

            provider.Remove("a");
            provider.Refresh();

            Assert.That(provider.Anchors, Is.Empty);
        }

        [Test]
        public void Reset_ClearsEverything_AndAnEntityCanSpawnAgain()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            Spawn(provider, "a", false, "mob", 1f, 1f, 0f, 1, 1);
            Spawn(provider, "b", false, "mob", 2f, 2f, 0f, 1, 1);
            provider.Refresh();

            provider.Reset();

            Assert.That(provider.Anchors, Is.Empty, "the list is cleared at once, before the next refresh");
            Assert.That(provider.TrackedCount, Is.EqualTo(0));
            provider.Refresh();
            Assert.That(provider.Anchors, Is.Empty);

            Spawn(provider, "a", false, "mob", 3f, 3f, 0f, 1, 1);
            provider.Refresh();
            Assert.That(provider.Anchors.Count, Is.EqualTo(1));
        }

        [Test]
        public void LocalPlayer_IsExcluded_WhenTheSettingsSayNo()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), new OverlayAnchorSettings(2f, 0f, false));
            Spawn(provider, "me", true, "player", 1f, 1f, 0f, 1, 1);
            Spawn(provider, "other", false, "player", 2f, 2f, 0f, 1, 1);

            provider.Refresh();

            Assert.That(provider.TryGetAnchor("me", out _), Is.False);
            Assert.That(provider.TryGetAnchor("other", out _), Is.True);
        }

        [Test]
        public void LocalPlayer_IsIncluded_ByDefault()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), OverlayAnchorSettings.Default);
            Spawn(provider, "me", true, "player", 1f, 1f, 0f, 1, 1);

            provider.Refresh();

            Assert.That(provider.TryGetAnchor("me", out _), Is.True);
        }

        [Test]
        public void SpawnedWithoutAPosition_HasNoAnchorYet()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            provider.Spawn("a", false, "mob");
            ((IEntityView)provider).SetState("a", 0f, 0f, 5, 5);

            provider.Refresh();

            Assert.That(provider.Anchors, Is.Empty);
            Assert.That(provider.TrackedCount, Is.EqualTo(1));
        }

        [Test]
        public void PositionForAnUnknownId_IsNotTracked_ButStillForwarded()
        {
            var log = new List<string>();
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin, new LogSink(log));

            provider.SetPosition("ghost", 1f, 1f, 0f);
            provider.Refresh();

            Assert.That(provider.Anchors, Is.Empty);
            Assert.That(provider.TrackedCount, Is.EqualTo(0));
            Assert.That(log, Is.EqualTo(new[] { "sink.SetPosition:ghost:1:1:0" }));
        }

        [Test]
        public void LaterState_UpdatesTheAnchorOnTheNextRefresh()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            Spawn(provider, "a", false, "mob", 1f, 1f, 0f, 10, 10);
            provider.Refresh();

            ((IEntityView)provider).SetState("a", 1f, 1f, 4, 10);
            provider.SetPosition("a", 7f, 8f, 0f);

            Assert.That(Get(provider, "a").Hp, Is.EqualTo(10), "an anchor is a value from the last refresh");
            provider.Refresh();
            OverlayAnchor anchor = Get(provider, "a");
            Assert.That(anchor.Hp, Is.EqualTo(4));
            Assert.That(anchor.ScreenX, Is.EqualTo(7f));
            Assert.That(anchor.ScreenY, Is.EqualTo(8f));
        }

        [Test]
        public void SpawnWithNullType_IsStoredAsEmpty()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            Spawn(provider, "a", false, null, 1f, 1f, 0f, 1, 1);

            provider.Refresh();

            Assert.That(Get(provider, "a").Type, Is.EqualTo(string.Empty));
        }

        [Test]
        public void TryGetAnchor_UnknownId_ReturnsFalseAndDefault()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);

            Assert.That(provider.TryGetAnchor("nope", out OverlayAnchor anchor), Is.False);
            Assert.That(anchor.Id, Is.Null);
        }

        [TestCase(50, 100, 0.5f)]
        [TestCase(0, 100, 0f)]
        [TestCase(100, 100, 1f)]
        [TestCase(150, 100, 1f)]
        [TestCase(-5, 100, 0f)]
        [TestCase(10, 0, 0f)]
        [TestCase(10, -3, 0f)]
        [TestCase(0, 0, 0f)]
        public void HealthFraction_IsClampedAndZeroWithoutMaxHp(int hp, int maxHp, float expected)
        {
            var anchor = new OverlayAnchor("a", "mob", false, 0f, 0f, true, hp, maxHp);

            Assert.That(anchor.HealthFraction, Is.EqualTo(expected).Within(1e-6f));
        }

        [Test]
        public void AsTheSinkAndInnerOfATransformSinkView_LearnsPositionAndHealth_AndForwards()
        {
            var log = new List<string>();
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin, new LogSink(log), new LogView(log));
            var view = new TransformSinkView(provider, provider);

            view.Spawn("a", false, "mob");
            ((IEntityView)view).SetState("a", 10f, 20f, 7, 9);
            ((IEntityStateView)view).SetState("a", 10f, 20f, 1f, 7, 9);
            provider.Refresh();

            OverlayAnchor anchor = Get(provider, "a");
            Assert.That(anchor.ScreenX, Is.EqualTo(10f));
            Assert.That(anchor.Hp, Is.EqualTo(7));
            Assert.That(log, Is.EqualTo(new[]
            {
                "view.Spawn:a:False:mob",
                "view.SetState:a:7/9",
                "sink.SetPosition:a:10:20:1",
            }));

            view.Despawn("a");
            provider.Refresh();

            Assert.That(provider.Anchors, Is.Empty);
        }

        [Test]
        public void SetPose_ThroughATransformSinkView_ReachesAPoseAwareInnerView_AndFacingReachesTheInnerSink()
        {
            var log = new List<string>();
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin, new LogSink(log), new PoseLogView(log));
            var view = new TransformSinkView(provider, provider);

            view.SetPose("a", 0x4000u, EntityAction.Moving, 7u);

            Assert.That(log, Is.EqualTo(new[]
            {
                "sink.SetFacing:a:16384",
                "view.SetPose:a:16384:Moving:7",
            }));
        }

        [Test]
        public void SetPose_WithAnInnerViewThatIsNotPoseAware_IsSafe()
        {
            var log = new List<string>();
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin, new LogSink(log), new LogView(log));
            var view = new TransformSinkView(provider, provider);

            Assert.DoesNotThrow(() => view.SetPose("a", 1u, EntityAction.Idle, 1u));
            Assert.That(log, Is.EqualTo(new[] { "sink.SetFacing:a:1" }));
        }

        [Test]
        public void SetPose_WithoutAnInnerView_IsSafe()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);

            Assert.DoesNotThrow(() => provider.SetPose("a", 1u, EntityAction.Idle, 1u));
        }

        [Test]
        public void Refresh_InSteadyState_DoesNotAllocate()
        {
            var provider = new OverlayAnchorProvider(new FakeProjector(), NoMargin);
            for (int i = 0; i < 50; i++)
            {
                Spawn(provider, "e" + i, false, "mob", i, i, 0f, 5, 10);
            }

            provider.Refresh();
            provider.Refresh();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                provider.Refresh();
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0L));
            Assert.That(provider.Anchors.Count, Is.EqualTo(50));
        }

        private static void Spawn(
            OverlayAnchorProvider provider, string id, bool isLocal, string type,
            float x, float y, float z, int hp, int maxHp)
        {
            provider.Spawn(id, isLocal, type);
            ((IEntityView)provider).SetState(id, x, y, hp, maxHp);
            provider.SetPosition(id, x, y, z);
        }

        private static OverlayAnchor Get(OverlayAnchorProvider provider, string id)
        {
            Assert.That(provider.TryGetAnchor(id, out OverlayAnchor anchor), Is.True, "anchor for " + id);
            return anchor;
        }

        /// <summary>
        /// Maps wire (x, y) straight to screen (x, y), ignoring height, on a 1000 x 500 screen, so a
        /// test places an anchor by choosing the entity's position. Remembers the last point it was
        /// asked to project, to check the height offset.
        /// </summary>
        private sealed class FakeProjector : IWorldToScreen
        {
            public bool Behind;
            private float _lastX;
            private float _lastY;
            private float _lastZ;

            public float[] LastProjected => new[] { _lastX, _lastY, _lastZ };

            public float ScreenWidth => 1000f;

            public float ScreenHeight => 500f;

            public bool TryProject(float x, float y, float z, out float screenX, out float screenY)
            {
                _lastX = x;
                _lastY = y;
                _lastZ = z;
                screenX = x;
                screenY = y;
                return !Behind;
            }
        }

        private sealed class LogSink : ITransformSink
        {
            private readonly List<string> _log;

            public LogSink(List<string> log) => _log = log;

            public void SetPosition(string id, float x, float y, float z) => _log.Add($"sink.SetPosition:{id}:{x}:{y}:{z}");

            public void SetFacing(string id, uint facingBrad) => _log.Add($"sink.SetFacing:{id}:{facingBrad}");

            public void Remove(string id) => _log.Add($"sink.Remove:{id}");
        }

        private sealed class LogView : IEntityView
        {
            private readonly List<string> _log;

            public LogView(List<string> log) => _log = log;

            public void Spawn(string id, bool isLocal, string type) => _log.Add($"view.Spawn:{id}:{isLocal}:{type}");

            public void Despawn(string id) => _log.Add($"view.Despawn:{id}");

            public void SetState(string id, float x, float y, int hp, int maxHp) => _log.Add($"view.SetState:{id}:{hp}/{maxHp}");
        }

        private sealed class PoseLogView : IEntityView, IEntityPoseView
        {
            private readonly List<string> _log;

            public PoseLogView(List<string> log) => _log = log;

            public void Spawn(string id, bool isLocal, string type) => _log.Add($"view.Spawn:{id}:{isLocal}:{type}");

            public void Despawn(string id) => _log.Add($"view.Despawn:{id}");

            public void SetState(string id, float x, float y, int hp, int maxHp) => _log.Add($"view.SetState:{id}:{hp}/{maxHp}");

            public void SetPose(string id, uint facingBrad, EntityAction action, uint actionSeq) =>
                _log.Add($"view.SetPose:{id}:{facingBrad}:{action}:{actionSeq}");
        }
    }
}
