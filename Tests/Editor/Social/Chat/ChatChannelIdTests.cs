using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class ChatChannelIdTests
    {
        [Test]
        public void Zone_BuildsAdrTarget()
        {
            ChatChannelId id = ChatChannelId.Zone("rpg", "map_01");

            Assert.AreEqual(ChatChannelKind.Zone, id.Kind);
            Assert.AreEqual("zone.rpg.map_01", id.Target);
            Assert.AreEqual("zone.rpg.map_01", id.ToString());
        }

        [Test]
        public void Party_BuildsAdrTarget()
        {
            ChatChannelId id = ChatChannelId.Party("rpg", "0123abcd");

            Assert.AreEqual(ChatChannelKind.Party, id.Kind);
            Assert.AreEqual("party.rpg.0123abcd", id.Target);
        }

        [Test]
        public void Guild_UsesTheGroupIdAsTarget()
        {
            ChatChannelId id = ChatChannelId.Guild("a1b2-group");

            Assert.AreEqual(ChatChannelKind.Guild, id.Kind);
            Assert.AreEqual("a1b2-group", id.Target);
        }

        [Test]
        public void Whisper_BuildsTargetWithoutPairHash()
        {
            ChatChannelId id = ChatChannelId.Whisper("user-42");

            Assert.AreEqual(ChatChannelKind.Whisper, id.Kind);
            Assert.AreEqual("whisper.user-42", id.Target);
            Assert.IsFalse(id.Target.StartsWith("w.", StringComparison.Ordinal));
        }

        [TestCase(null, "map")]
        [TestCase("", "map")]
        [TestCase("rpg", null)]
        [TestCase("rpg", "")]
        [TestCase("r.pg", "map")]
        [TestCase("rpg", "ma.p")]
        public void Zone_RejectsEmptyOrDottedParts(string game, string map)
        {
            Assert.Throws<ArgumentException>(() => ChatChannelId.Zone(game, map));
        }

        [TestCase(null, "p")]
        [TestCase("rpg", "")]
        [TestCase("r.pg", "p")]
        [TestCase("rpg", "p.q")]
        public void Party_RejectsEmptyOrDottedParts(string game, string party)
        {
            Assert.Throws<ArgumentException>(() => ChatChannelId.Party(game, party));
        }

        [Test]
        public void Zone_AcceptsNameOfExactly64Bytes_AndRefusesOneMore()
        {
            // "zone.rpg." is 9 bytes, so a 55 byte map id makes a 64 byte name.
            ChatChannelId ok = ChatChannelId.Zone("rpg", new string('m', 55));
            Assert.AreEqual(ChatLimits.MaxRoomNameBytes, System.Text.Encoding.UTF8.GetByteCount(ok.Target));

            Assert.Throws<ArgumentException>(() => ChatChannelId.Zone("rpg", new string('m', 56)));
        }

        [Test]
        public void Party_AcceptsNameOfExactly64Bytes_AndRefusesOneMore()
        {
            // "party.rpg." is 10 bytes, so a 54 byte party id makes a 64 byte name.
            ChatChannelId ok = ChatChannelId.Party("rpg", new string('p', 54));
            Assert.AreEqual(ChatLimits.MaxRoomNameBytes, System.Text.Encoding.UTF8.GetByteCount(ok.Target));

            Assert.Throws<ArgumentException>(() => ChatChannelId.Party("rpg", new string('p', 55)));
        }

        [Test]
        public void RoomName_LengthIsCountedInUtf8Bytes_NotChars()
        {
            // 28 two-byte characters = 56 bytes (> 55 allowed for a zone map id), 28 chars (< 55).
            string map = new string('é', 28);

            Assert.Throws<ArgumentException>(() => ChatChannelId.Zone("rpg", map));
        }

        [Test]
        public void GuildAndWhisper_RejectEmpty()
        {
            Assert.Throws<ArgumentException>(() => ChatChannelId.Guild(null));
            Assert.Throws<ArgumentException>(() => ChatChannelId.Guild(""));
            Assert.Throws<ArgumentException>(() => ChatChannelId.Whisper(null));
            Assert.Throws<ArgumentException>(() => ChatChannelId.Whisper(" "));
        }

        [Test]
        public void Equality_IsByKindAndTarget()
        {
            ChatChannelId a = ChatChannelId.Zone("rpg", "map_01");
            ChatChannelId b = ChatChannelId.Zone("rpg", "map_01");
            ChatChannelId other = ChatChannelId.Zone("rpg", "map_02");

            Assert.IsTrue(a.Equals(b));
            Assert.IsTrue(a == b);
            Assert.IsFalse(a != b);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.IsFalse(a.Equals(other));
            Assert.IsTrue(a != other);
            Assert.IsTrue(a.Equals((object)b));
            Assert.IsFalse(a.Equals((object)"zone.rpg.map_01"));
        }

        [Test]
        public void SameTargetText_ButDifferentKind_IsNotEqual()
        {
            Assert.AreNotEqual(ChatChannelId.Guild("abc"), ChatChannelId.Whisper("abc"));
        }

        [Test]
        public void WorksAsDictionaryKey_AndDefaultIsSafe()
        {
            var set = new HashSet<ChatChannelId> { ChatChannelId.Guild("g1") };

            Assert.IsTrue(set.Contains(ChatChannelId.Guild("g1")));
            Assert.IsFalse(set.Contains(ChatChannelId.Guild("g2")));

            ChatChannelId unset = default;
            Assert.IsNull(unset.Target);
            Assert.AreEqual(string.Empty, unset.ToString());
            Assert.DoesNotThrow(() => unset.GetHashCode());
            Assert.AreEqual(default(ChatChannelId), unset);
        }
    }
}
