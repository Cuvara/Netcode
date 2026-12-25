using Cuvara.Netcode.GameObjects.Pooling;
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

            var world = view.Apply(new Vec3(2f, 4f, 1f), new Vec3(0f, 10f, 0f), 0.1f);

            AssertNear(new Vector3(2f, 1f, 5f), world);
            AssertNear(world, _go.transform.position);
            Assert.That(view.HasPosition, Is.True);
            Assert.That(view.LastWirePosition, Is.EqualTo(new Vec3(2f, 4f, 1f)));
        }

        [Test]
        public void View_Apply_UsesTheHeightOffset()
        {
            _go = new GameObject("authoritative-projectile");
            var view = _go.AddComponent<ExtrapolatedProjectileView>();
            view.HeightOffset = 1f;

            view.Apply(new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, 0f), 0f);

            AssertNear(new Vector3(0f, 1f, 0f), _go.transform.position);
        }

        [Test]
        public void View_OnReturnedToPool_ForgetsTheLastPosition()
        {
            _go = new GameObject("authoritative-projectile");
            var view = _go.AddComponent<ExtrapolatedProjectileView>();
            view.Apply(new Vec3(2f, 4f, 1f), new Vec3(0f, 0f, 0f), 0f);

            ((IPooledViewReset)view).OnReturnedToPool();

            Assert.That(view.HasPosition, Is.False);
            Assert.That(view.LastWirePosition, Is.EqualTo(default(Vec3)));
        }
    }
}
