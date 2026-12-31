using System;
using System.Collections.Generic;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Presentation.Overlay;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.World;
using NUnit.Framework;

namespace Cuvara.Netcode.Tests.Headless.Presentation.Overlay
{
    /// <summary>
    /// The HUD view model over a real <see cref="WorldState"/>: change notifications fire once per
    /// change and not on a no-op refresh, health fractions, target set/lost/cleared, connection
    /// state mapping, a null world and a session reset.
    /// </summary>
    public sealed class HudViewModelTests
    {
        private const string Local = "local-user";
        private const string Mob = "mob-1";

        private static WorldState World(params ResolvedEntity[] entities)
        {
            var world = new WorldState();
            Apply(world, 1, entities);
            return world;
        }

        private static void Apply(WorldState world, long tick, params ResolvedEntity[] entities) =>
            world.Apply(new ResolvedSnapshot(tick, 0L, true, entities, Array.Empty<string>()));

        private static ResolvedEntity Player(int hp, int maxHp) =>
            new ResolvedEntity(Local, "player", 0f, 0f, hp, maxHp);

        private static ResolvedEntity Mobile(int hp, int maxHp) =>
            new ResolvedEntity(Mob, "mob", 1f, 1f, hp, maxHp);

        private static List<string> Record(HudViewModel hud)
        {
            var changed = new List<string>();
            hud.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            return changed;
        }

        // ---- local health ---------------------------------------------------------------------

        [Test]
        public void Initial_StateIsEmpty()
        {
            var hud = new HudViewModel();

            Assert.That(hud.HasLocal, Is.False);
            Assert.That(hud.LocalHp, Is.EqualTo(0));
            Assert.That(hud.LocalMaxHp, Is.EqualTo(0));
            Assert.That(hud.LocalHealthFraction, Is.EqualTo(0f));
            Assert.That(hud.HasTarget, Is.False);
            Assert.That(hud.TargetId, Is.Null);
            Assert.That(hud.TargetType, Is.Null);
            Assert.That(hud.ConnectionState, Is.EqualTo(NetworkClientState.Disconnected));
            Assert.That(hud.IsInWorld, Is.False);
            Assert.That(hud.IsReconnecting, Is.False);
        }

        [Test]
        public void Refresh_ReadsLocalHealth()
        {
            var hud = new HudViewModel();

            hud.Refresh(World(Player(60, 120)), Local, NetworkClientState.InWorld);

            Assert.That(hud.HasLocal, Is.True);
            Assert.That(hud.LocalHp, Is.EqualTo(60));
            Assert.That(hud.LocalMaxHp, Is.EqualTo(120));
            Assert.That(hud.LocalHealthFraction, Is.EqualTo(0.5f));
        }

        [Test]
        public void Refresh_RaisesOncePerChangedProperty()
        {
            var hud = new HudViewModel();
            var changed = Record(hud);

            hud.Refresh(World(Player(50, 100)), Local, NetworkClientState.Disconnected);

            Assert.That(changed, Is.EquivalentTo(new[]
            {
                nameof(HudViewModel.HasLocal),
                nameof(HudViewModel.LocalHp),
                nameof(HudViewModel.LocalMaxHp),
                nameof(HudViewModel.LocalHealthFraction),
            }));
            Assert.That(changed, Is.Unique);
        }

        [Test]
        public void Refresh_SameWorldTwice_RaisesNothingSecondTime()
        {
            var hud = new HudViewModel();
            var world = World(Player(50, 100), Mobile(10, 20));
            hud.SetTarget(Mob);
            hud.Refresh(world, Local, NetworkClientState.InWorld);
            var changed = Record(hud);

            hud.Refresh(world, Local, NetworkClientState.InWorld);

            Assert.That(changed, Is.Empty);
        }

        [Test]
        public void Refresh_HpChangeOnly_RaisesHpAndFraction()
        {
            var hud = new HudViewModel();
            var world = World(Player(100, 100));
            hud.Refresh(world, Local, NetworkClientState.InWorld);
            var changed = Record(hud);

            Apply(world, 2, Player(25, 100));
            hud.Refresh(world, Local, NetworkClientState.InWorld);

            Assert.That(changed, Is.EqualTo(new[]
            {
                nameof(HudViewModel.LocalHp),
                nameof(HudViewModel.LocalHealthFraction),
            }));
            Assert.That(hud.LocalHealthFraction, Is.EqualTo(0.25f));
        }

        [Test]
        public void Refresh_LocalLeavesWorld_ClearsLocal()
        {
            var hud = new HudViewModel();
            hud.Refresh(World(Player(50, 100)), Local, NetworkClientState.InWorld);

            hud.Refresh(World(Mobile(1, 1)), Local, NetworkClientState.InWorld);

            Assert.That(hud.HasLocal, Is.False);
            Assert.That(hud.LocalHp, Is.EqualTo(0));
            Assert.That(hud.LocalMaxHp, Is.EqualTo(0));
            Assert.That(hud.LocalHealthFraction, Is.EqualTo(0f));
        }

        [TestCase(0, 0, 0f)]
        [TestCase(10, 0, 0f)]
        [TestCase(10, -5, 0f)]
        [TestCase(0, 100, 0f)]
        [TestCase(-10, 100, 0f)]
        [TestCase(150, 100, 1f)]
        [TestCase(100, 100, 1f)]
        [TestCase(1, 4, 0.25f)]
        public void LocalHealthFraction_EdgeCases(int hp, int maxHp, float expected)
        {
            var hud = new HudViewModel();

            hud.Refresh(World(Player(hp, maxHp)), Local, NetworkClientState.InWorld);

            Assert.That(hud.LocalHealthFraction, Is.EqualTo(expected));
        }

        [Test]
        public void Refresh_NullOrEmptyLocalId_MeansNoLocal()
        {
            var hud = new HudViewModel();
            var world = World(Player(50, 100));

            hud.Refresh(world, null, NetworkClientState.InWorld);
            Assert.That(hud.HasLocal, Is.False);

            hud.Refresh(world, string.Empty, NetworkClientState.InWorld);
            Assert.That(hud.HasLocal, Is.False);
        }

        // ---- target ---------------------------------------------------------------------------

        [Test]
        public void SetTarget_ThenRefresh_ReadsTarget()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);

            hud.Refresh(World(Player(100, 100), Mobile(30, 40)), Local, NetworkClientState.InWorld);

            Assert.That(hud.HasTarget, Is.True);
            Assert.That(hud.TargetId, Is.EqualTo(Mob));
            Assert.That(hud.TargetType, Is.EqualTo("mob"));
            Assert.That(hud.TargetHp, Is.EqualTo(30));
            Assert.That(hud.TargetMaxHp, Is.EqualTo(40));
            Assert.That(hud.TargetHealthFraction, Is.EqualTo(0.75f));
        }

        [Test]
        public void SetTarget_RaisesIdAndHasTargetOnce_SameIdIsNoOp()
        {
            var hud = new HudViewModel();
            var changed = Record(hud);

            hud.SetTarget(Mob);
            hud.SetTarget(Mob);

            Assert.That(changed, Is.EqualTo(new[]
            {
                nameof(HudViewModel.TargetId),
                nameof(HudViewModel.HasTarget),
            }));
        }

        [Test]
        public void SetTarget_Different_KeepsHasTargetAndDropsOldValues()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);
            hud.Refresh(World(Mobile(30, 40)), Local, NetworkClientState.InWorld);
            var changed = Record(hud);

            hud.SetTarget("mob-2");

            Assert.That(changed, Does.Not.Contain(nameof(HudViewModel.HasTarget)));
            Assert.That(changed, Does.Contain(nameof(HudViewModel.TargetId)));
            Assert.That(hud.TargetId, Is.EqualTo("mob-2"));
            Assert.That(hud.HasTarget, Is.True);
            Assert.That(hud.TargetType, Is.Null);
            Assert.That(hud.TargetHp, Is.EqualTo(0));
            Assert.That(hud.TargetHealthFraction, Is.EqualTo(0f));
        }

        [Test]
        public void SetTarget_NullOrEmpty_Clears()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);

            hud.SetTarget(null);
            Assert.That(hud.HasTarget, Is.False);

            hud.SetTarget(Mob);
            hud.SetTarget(string.Empty);
            Assert.That(hud.HasTarget, Is.False);
            Assert.That(hud.TargetId, Is.Null);
        }

        [Test]
        public void ClearTarget_ClearsValuesAndRaises_NoOpWithoutTarget()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);
            hud.Refresh(World(Mobile(30, 40)), Local, NetworkClientState.InWorld);
            var changed = Record(hud);

            hud.ClearTarget();

            Assert.That(hud.HasTarget, Is.False);
            Assert.That(hud.TargetType, Is.Null);
            Assert.That(hud.TargetHp, Is.EqualTo(0));
            Assert.That(hud.TargetMaxHp, Is.EqualTo(0));
            Assert.That(hud.TargetHealthFraction, Is.EqualTo(0f));
            Assert.That(changed, Does.Contain(nameof(HudViewModel.TargetId)));
            Assert.That(changed, Does.Contain(nameof(HudViewModel.HasTarget)));

            changed.Clear();
            hud.ClearTarget();
            Assert.That(changed, Is.Empty);
        }

        [Test]
        public void Refresh_TargetLeftWorld_ClearsTarget()
        {
            var hud = new HudViewModel();
            var world = World(Player(100, 100), Mobile(30, 40));
            hud.SetTarget(Mob);
            hud.Refresh(world, Local, NetworkClientState.InWorld);
            var changed = Record(hud);

            world.Apply(new ResolvedSnapshot(2, 0L, false, Array.Empty<ResolvedEntity>(), new[] { Mob }));
            hud.Refresh(world, Local, NetworkClientState.InWorld);

            Assert.That(hud.HasTarget, Is.False);
            Assert.That(hud.TargetId, Is.Null);
            Assert.That(hud.TargetHp, Is.EqualTo(0));
            Assert.That(hud.HasLocal, Is.True);
            Assert.That(changed, Does.Contain(nameof(HudViewModel.TargetId)));
            Assert.That(changed, Does.Contain(nameof(HudViewModel.HasTarget)));
        }

        [Test]
        public void Refresh_TargetHpChange_RaisesTargetHpAndFraction()
        {
            var hud = new HudViewModel();
            var world = World(Mobile(40, 40));
            hud.SetTarget(Mob);
            hud.Refresh(world, Local, NetworkClientState.InWorld);
            var changed = Record(hud);

            Apply(world, 2, Mobile(10, 40));
            hud.Refresh(world, Local, NetworkClientState.InWorld);

            Assert.That(changed, Is.EqualTo(new[]
            {
                nameof(HudViewModel.TargetHp),
                nameof(HudViewModel.TargetHealthFraction),
            }));
        }

        [Test]
        public void TargetHealthFraction_ZeroMaxHp_IsZero()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);

            hud.Refresh(World(Mobile(5, 0)), Local, NetworkClientState.InWorld);

            Assert.That(hud.TargetHealthFraction, Is.EqualTo(0f));
        }

        // ---- connection state -----------------------------------------------------------------

        [TestCase(NetworkClientState.Disconnected, false, false)]
        [TestCase(NetworkClientState.Authenticating, false, false)]
        [TestCase(NetworkClientState.Assigning, false, false)]
        [TestCase(NetworkClientState.Joining, false, false)]
        [TestCase(NetworkClientState.InWorld, true, false)]
        [TestCase(NetworkClientState.Transferring, false, false)]
        [TestCase(NetworkClientState.Ended, false, false)]
        [TestCase(NetworkClientState.Reconnecting, false, true)]
        public void ConnectionState_MapsFlags(NetworkClientState state, bool inWorld, bool reconnecting)
        {
            var hud = new HudViewModel();

            hud.Refresh(new WorldState(), Local, state);

            Assert.That(hud.ConnectionState, Is.EqualTo(state));
            Assert.That(hud.IsInWorld, Is.EqualTo(inWorld));
            Assert.That(hud.IsReconnecting, Is.EqualTo(reconnecting));
        }

        [Test]
        public void ConnectionState_Change_RaisesStateAndFlagsOnce()
        {
            var hud = new HudViewModel();
            hud.Refresh(null, null, NetworkClientState.InWorld);
            var changed = Record(hud);

            hud.Refresh(null, null, NetworkClientState.Reconnecting);

            Assert.That(changed, Is.EquivalentTo(new[]
            {
                nameof(HudViewModel.ConnectionState),
                nameof(HudViewModel.IsInWorld),
                nameof(HudViewModel.IsReconnecting),
            }));

            changed.Clear();
            hud.Refresh(null, null, NetworkClientState.Reconnecting);
            Assert.That(changed, Is.Empty);
        }

        [Test]
        public void ConnectionState_BetweenTwoNonFlagStates_RaisesOnlyState()
        {
            var hud = new HudViewModel();
            hud.Refresh(null, null, NetworkClientState.Joining);
            var changed = Record(hud);

            hud.Refresh(null, null, NetworkClientState.Ended);

            Assert.That(changed, Is.EqualTo(new[] { nameof(HudViewModel.ConnectionState) }));
        }

        // ---- null world, session --------------------------------------------------------------

        [Test]
        public void Refresh_NullWorld_TreatsAsEmptyAndClearsEverything()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);
            hud.Refresh(World(Player(50, 100), Mobile(30, 40)), Local, NetworkClientState.InWorld);

            hud.Refresh((WorldState)null, Local, NetworkClientState.Disconnected);

            Assert.That(hud.HasLocal, Is.False);
            Assert.That(hud.LocalHp, Is.EqualTo(0));
            Assert.That(hud.HasTarget, Is.False);
            Assert.That(hud.ConnectionState, Is.EqualTo(NetworkClientState.Disconnected));
        }

        [Test]
        public void Refresh_Session_ReadsItsWorldAndUserId()
        {
            var hud = new HudViewModel();
            var session = new FakePresentationSession(new List<string>());
            Apply(session.World, 1, Player(80, 100));
            session.UserId = Local;

            hud.Refresh(session, NetworkClientState.InWorld);

            Assert.That(hud.HasLocal, Is.True);
            Assert.That(hud.LocalHp, Is.EqualTo(80));
            Assert.That(hud.IsInWorld, Is.True);
        }

        [Test]
        public void Refresh_NullSession_TreatsAsEmptyWorld()
        {
            var hud = new HudViewModel();
            hud.Refresh(World(Player(50, 100)), Local, NetworkClientState.InWorld);

            hud.Refresh((Cuvara.Netcode.Presentation.IPresentationSession)null, NetworkClientState.Disconnected);

            Assert.That(hud.HasLocal, Is.False);
            Assert.That(hud.ConnectionState, Is.EqualTo(NetworkClientState.Disconnected));
        }

        [Test]
        public void ResetSession_ClearsLocalAndTarget_KeepsConnectionState()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);
            hud.Refresh(World(Player(50, 100), Mobile(30, 40)), Local, NetworkClientState.InWorld);
            var changed = Record(hud);

            hud.ResetSession();

            Assert.That(hud.HasLocal, Is.False);
            Assert.That(hud.LocalHp, Is.EqualTo(0));
            Assert.That(hud.LocalMaxHp, Is.EqualTo(0));
            Assert.That(hud.LocalHealthFraction, Is.EqualTo(0f));
            Assert.That(hud.HasTarget, Is.False);
            Assert.That(hud.TargetHp, Is.EqualTo(0));
            Assert.That(hud.ConnectionState, Is.EqualTo(NetworkClientState.InWorld));
            Assert.That(changed, Does.Not.Contain(nameof(HudViewModel.ConnectionState)));
            Assert.That(changed, Is.Unique);

            changed.Clear();
            hud.ResetSession();
            Assert.That(changed, Is.Empty);
        }

        [Test]
        public void Refresh_InSteadyState_DoesNotAllocate()
        {
            var hud = new HudViewModel();
            hud.SetTarget(Mob);
            WorldState world = World(Player(60, 120), Mobile(30, 40));

            hud.Refresh(world, Local, NetworkClientState.InWorld);
            hud.Refresh(world, Local, NetworkClientState.InWorld);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                hud.Refresh(world, Local, NetworkClientState.InWorld);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0L));
            Assert.That(hud.LocalHp, Is.EqualTo(60));
            Assert.That(hud.TargetHp, Is.EqualTo(30));
        }

        [Test]
        public void Refresh_WithoutSubscribers_DoesNotThrow()
        {
            var hud = new HudViewModel();

            Assert.DoesNotThrow(() =>
            {
                hud.SetTarget(Mob);
                hud.Refresh(World(Player(1, 2)), Local, NetworkClientState.InWorld);
                hud.ResetSession();
            });
        }
    }
}
