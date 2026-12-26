using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Presentation.Projectiles;
using NUnit.Framework;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Projectiles.Tests.Editor
{
    /// <summary>
    /// EditMode tests of the wire-to-Unity mapping and of <see cref="ExtrapolatedProjectileView"/>,
    /// the helper that draws an authoritative projectile at its extrapolated position.
    /// </summary>
    public sealed class ProjectileSpaceTests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
        }

        private static void AssertNear(Vector3 expected, Vector3 actual)
        {
            Assert.That((expected - actual).sqrMagnitude, Is.LessThan(1e-8f), $"expected {expected}, was {actual}");
        }

        [Test]
        public void ToUnity_MapsZUpWireAxesToYUp()
        {
            AssertNear(new Vector3(1f, 3f, 2f), ProjectileSpace.ToUnity(new Vec3(1f, 2f, 3f)));
            AssertNear(new Vector3(1f, 4f, 2f), ProjectileSpace.ToUnity(new Vec3(1f, 2f, 3f), 1f));
        }

        [Test]
        public void Extrapolate_AdvancesAlongVelocityThenMapsAxes()
        {
            var world = ProjectileSpace.Extrapolate(new Vec3(0f, 0f, 1f), new Vec3(10f, 20f, 0f), 0.1f);

            AssertNear(new Vector3(1f, 1f, 2f), world);
        }

        [Test]
        public void Extrapolate_IsCappedAtTheMaximumExtrapolationTime()
        {
            var world = ProjectileSpace.Extrapolate(new Vec3(0f, 0f, 0f), new Vec3(10f, 0f, 0f), 5f);

            AssertNear(new Vector3(10f * ProjectileExtrapolation.MaxSeconds, 0f, 0f), world);
        }

        [Test]
        public void View_Apply_PlacesTheTransformAndRemembersTheWirePosition()
        {
            _go = new GameObject("authoritative-projectile");
            var view = _go.AddComponent<ExtrapolatedProjectileView>();
            var sink = new GameObjectTransformSink { PivotHeight = 0f };
            sink.Register("projectile", _go.transform);

            var wire = view.Apply(sink, "projectile", new Vec3(2f, 4f, 1f), new Vec3(0f, 10f, 3f), 0.1f);

            Assert.That(wire, Is.EqualTo(new Vec3(2f, 5f, 1.3f)));
            AssertNear(new Vector3(2f, 1.3f, 5f), _go.transform.position);
            Assert.That(view.HasPosition, Is.True);
            Assert.That(view.LastWirePosition, Is.EqualTo(new Vec3(2f, 4f, 1f)));
        }

        [Test]
        public void View_Apply_UsesTheSinksPivotAndKeepsFacingUpdatesWorking()
        {
            _go = new GameObject("authoritative-projectile");
            var view = _go.AddComponent<ExtrapolatedProjectileView>();
            var sink = new GameObjectTransformSink { PivotHeight = 2f };
            sink.Register("projectile", _go.transform);

            // The binder's earlier interpolated write is superseded through the same sink.
            sink.SetPosition("projectile", 100f, 100f, 100f);
            view.Apply(sink, "projectile", new Vec3(1f, 2f, 3f), new Vec3(10f, 0f, 0f), 0.1f);
            sink.SetFacing("projectile", 16385u);

            AssertNear(new Vector3(2f, 5f, 2f), _go.transform.position);
            Assert.That(Protocol.FacingCodec.TryToUnityYaw(16385u, out float yaw), Is.True);
            Assert.That(Quaternion.Angle(_go.transform.rotation, Quaternion.Euler(0f, yaw, 0f)), Is.LessThan(0.01f));
            Assert.That(sink.Count, Is.EqualTo(1), "the projectile remains registered for binder poses");
        }

        [Test]
        public void View_Apply_OnlyHandsWireCoordinatesToTheSink_WithoutWritingItsTransform()
        {
            _go = new GameObject("authoritative-projectile");
            _go.transform.position = new Vector3(30f, 40f, 50f);
            var view = _go.AddComponent<ExtrapolatedProjectileView>();
            var sink = new RecordingSink();

            view.Apply(sink, "server-projectile", new Vec3(2f, 4f, 1f), new Vec3(10f, 20f, 4f), 0.1f);

            Assert.That(sink.Id, Is.EqualTo("server-projectile"));
            Assert.That(sink.Position, Is.EqualTo(new Vec3(3f, 6f, 1.4f)));
            AssertNear(new Vector3(30f, 40f, 50f), _go.transform.position);
        }

        [Test]
        public void View_Apply_AfterRemovalDoesNotWriteTheOldTransform()
        {
            _go = new GameObject("authoritative-projectile");
            var view = _go.AddComponent<ExtrapolatedProjectileView>();
            var sink = new GameObjectTransformSink();
            sink.Register("projectile", _go.transform);
            sink.Remove("projectile");

            view.Apply(sink, "projectile", new Vec3(2f, 4f, 1f), new Vec3(10f, 0f, 0f), 0.1f);

            AssertNear(Vector3.zero, _go.transform.position);
        }

        [Test]
        public void View_OnReturnedToPool_ForgetsTheLastPosition()
        {
            _go = new GameObject("authoritative-projectile");
            var view = _go.AddComponent<ExtrapolatedProjectileView>();
            view.Apply(new RecordingSink(), "projectile", new Vec3(2f, 4f, 1f), new Vec3(0f, 0f, 0f), 0f);

            ((IPooledViewReset)view).OnReturnedToPool();

            Assert.That(view.HasPosition, Is.False);
            Assert.That(view.LastWirePosition, Is.EqualTo(default(Vec3)));
        }

        private sealed class RecordingSink : ITransformSink
        {
            public string Id { get; private set; }
            public Vec3 Position { get; private set; }

            public void SetPosition(string id, float x, float y, float z)
            {
                Id = id;
                Position = new Vec3(x, y, z);
            }

            public void SetFacing(string id, uint facingBrad) { }
            public void Remove(string id) { }
        }
    }
}
