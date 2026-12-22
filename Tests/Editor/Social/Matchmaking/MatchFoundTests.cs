using System;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class MatchFoundTests
    {
        private static readonly DateTime Expires = new DateTime(2026, 12, 22, 10, 2, 0, DateTimeKind.Utc);

        [Test]
        public void PartyIdForEnterWorld_ReturnsPrefixedMatchId()
        {
            var found = new MatchFound("abc123", "dungeon_01", Expires);

            Assert.AreEqual("m:abc123", found.PartyIdForEnterWorld);
            Assert.AreEqual("dungeon_01", found.ContentId);
            Assert.AreEqual(Expires, found.ExpiresAtUtc);
        }

        [Test]
        public void PartyIdForEnterWorld_ParsesBackToTheMatchId()
        {
            var found = new MatchFound("abc123", "dungeon_01", Expires);

            Assert.IsTrue(MatchIds.TryParse(found.PartyIdForEnterWorld, out string matchId));
            Assert.AreEqual(found.MatchId, matchId);
        }

        [TestCase("")]
        [TestCase("a:b")]
        public void PartyIdForEnterWorld_ThrowsForInvalidMatchId(string matchId)
        {
            var found = new MatchFound(matchId, "dungeon_01", Expires);

            Assert.Throws<ArgumentException>(() => { string _ = found.PartyIdForEnterWorld; });
        }
    }
}
