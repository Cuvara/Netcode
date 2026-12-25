using System;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class GuildRolesTests
    {
        [TestCase(GuildRole.Leader, "leader")]
        [TestCase(GuildRole.Officer, "officer")]
        [TestCase(GuildRole.Member, "member")]
        public void ToWire_ReturnsServerString(GuildRole role, string wire)
        {
            Assert.AreEqual(wire, GuildRoles.ToWire(role));
        }

        [TestCase("leader", GuildRole.Leader)]
        [TestCase("officer", GuildRole.Officer)]
        [TestCase("member", GuildRole.Member)]
        public void Parse_ReadsServerString(string wire, GuildRole role)
        {
            Assert.AreEqual(role, GuildRoles.Parse(wire));
            Assert.IsTrue(GuildRoles.TryParse(wire, out GuildRole parsed));
            Assert.AreEqual(role, parsed);
        }

        [Test]
        public void RoundTrip_EveryDefinedRole()
        {
            foreach (GuildRole role in Enum.GetValues(typeof(GuildRole)))
            {
                Assert.AreEqual(role, GuildRoles.Parse(GuildRoles.ToWire(role)));
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Leader")]
        [TestCase("LEADER")]
        [TestCase("leaders")]
        [TestCase(" officer")]
        [TestCase("admin")]
        public void TryParse_ReturnsFalseForUnknown(string wire)
        {
            Assert.IsFalse(GuildRoles.TryParse(wire, out _));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("admin")]
        public void Parse_ThrowsForUnknown(string wire)
        {
            Assert.Throws<ArgumentException>(() => GuildRoles.Parse(wire));
        }

        [Test]
        public void ToWire_ThrowsForUndefinedValue()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => GuildRoles.ToWire((GuildRole)99));
        }
    }
}
