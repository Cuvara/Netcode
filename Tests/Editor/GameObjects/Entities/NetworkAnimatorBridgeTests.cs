using System.Collections.Generic;
using NUnit.Framework;
using Shared.GameLogic.Components;
using UnityEditor.Animations;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities.Tests.Editor
{
    /// <summary>
    /// Covers <see cref="NetworkAnimatorBridge"/>: one report per action occurrence, the
    /// once-per-attack retrigger, the reset on a recycled view and the Animator writes.
    /// Edit Mode does not run <c>OnEnable</c> for plain components, so every test calls
    /// <c>Bind()</c> itself, exactly as Unity would.
    /// </summary>
    [TestFixture]
    public sealed class NetworkAnimatorBridgeTests
    {
        private const string Id = "mob-1";
        private const string OtherId = "mob-2";
        private const string EntityType = "wolf";

        private readonly List<Object> _created = new List<Object>();
        private NetworkEntity _entity;
        private NetworkAnimatorBridge _bridge;

        [SetUp]
        public void SetUp()
        {
            var go = new GameObject("bridge-under-test");
            _created.Add(go);

            // RequireComponent adds the NetworkEntity when the bridge is added.
            _bridge = go.AddComponent<NetworkAnimatorBridge>();
            _entity = go.GetComponent<NetworkEntity>();
            _bridge.Bind();
            _entity.NotifySpawned(Id, false, EntityType);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
        }

        private void Frames(EntityAction action, uint seq, int count)
        {
            for (int i = 0; i < count; i++)
            {
                _entity.NotifyPose(16385u, action, seq);
            }
        }

        private Animator AttachAnimator(bool withParameters)
        {
            var controller = new AnimatorController();
            _created.Add(controller);
            controller.AddLayer("Base");
            if (withParameters)
            {
                controller.AddParameter("Action", AnimatorControllerParameterType.Int);
                controller.AddParameter("ActionRetrigger", AnimatorControllerParameterType.Trigger);
            }

            var animator = _bridge.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            _bridge.Animator = animator;
            return animator;
        }

        [Test]
        public void OneAttackGivesOneRetriggerAndTwoReports()
        {
            // Expected, written first: seq 5 is the first sighting (a change, not a retrigger);
            // seq 6 is the same action started over (a retrigger). Held frames report nothing.
            const int expectedRetriggers = 1;
            const int expectedReports = 2;

            Frames(EntityAction.Attacking, 5u, 3);
            Frames(EntityAction.Attacking, 6u, 3);

            Assert.That(_bridge.Retriggers, Is.EqualTo(expectedRetriggers));
            Assert.That(_bridge.ActionReports, Is.EqualTo(expectedReports));
        }

        [Test]
        public void TenAttacksGiveTenRetriggers()
        {
            // Expected, written first: seq 5 is already on screen when the count starts, so each of
            // the ten following attacks (seq 6..15) is one retrigger and one report; held frames
            // add none. Total reports are the first sighting plus ten.
            const int attacks = 10;
            const int expectedRetriggers = 10;
            const int expectedReports = 11;

            Frames(EntityAction.Attacking, 5u, 2);
            for (uint seq = 6u; seq < 6u + attacks; seq++)
            {
                Frames(EntityAction.Attacking, seq, 3);
            }

            Assert.That(_bridge.Retriggers, Is.EqualTo(expectedRetriggers));
            Assert.That(_bridge.ActionReports, Is.EqualTo(expectedReports));
        }

        [Test]
        public void TheSameSeqForSixtyFramesReportsOnce()
        {
            // Expected, written first: one report for the first sighting, none for the 59 repeats.
            const int expectedReports = 1;

            Frames(EntityAction.Attacking, 5u, 60);

            Assert.That(_bridge.ActionReports, Is.EqualTo(expectedReports));
            Assert.That(_bridge.Retriggers, Is.EqualTo(0));
        }

        [Test]
        public void ActionReportedCarriesTheActionAndTheRetriggerFlag()
        {
            var seen = new List<(EntityAction action, bool retriggered)>();
            _bridge.ActionReported += (action, retriggered) => seen.Add((action, retriggered));

            Frames(EntityAction.Attacking, 5u, 2);
            Frames(EntityAction.Attacking, 6u, 2);
            Frames(EntityAction.Idle, 6u, 2);

            // Expected, written first: first sighting, retrigger, then a plain change to Idle.
            Assert.That(seen.Count, Is.EqualTo(3));
            Assert.That(seen[0], Is.EqualTo((EntityAction.Attacking, false)));
            Assert.That(seen[1], Is.EqualTo((EntityAction.Attacking, true)));
            Assert.That(seen[2], Is.EqualTo((EntityAction.Idle, false)));
        }

        [Test]
        public void ARecycledViewReportsItsFirstPoseWithoutRetrigger()
        {
            // Expected, written first: the new entity reuses seq 5 of the old one. Without the
            // reset the tracker would see "same action, same seq" and report nothing; with it the
            // first pose is a report, and not a retrigger (the new entity has no shown action).
            Frames(EntityAction.Attacking, 5u, 2);
            Assert.That(_bridge.ActionReports, Is.EqualTo(1));

            var seen = new List<(EntityAction action, bool retriggered)>();
            _bridge.ActionReported += (action, retriggered) => seen.Add((action, retriggered));

            _entity.NotifyDespawned();
            _entity.NotifySpawned(OtherId, false, EntityType);
            Frames(EntityAction.Attacking, 5u, 2);

            Assert.That(seen.Count, Is.EqualTo(1));
            Assert.That(seen[0], Is.EqualTo((EntityAction.Attacking, false)));
            Assert.That(_bridge.Retriggers, Is.EqualTo(0));
        }

        [Test]
        public void AnUnboundBridgeReportsNothing()
        {
            _bridge.Unbind();

            Frames(EntityAction.Attacking, 5u, 2);
            Frames(EntityAction.Attacking, 6u, 2);

            Assert.That(_bridge.ActionReports, Is.EqualTo(0));
        }

        [Test]
        public void BindingTwiceDoesNotDoubleCount()
        {
            _bridge.Bind();
            _bridge.Bind();

            Frames(EntityAction.Attacking, 5u, 2);

            Assert.That(_bridge.ActionReports, Is.EqualTo(1),
                "a second Bind must not add a second subscription");
        }

        [Test]
        public void NoAnimatorStillReportsAndDoesNotThrow()
        {
            Assert.That(_bridge.Animator, Is.Null);

            Assert.DoesNotThrow(() =>
            {
                Frames(EntityAction.Attacking, 5u, 2);
                Frames(EntityAction.Attacking, 6u, 2);
                Frames(EntityAction.Unspecified, 6u, 2);
                _bridge.OnAction(EntityAction.Dead, true);
            });

            // Expected, written first: Attacking, retrigger, Unspecified, then the direct call.
            Assert.That(_bridge.ActionReports, Is.EqualTo(4));
            Assert.That(_bridge.Retriggers, Is.EqualTo(2));
        }

        [Test]
        public void AnAnimatorWithoutAControllerDoesNotThrow()
        {
            var animator = _bridge.gameObject.AddComponent<Animator>();
            _bridge.Animator = animator;

            Assert.DoesNotThrow(() => Frames(EntityAction.Attacking, 5u, 2));

            Assert.That(_bridge.ActionReports, Is.EqualTo(1));
        }

        [Test]
        public void AnAnimatorWithoutTheParametersDoesNotThrow()
        {
            AttachAnimator(withParameters: false);

            Assert.DoesNotThrow(() =>
            {
                Frames(EntityAction.Attacking, 5u, 2);
                Frames(EntityAction.Attacking, 6u, 2);
            });

            Assert.That(_bridge.ActionReports, Is.EqualTo(2));
        }

        [Test]
        public void ActionIsWrittenToTheIntParameterAndRetriggerSetsTheTrigger()
        {
            var animator = AttachAnimator(withParameters: true);
            if (animator.parameterCount == 0)
            {
                Assert.Inconclusive("The Animator did not bind its in-memory controller in Edit Mode.");
            }

            // Expected, written first: first sighting writes Action = 3 and no trigger.
            Frames(EntityAction.Attacking, 5u, 2);
            Assert.That(animator.GetInteger("Action"), Is.EqualTo((int)EntityAction.Attacking));
            Assert.That(animator.GetBool("ActionRetrigger"), Is.False,
                "the first sighting of an action is not a retrigger");

            // The retrigger of the same action raises the trigger and keeps the int.
            Frames(EntityAction.Attacking, 6u, 2);
            Assert.That(animator.GetInteger("Action"), Is.EqualTo((int)EntityAction.Attacking));
            Assert.That(animator.GetBool("ActionRetrigger"), Is.True);

            // A change of action rewrites the int.
            Frames(EntityAction.Dead, 6u, 1);
            Assert.That(animator.GetInteger("Action"), Is.EqualTo((int)EntityAction.Dead));
        }

        [Test]
        public void UnspecifiedIsReportedButWritesNoAnimatorParameter()
        {
            var animator = AttachAnimator(withParameters: true);
            if (animator.parameterCount == 0)
            {
                Assert.Inconclusive("The Animator did not bind its in-memory controller in Edit Mode.");
            }

            Frames(EntityAction.Attacking, 5u, 1);
            int reportsBefore = _bridge.ActionReports;

            // Expected, written first: Unspecified is a change, so it is reported (one more
            // report), but the int keeps Attacking: Unspecified means "server sent nothing".
            Frames(EntityAction.Unspecified, 5u, 2);

            Assert.That(_bridge.ActionReports, Is.EqualTo(reportsBefore + 1));
            Assert.That(animator.GetInteger("Action"), Is.EqualTo((int)EntityAction.Attacking));
        }
    }
}
