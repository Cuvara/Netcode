using System.Collections.Generic;
using NUnit.Framework;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.World;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// <see cref="WorldState.CountRemotePlayers"/>: how many OTHER players are visible.
    /// </summary>
    /// <remarks>
    /// <see cref="WorldState.Count"/> includes server enemies and every other non-player
    /// entity, so a probe waiting for <c>Count &gt;= 2</c> saw a "peer" the moment a mob
    /// appeared and released its hold before a second client joined. These cases pin the
    /// distinction, with the mob case being the regression.
    /// </remarks>
    public class WorldStateRemotePlayerCountTests
    {
        private const string Self = "user-self";

        private static ResolvedEntity Player(string id, float x) =>
            new ResolvedEntity(id, "player", x, 0f, 100, 100);

        private static ResolvedEntity Mob(string id, float x) =>
            new ResolvedEntity(id, "mob", x, 0f, 100, 100);

        private static WorldState WorldWith(params ResolvedEntity[] entities)
        {
            var world = new WorldState();
            world.Apply(new ResolvedSnapshot(1, 0L, true, entities, new string[0]));
            return world;
        }

        [Test]
        public void OnlySelf_CountsZero()
        {
            var world = WorldWith(Player(Self, 0));

            Assert.AreEqual(0, world.CountRemotePlayers(Self));
        }

        /// <summary>The bug: mobs made <c>Count &gt;= 2</c> true with no second client.</summary>
        [Test]
        public void SelfAndMobs_CountsZero_EvenThoughCountIsFour()
        {
            var world = WorldWith(Player(Self, 0), Mob("m1", 1), Mob("m2", 2), Mob("m3", 3));

            Assert.AreEqual(4, world.Count, "the raw count is what misled the probe");
            Assert.AreEqual(0, world.CountRemotePlayers(Self));
        }

        [Test]
        public void OneOtherPlayerAmongMobs_CountsOne()
        {
            var world = WorldWith(Player(Self, 0), Player("user-b", 1), Mob("m1", 2), Mob("m2", 3));

            Assert.AreEqual(1, world.CountRemotePlayers(Self));
        }

        [Test]
        public void TwoOtherPlayers_CountsTwo()
        {
            var world = WorldWith(Player(Self, 0), Player("user-b", 1), Player("user-c", 2));

            Assert.AreEqual(2, world.CountRemotePlayers(Self));
        }

        [TestCase(null)]
        [TestCase("")]
        public void NullOrEmptySelfId_CountsEveryPlayer(string selfId)
        {
            var world = WorldWith(Player(Self, 0), Player("user-b", 1), Mob("m1", 2));

            Assert.AreEqual(2, world.CountRemotePlayers(selfId));
        }

        [Test]
        public void ARemovedPlayer_DropsTheCount()
        {
            var world = WorldWith(Player(Self, 0), Player("user-b", 1));
            Assert.AreEqual(1, world.CountRemotePlayers(Self));

            world.Apply(new ResolvedSnapshot(
                2, 0L, false, new ResolvedEntity[0], new[] { "user-b" }));

            Assert.AreEqual(0, world.CountRemotePlayers(Self));
        }

        [Test]
        public void AnEmptyWorld_CountsZero()
        {
            Assert.AreEqual(0, new WorldState().CountRemotePlayers(Self));
        }
    }
}
