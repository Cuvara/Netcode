using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Overlay.Tests.Editor
{
    /// <summary>
    /// Covers <see cref="CameraWorldToScreen"/>: the wire-to-Unity axis mapping it shares with
    /// <c>GameObjectTransformSink</c>, the behind-camera rule and the null-camera rule.
    /// </summary>
    /// <remarks>
    /// The camera sits at Unity <c>(0, 0, -10)</c> looking along +Z. Tests that compare a pixel
    /// position against the screen centre skip (inconclusive) when the editor has no screen size,
    /// as in a headless run without a graphics device.
    /// </remarks>
    [TestFixture]
    public sealed class CameraWorldToScreenTests
    {
        private const float CenterTolerance = 1f;

        private readonly List<GameObject> _created = new List<GameObject>();
        private Camera _camera;
        private CameraWorldToScreen _projector;

        [SetUp]
        public void SetUp()
        {
            var go = new GameObject("overlay-test-camera");
            _created.Add(go);
            go.transform.position = new Vector3(0f, 0f, -10f);
            go.transform.rotation = Quaternion.identity;
            _camera = go.AddComponent<Camera>();
            _projector = new CameraWorldToScreen(_camera);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _created)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }

            _created.Clear();
        }

        private void AssumeScreenHasSize()
        {
            Assume.That(_camera.pixelWidth, Is.GreaterThan(0), "no screen size without a graphics device");
            Assume.That(_camera.pixelHeight, Is.GreaterThan(0), "no screen size without a graphics device");
        }

        [Test]
        public void ScreenSizeIsTheCameraPixelSize()
        {
            Assert.That(_projector.ScreenWidth, Is.EqualTo((float)_camera.pixelWidth));
            Assert.That(_projector.ScreenHeight, Is.EqualTo((float)_camera.pixelHeight));
        }

        [Test]
        public void WireYIsUnityDepth()
        {
            AssumeScreenHasSize();

            bool ok = _projector.TryProject(0f, 5f, 0f, out float x, out float y);

            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(_camera.pixelWidth * 0.5f).Within(CenterTolerance), "wire Y is Unity Z: straight ahead stays centred");
            Assert.That(y, Is.EqualTo(_camera.pixelHeight * 0.5f).Within(CenterTolerance));
        }

        [Test]
        public void WireXIsUnityX()
        {
            AssumeScreenHasSize();

            bool ok = _projector.TryProject(3f, 0f, 0f, out float x, out float y);

            Assert.That(ok, Is.True);
            Assert.That(x, Is.GreaterThan(_camera.pixelWidth * 0.5f + CenterTolerance), "positive wire X lands right of centre");
            Assert.That(y, Is.EqualTo(_camera.pixelHeight * 0.5f).Within(CenterTolerance));
        }

        [Test]
        public void WireZIsUnityHeight()
        {
            AssumeScreenHasSize();

            bool ok = _projector.TryProject(0f, 0f, 3f, out float x, out float y);

            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(_camera.pixelWidth * 0.5f).Within(CenterTolerance));
            Assert.That(y, Is.GreaterThan(_camera.pixelHeight * 0.5f + CenterTolerance), "positive wire Z lands above centre");
        }

        [Test]
        public void ResultMatchesCameraWorldToScreenPointOnSwappedAxes()
        {
            AssumeScreenHasSize();

            bool ok = _projector.TryProject(2f, 4f, 1f, out float x, out float y);
            Vector3 expected = _camera.WorldToScreenPoint(new Vector3(2f, 1f, 4f));

            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(expected.x).Within(Tolerance()));
            Assert.That(y, Is.EqualTo(expected.y).Within(Tolerance()));
        }

        [Test]
        public void PartialViewport_ResultIsRelativeToThePixelRect()
        {
            AssumeScreenHasSize();
            _camera.rect = new Rect(0.25f, 0.5f, 0.5f, 0.5f);
            Rect pixelRect = _camera.pixelRect;
            Assume.That(pixelRect.x, Is.GreaterThan(0f), "needs a screen size to offset the viewport");
            Assume.That(pixelRect.y, Is.GreaterThan(0f), "needs a screen size to offset the viewport");

            bool ok = _projector.TryProject(0f, 5f, 0f, out float x, out float y);

            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(_projector.ScreenWidth * 0.5f).Within(CenterTolerance), "straight ahead is the centre of the viewport, not of the window");
            Assert.That(y, Is.EqualTo(_projector.ScreenHeight * 0.5f).Within(CenterTolerance));
        }

        [Test]
        public void PointBehindTheCameraDoesNotProject()
        {
            bool ok = _projector.TryProject(0f, -20f, 0f, out float x, out float y);

            Assert.That(ok, Is.False, "wire Y -20 is Unity Z -20, behind a camera at Z -10 facing +Z");
            Assert.That(x, Is.EqualTo(0f));
            Assert.That(y, Is.EqualTo(0f));
        }

        [Test]
        public void NullCameraProjectsNothingAndHasNoSize()
        {
            var projector = new CameraWorldToScreen();

            bool ok = projector.TryProject(0f, 5f, 0f, out float x, out float y);

            Assert.That(ok, Is.False);
            Assert.That(x, Is.EqualTo(0f));
            Assert.That(y, Is.EqualTo(0f));
            Assert.That(projector.ScreenWidth, Is.EqualTo(0f));
            Assert.That(projector.ScreenHeight, Is.EqualTo(0f));
        }

        [Test]
        public void DestroyedCameraProjectsNothing()
        {
            Object.DestroyImmediate(_camera.gameObject);

            bool ok = _projector.TryProject(0f, 5f, 0f, out _, out _);

            Assert.That(ok, Is.False);
            Assert.That(_projector.ScreenWidth, Is.EqualTo(0f));
        }

        private static float Tolerance() => 0.01f;
    }
}
