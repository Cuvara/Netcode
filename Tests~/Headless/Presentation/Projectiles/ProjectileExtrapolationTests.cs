using Cuvara.Netcode.Presentation.Projectiles;
using NUnit.Framework;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Tests.Headless.Presentation.Projectiles
{
    /// <summary>Clamp semantics of <see cref="ProjectileExtrapolation.Evaluate"/>.</summary>
    public sealed class ProjectileExtrapolationTests
    {
        private static readonly Vec3 Origin = new Vec3(1f, 2f, 3f);
        private static readonly Vec3 Velocity = new Vec3(10f, -20f, 4f);

        [Test]
        public void ZeroAge_ReturnsPosition()
        {
            Assert.That(ProjectileExtrapolation.Evaluate(Origin, Velocity, 0f), Is.EqualTo(Origin));
        }

        [Test]
        public void AgeWithinCap_AdvancesLinearly()
        {
            // Expected at 0.1 s: (1 + 1, 2 - 2, 3 + 0.4).
            var p = ProjectileExtrapolation.Evaluate(Origin, Velocity, 0.1f);

            Assert.That(p.X, Is.EqualTo(2f).Within(1e-5f));
            Assert.That(p.Y, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(p.Z, Is.EqualTo(3.4f).Within(1e-5f));
        }

        [Test]
        public void AgeBeyondCap_ClampsToMaxSeconds()
        {
            // Expected at the 0.25 s cap: (1 + 2.5, 2 - 5, 3 + 1).
            var p = ProjectileExtrapolation.Evaluate(Origin, Velocity, 5f);

            Assert.That(p.X, Is.EqualTo(3.5f).Within(1e-5f));
            Assert.That(p.Y, Is.EqualTo(-3f).Within(1e-5f));
            Assert.That(p.Z, Is.EqualTo(4f).Within(1e-5f));
            Assert.That(p, Is.EqualTo(ProjectileExtrapolation.Evaluate(Origin, Velocity, ProjectileExtrapolation.MaxSeconds)));
        }

        [Test]
        public void NegativeAge_CountsAsZero()
        {
            Assert.That(ProjectileExtrapolation.Evaluate(Origin, Velocity, -1f), Is.EqualTo(Origin));
        }

        [Test]
        public void NaNAge_CountsAsZero()
        {
            Assert.That(ProjectileExtrapolation.Evaluate(Origin, Velocity, float.NaN), Is.EqualTo(Origin));
        }

        [Test]
        public void CustomMax_IsHonoured()
        {
            var p = ProjectileExtrapolation.Evaluate(Origin, Velocity, 1f, 0.5f);

            Assert.That(p.X, Is.EqualTo(6f).Within(1e-5f));
        }

        [Test]
        public void MaxSeconds_IsQuarterSecond()
        {
            Assert.That(ProjectileExtrapolation.MaxSeconds, Is.EqualTo(0.25f));
        }
    }
}
