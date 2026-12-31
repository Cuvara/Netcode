using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Overlay.Tests.Editor
{
    /// <summary>
    /// Covers <see cref="CameraFollow"/>: the snap rules, the exponential ease, frame-rate
    /// independence and the look-at rotation. Pure math, no scene objects.
    /// </summary>
    [TestFixture]
    public sealed class CameraFollowTests
    {
        private const float Tolerance = 1e-4f;
        private static readonly Vector3 Offset = new Vector3(0f, 8f, -8f);

        private static void AssertVector(Vector3 expected, Vector3 actual, string message = null)
        {
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(Tolerance), message ?? $"expected {expected} but was {actual}");
        }

        [Test]
        public void FirstStepSnapsToTargetPlusOffset()
        {
            var follow = new CameraFollow(Offset, 5f);
            Assert.That(follow.SnapPending, Is.True);

            Vector3 position = follow.Step(new Vector3(10f, 0f, 4f), 0.016f);

            AssertVector(new Vector3(10f, 8f, -4f), position);
            AssertVector(position, follow.Position);
            Assert.That(follow.SnapPending, Is.False);
        }

        [Test]
        public void SnapMakesTheNextStepJumpInsteadOfEasing()
        {
            var follow = new CameraFollow(Offset, 5f);
            follow.Step(Vector3.zero, 0.016f);

            follow.Snap();
            Assert.That(follow.SnapPending, Is.True);
            follow.Step(new Vector3(100f, 0f, 0f), 0.016f);

            AssertVector(new Vector3(100f, 8f, -8f), follow.Position);
        }

        [Test]
        public void StepEasesTheExactExponentialFraction()
        {
            var follow = new CameraFollow(Vector3.zero, 4f);
            follow.Step(Vector3.zero, 0.1f);

            follow.Step(new Vector3(10f, 0f, 0f), 0.25f);

            float expectedX = 10f * (1f - Mathf.Exp(-4f * 0.25f));
            Assert.That(follow.Position.x, Is.EqualTo(expectedX).Within(Tolerance));
        }

        [Test]
        public void RepeatedStepsConvergeOnTheGoal()
        {
            var follow = new CameraFollow(Offset, 8f);
            follow.Step(Vector3.zero, 0.016f);
            var target = new Vector3(20f, 0f, -15f);

            for (int i = 0; i < 600; i++)
            {
                follow.Step(target, 1f / 60f);
            }

            AssertVector(target + Offset, follow.Position);
        }

        [Test]
        public void TwoHalfStepsLandWhereOneFullStepLands()
        {
            var single = new CameraFollow(Offset, 6f);
            var split = new CameraFollow(Offset, 6f);
            single.Step(Vector3.zero, 0.016f);
            split.Step(Vector3.zero, 0.016f);
            var target = new Vector3(12f, 3f, -7f);

            single.Step(target, 0.2f);
            split.Step(target, 0.1f);
            split.Step(target, 0.1f);

            AssertVector(single.Position, split.Position, "ease must not depend on the frame rate");
        }

        [Test]
        public void ZeroOrNegativeDeltaDoesNotMoveAfterTheFirstStep()
        {
            var follow = new CameraFollow(Offset, 5f);
            follow.Step(Vector3.zero, 0.016f);
            Vector3 before = follow.Position;

            follow.Step(new Vector3(50f, 0f, 0f), 0f);
            AssertVector(before, follow.Position);

            follow.Step(new Vector3(50f, 0f, 0f), -1f);
            AssertVector(before, follow.Position);
        }

        [Test]
        public void ZeroSharpnessTurnsEasingOff()
        {
            var follow = new CameraFollow(Offset, 0f);
            follow.Step(Vector3.zero, 0.016f);

            follow.Step(new Vector3(30f, 0f, 0f), 0.016f);

            AssertVector(new Vector3(30f, 8f, -8f), follow.Position);
        }

        [Test]
        public void RotationIsIdentityWithoutLookAt()
        {
            var follow = new CameraFollow(Offset, 5f, lookAtTarget: false);

            follow.Step(new Vector3(3f, 0f, 3f), 0.016f);

            Assert.That(Quaternion.Angle(Quaternion.identity, follow.Rotation), Is.LessThan(Tolerance));
        }

        [Test]
        public void LookAtPointsTheForwardAxisAtTheTarget()
        {
            var follow = new CameraFollow(Offset, 5f, lookAtTarget: true);
            var target = new Vector3(3f, 0f, 3f);

            follow.Step(target, 0.016f);

            Vector3 expected = (target - follow.Position).normalized;
            Vector3 forward = follow.Rotation * Vector3.forward;
            AssertVector(expected, forward);
        }

        [Test]
        public void LookAtKeepsThePreviousRotationWhenTheTargetIsAtThePosition()
        {
            var follow = new CameraFollow(Vector3.zero, 5f, lookAtTarget: true);
            follow.Step(new Vector3(0f, 0f, 5f), 0.016f);
            follow.Snap();
            follow.Step(new Vector3(0f, 0f, 5f), 0.016f);
            Quaternion before = follow.Rotation;

            follow.Step(follow.Position, 0.016f);

            Assert.That(Quaternion.Angle(before, follow.Rotation), Is.LessThan(Tolerance));
        }
    }
}
