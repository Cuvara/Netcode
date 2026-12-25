using System;
using System.Collections.Generic;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using Cuvara.Netcode.World;
using NUnit.Framework;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Tests.Headless.Presentation
{
    /// <summary>
    /// The routing of <see cref="TransformSinkView"/>: positions with height and facing go to the
    /// sink, the planar state and the action go to the inner view only, and a despawn removes the id
    /// from the sink before the inner view releases it.
    /// </summary>
    public sealed class TransformSinkViewTests
    {
        [Test]
        public void StateWithHeight_WritesTheSink_AndNotTheInnerView()
        {
            var log = new List<string>();
            IEntityStateView view = new TransformSinkView(new RecordingSink(log), new RecordingInner(log));

            view.SetState("a", 1.5f, -2f, 3.25f, 40, 50);

            Assert.That(log, Is.EqualTo(new[] { "sink.SetPosition:a:1.5:-2:3.25" }));
        }

        [Test]
        public void PlanarState_GoesToTheInnerViewOnly()
        {
            var log = new List<string>();
            IEntityView view = new TransformSinkView(new RecordingSink(log), new RecordingInner(log));

            view.SetState("a", 1.5f, -2f, 40, 50);

            Assert.That(log, Is.EqualTo(new[] { "inner.SetState:a:40/50" }));
        }

        [Test]
        public void Pose_WritesFacingToTheSinkFirst_ThenHandsThePoseToTheInnerView()
        {
            var log = new List<string>();
            var view = new TransformSinkView(new RecordingSink(log), new RecordingInner(log));

            view.SetPose("a", 0x4000u, EntityAction.Moving, 7u);

            Assert.That(log, Is.EqualTo(new[]
            {
                "sink.SetFacing:a:16384",
                "inner.SetPose:a:16384:Moving:7",
            }));
        }

        [Test]
        public void Pose_WithAnInnerViewThatIsNotAPoseView_StillWritesFacing()
        {
            var log = new List<string>();
            var view = new TransformSinkView(new RecordingSink(log), new PlanarInner(log));

            view.SetPose("a", 0u, EntityAction.Unspecified, 0u);

            Assert.That(log, Is.EqualTo(new[] { "sink.SetFacing:a:0" }), "the sink decides that 0 writes nothing");
        }

        [Test]
        public void Despawn_RemovesFromTheSinkBeforeTheInnerView()
        {
            var log = new List<string>();
            var view = new TransformSinkView(new RecordingSink(log), new RecordingInner(log));

            view.Despawn("a");

            Assert.That(log, Is.EqualTo(new[] { "sink.Remove:a", "inner.Despawn:a" }));
        }

        [Test]
        public void Spawn_GoesToTheInnerViewOnly()
        {
            var log = new List<string>();
            var view = new TransformSinkView(new RecordingSink(log), new RecordingInner(log));

            view.Spawn("a", true, "player");

            Assert.That(log, Is.EqualTo(new[] { "inner.Spawn:a:True:player" }));
        }

        [Test]
        public void WithoutAnInnerView_TransformsStillReachTheSink()
        {
            var log = new List<string>();
            var view = new TransformSinkView(new RecordingSink(log));

            view.Spawn("a", false, "mob");
            ((IEntityView)view).SetState("a", 1f, 2f, 3, 4);
            ((IEntityStateView)view).SetState("a", 1f, 2f, 0f, 3, 4);
            view.SetPose("a", 9u, EntityAction.Idle, 1u);
            view.Despawn("a");

            Assert.That(log, Is.EqualTo(new[]
            {
                "sink.SetPosition:a:1:2:0",
                "sink.SetFacing:a:9",
                "sink.Remove:a",
            }));
            Assert.That(view.Inner, Is.Null);
        }

        [Test]
        public void NullSink_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new TransformSinkView(null));
        }

        /// <summary>
        /// Through a real binder: the binder detects the view's companions, so every entity's
        /// position reaches the sink with its height, and a despawn clears it from the sink.
        /// </summary>
        [Test]
        public void DrivenByAWorldViewBinder_PositionsReachTheSink_AndAbsenceRemovesThem()
        {
            var log = new List<string>();
            var sink = new RecordingSink(log);
            var binder = new WorldViewBinder(new TransformSinkView(sink), null, new ManualViewClock());
            var world = new WorldState();
            world.Apply(new ResolvedSnapshot(10, 0L, true,
                new[] { new ResolvedEntity("local", "player", 3f, 4f, 100, 100) }, Array.Empty<string>()));

            binder.Tick(world, "local");

            Assert.That(sink.Positions["local"], Is.EqualTo(new[] { 3f, 4f, 0f }));

            world.Apply(new ResolvedSnapshot(11, 0L, true, Array.Empty<ResolvedEntity>(), Array.Empty<string>()));
            binder.Tick(world, "local");

            Assert.That(sink.Positions.ContainsKey("local"), Is.False);
            Assert.That(log, Does.Contain("sink.Remove:local"));
        }

        // ---- doubles ----------------------------------------------------------------------------

        private sealed class RecordingSink : ITransformSink
        {
            private readonly List<string> _log;

            public RecordingSink(List<string> log)
            {
                _log = log;
            }

            public Dictionary<string, float[]> Positions { get; } = new Dictionary<string, float[]>();

            public void SetPosition(string id, float x, float y, float z)
            {
                Positions[id] = new[] { x, y, z };
                _log.Add(FormattableString.Invariant($"sink.SetPosition:{id}:{x}:{y}:{z}"));
            }

            public void SetFacing(string id, uint facingBrad) => _log.Add($"sink.SetFacing:{id}:{facingBrad}");

            public void Remove(string id)
            {
                Positions.Remove(id);
                _log.Add("sink.Remove:" + id);
            }
        }

        /// <summary>
        /// Implements every companion, including <see cref="IEntityStateView"/>, so a test sees that
        /// the height call is NOT forwarded to it.
        /// </summary>
        private sealed class RecordingInner : IEntityView, IEntityStateView, IEntityPoseView
        {
            private readonly List<string> _log;

            public RecordingInner(List<string> log)
            {
                _log = log;
            }

            public void Spawn(string id, bool isLocal, string type) => _log.Add($"inner.Spawn:{id}:{isLocal}:{type}");

            public void Despawn(string id) => _log.Add("inner.Despawn:" + id);

            public void SetState(string id, float x, float y, int hp, int maxHp) =>
                _log.Add($"inner.SetState:{id}:{hp}/{maxHp}");

            public void SetState(string id, float x, float y, float z, int hp, int maxHp) =>
                _log.Add($"inner.SetState3:{id}");

            public void SetPose(string id, uint facingBrad, EntityAction action, uint actionSeq) =>
                _log.Add($"inner.SetPose:{id}:{facingBrad}:{action}:{actionSeq}");
        }

        private sealed class PlanarInner : IEntityView
        {
            private readonly List<string> _log;

            public PlanarInner(List<string> log)
            {
                _log = log;
            }

            public void Spawn(string id, bool isLocal, string type) => _log.Add("inner.Spawn:" + id);

            public void Despawn(string id) => _log.Add("inner.Despawn:" + id);

            public void SetState(string id, float x, float y, int hp, int maxHp) => _log.Add("inner.SetState:" + id);
        }
    }
}
