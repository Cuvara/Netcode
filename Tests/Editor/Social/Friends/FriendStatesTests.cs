using System;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class FriendStatesTests
    {
        [TestCase(FriendState.InviteSent, "invite_sent")]
        [TestCase(FriendState.InviteReceived, "invite_received")]
        [TestCase(FriendState.Friend, "friend")]
        [TestCase(FriendState.Blocked, "blocked")]
        public void ToWire_ReturnsServerString(FriendState state, string wire)
        {
            Assert.AreEqual(wire, FriendStates.ToWire(state));
        }

        [TestCase("invite_sent", FriendState.InviteSent)]
        [TestCase("invite_received", FriendState.InviteReceived)]
        [TestCase("friend", FriendState.Friend)]
        [TestCase("blocked", FriendState.Blocked)]
        public void Parse_ReadsServerString(string wire, FriendState state)
        {
            Assert.AreEqual(state, FriendStates.Parse(wire));
            Assert.IsTrue(FriendStates.TryParse(wire, out FriendState parsed));
            Assert.AreEqual(state, parsed);
        }

        [Test]
        public void RoundTrip_EveryDefinedState()
        {
            foreach (FriendState state in Enum.GetValues(typeof(FriendState)))
            {
                Assert.AreEqual(state, FriendStates.Parse(FriendStates.ToWire(state)));
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Friend")]
        [TestCase("FRIEND")]
        [TestCase("friends")]
        [TestCase(" friend")]
        [TestCase("pending")]
        public void TryParse_ReturnsFalseForUnknown(string wire)
        {
            Assert.IsFalse(FriendStates.TryParse(wire, out _));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("pending")]
        public void Parse_ThrowsForUnknown(string wire)
        {
            Assert.Throws<ArgumentException>(() => FriendStates.Parse(wire));
        }

        [Test]
        public void ToWire_ThrowsForUndefinedValue()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => FriendStates.ToWire((FriendState)99));
        }
    }
}
