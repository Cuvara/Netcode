using NUnit.Framework;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class MatchReasonsTests
    {
        [Test]
        public void CancelReasons_MatchTheServerStrings()
        {
            Assert.AreEqual("party_changed", MatchCancelReasons.PartyChanged);
            Assert.AreEqual("ticket_gone", MatchCancelReasons.TicketGone);
            Assert.AreEqual("conflict", MatchCancelReasons.Conflict);
        }

        [Test]
        public void TimeoutReasons_MatchTheServerStrings()
        {
            Assert.AreEqual("expired", MatchTimeoutReasons.Expired);
            Assert.AreEqual("party_changed", MatchTimeoutReasons.PartyChanged);
        }

        [TestCase("party_changed", true)]
        [TestCase("ticket_gone", true)]
        [TestCase("conflict", true)]
        [TestCase("expired", false)]
        [TestCase("Conflict", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void CancelReasons_IsKnown(string reason, bool known)
        {
            Assert.AreEqual(known, MatchCancelReasons.IsKnown(reason));
        }

        [TestCase("expired", true)]
        [TestCase("party_changed", true)]
        [TestCase("ticket_gone", false)]
        [TestCase("Expired", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void TimeoutReasons_IsKnown(string reason, bool known)
        {
            Assert.AreEqual(known, MatchTimeoutReasons.IsKnown(reason));
        }

        [Test]
        public void MatchCancelled_KeepsAnUnknownReason_AndNeverReturnsNull()
        {
            Assert.AreEqual("new_reason", new MatchCancelled("new_reason").Reason);
            Assert.AreEqual(string.Empty, new MatchCancelled(null).Reason);
        }

        [Test]
        public void MatchmakerTimeout_CarriesTicketAndReason()
        {
            var ticket = new MatchmakingTicket("t1", "dungeon_01", new System.DateTime(2026, 12, 22, 10, 0, 0, System.DateTimeKind.Utc));

            var timeout = new MatchmakerTimeout(ticket, MatchTimeoutReasons.PartyChanged);

            Assert.AreSame(ticket, timeout.Ticket);
            Assert.AreEqual("party_changed", timeout.Reason);
            Assert.AreEqual(string.Empty, new MatchmakerTimeout(null, null).Reason);
            Assert.IsNull(new MatchmakerTimeout(null, "expired").Ticket);
        }
    }
}
