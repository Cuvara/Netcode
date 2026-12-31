using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Presenter.Tests.Editor
{
    /// <summary>
    /// Covers <see cref="GameObjectTransformSink"/>: the axis mapping it shares with
    /// <c>GameObjectEntityView</c>, the zero-facing rule and the id bookkeeping.
    /// </summary>
    [TestFixture]
    public sealed class GameObjectTransformSinkTests
    {
        private const string Id = "entity-1";

        private readonly List<GameObject> _created = new List<GameObject>();
        private GameObjectTransformSink _sink;

        [SetUp]
        public void SetUp()
        {
            _sink = new GameObjectTransformSink();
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

        private Transform NewTransform()
        {
            var go = new GameObject("sink-target");
            _created.Add(go);
            return go.transform;
        }

        [Test]
        public void SetPositionMapsWireXYZToUnityXZPlusPivotY()
        {
            var t = NewTransform();
            _sink.Register(Id, t);

            _sink.SetPosition(Id, 3f, 7f, 2f);

            Assert.That(t.position, Is.EqualTo(new Vector3(3f, 2f + 1f, 7f)),
                "wire (x, y, z) must land at Unity (x, z + PivotHeight, y)");
        }

        [Test]
        public void PivotHeightDefaultsToOneAndIsConfigurable()
        {
            Assert.That(_sink.PivotHeight, Is.EqualTo(1f));

            var t = NewTransform();
            _sink.Register(Id, t);
            _sink.PivotHeight = 0f;

            _sink.SetPosition(Id, 1f, 2f, 3f);

            Assert.That(t.position, Is.EqualTo(new Vector3(1f, 3f, 2f)));
        }

        [Test]
        public void ZeroFacingWritesNoRotation()
        {
            var t = NewTransform();
            var before = Quaternion.Euler(0f, 123f, 0f);
            t.rotation = before;
            _sink.Register(Id, t);

            _sink.SetFacing(Id, 0u);

            Assert.That(t.rotation, Is.EqualTo(before),
                "zero is the wire's 'not sent'; the transform must keep its rotation");
        }

        [Test]
        public void NonZeroFacingWritesAYawRotation()
        {
            var t = NewTransform();
            _sink.Register(Id, t);

            // Brad 16385 decodes to a quarter turn (65536 steps per revolution, 1-based).
            _sink.SetFacing(Id, 16385u);

            Assert.That(Protocol.FacingCodec.TryToUnityYaw(16385u, out float yaw), Is.True);
            Assert.That(Quaternion.Angle(t.rotation, Quaternion.Euler(0f, yaw, 0f)), Is.LessThan(0.01f));
        }

        [Test]
        public void UnknownIdIsANoOp()
        {
            var t = NewTransform();
            _sink.Register(Id, t);
            var position = t.position;

            Assert.DoesNotThrow(() =>
            {
                _sink.SetPosition("someone-else", 9f, 9f, 9f);
                _sink.SetFacing("someone-else", 16385u);
                _sink.Remove("someone-else");
                _sink.SetPosition(null, 1f, 1f, 1f);
            });

            Assert.That(t.position, Is.EqualTo(position));
            Assert.That(_sink.Count, Is.EqualTo(1));
        }

        [Test]
        public void RemoveForgetsTheId()
        {
            var t = NewTransform();
            _sink.Register(Id, t);
            Assert.That(_sink.Count, Is.EqualTo(1));

            _sink.Remove(Id);
            _sink.SetPosition(Id, 5f, 5f, 5f);

            Assert.That(_sink.Count, Is.EqualTo(0));
            Assert.That(t.position, Is.EqualTo(Vector3.zero),
                "a write after Remove must not reach the old transform");
        }

        [Test]
        public void UnregisterForgetsTheId()
        {
            _sink.Register(Id, NewTransform());

            _sink.Unregister(Id);

            Assert.That(_sink.Count, Is.EqualTo(0));
        }

        [Test]
        public void ADestroyedTransformIsSkippedWithoutThrowing()
        {
            var t = NewTransform();
            _sink.Register(Id, t);
            Object.DestroyImmediate(t.gameObject);

            Assert.DoesNotThrow(() => _sink.SetPosition(Id, 1f, 1f, 1f));
        }
    }
}
