using System;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class MatchIdsTests
    {
        private const string Id = "0123456789abcdef0123456789abcdef";

        [Test]
        public void PartyIdPrefix_IsTheAdr37Prefix()
        {
            Assert.AreEqual("m:", MatchIds.PartyIdPrefix);
        }

        [Test]
        public void ToPartyId_PrefixesTheMatchId()
        {
            Assert.AreEqual("m:" + Id, MatchIds.ToPartyId(Id));
        }

        [Test]
        public void RoundTrip_ToPartyIdThenTryParse_ReturnsTheMatchId()
        {
            string partyId = MatchIds.ToPartyId(Id);

            Assert.IsTrue(MatchIds.TryParse(partyId, out string matchId));
            Assert.AreEqual(Id, matchId);
            Assert.IsTrue(MatchIds.IsMatchPartyId(partyId));
        }

        [TestCase(null)]
        [TestCase("")]
        public void ToPartyId_RefusesEmptyId(string matchId)
        {
            Assert.Throws<ArgumentException>(() => MatchIds.ToPartyId(matchId));
        }

        [TestCase("a:b")]
        [TestCase(":")]
        [TestCase("m:abc")]
        [TestCase("abc:")]
        public void ToPartyId_RefusesIdContainingColon(string matchId)
        {
            Assert.Throws<ArgumentException>(() => MatchIds.ToPartyId(matchId));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("m:")]
        [TestCase("m:a:b")]
        [TestCase("M:abc")]
        [TestCase("abc")]
        [TestCase("0123456789abcdef0123456789abcdef")]
        [TestCase("x:abc")]
        public void TryParse_RejectsAnythingButAPrefixedId(string partyId)
        {
            Assert.IsFalse(MatchIds.TryParse(partyId, out string matchId));
            Assert.IsNull(matchId);
            Assert.IsFalse(MatchIds.IsMatchPartyId(partyId));
        }

        [Test]
        public void StoragePartyId_IsNotAMatchPartyId()
        {
            Assert.IsFalse(MatchIds.IsMatchPartyId("f00dfeedf00dfeedf00dfeedf00dfeed"));
        }
    }
}
