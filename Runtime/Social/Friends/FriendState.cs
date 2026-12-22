using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// The relationship between the local player and another user, as the server stores it
    /// for the session game (one edge per direction).
    /// </summary>
    public enum FriendState
    {
        /// <summary>The local player invited the other user and waits for an answer (wire: invite_sent).</summary>
        InviteSent = 0,
        /// <summary>The other user invited the local player (wire: invite_received).</summary>
        InviteReceived = 1,
        /// <summary>Both users accepted (wire: friend).</summary>
        Friend = 2,
        /// <summary>The local player blocked the other user (wire: blocked).</summary>
        Blocked = 3,
    }

    /// <summary>
    /// Maps <see cref="FriendState"/> to and from the strings of the friend RPCs.
    /// </summary>
    public static class FriendStates
    {
        /// <summary>Wire string of <see cref="FriendState.InviteSent"/>.</summary>
        public const string InviteSentWire = "invite_sent";
        /// <summary>Wire string of <see cref="FriendState.InviteReceived"/>.</summary>
        public const string InviteReceivedWire = "invite_received";
        /// <summary>Wire string of <see cref="FriendState.Friend"/>.</summary>
        public const string FriendWire = "friend";
        /// <summary>Wire string of <see cref="FriendState.Blocked"/>.</summary>
        public const string BlockedWire = "blocked";

        /// <summary>Returns the wire string of a state.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is not a defined state.</exception>
        public static string ToWire(FriendState state)
        {
            switch (state)
            {
                case FriendState.InviteSent: return InviteSentWire;
                case FriendState.InviteReceived: return InviteReceivedWire;
                case FriendState.Friend: return FriendWire;
                case FriendState.Blocked: return BlockedWire;
                default: throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown friend state.");
            }
        }

        /// <summary>Parses a wire string. The match is exact and case-sensitive.</summary>
        /// <exception cref="ArgumentException">The string is null, empty or not a known state.</exception>
        public static FriendState Parse(string wire)
        {
            if (!TryParse(wire, out var state))
            {
                throw new ArgumentException("Unknown friend state: '" + wire + "'.", nameof(wire));
            }
            return state;
        }

        /// <summary>Parses a wire string; returns false for null, empty or unknown values.</summary>
        public static bool TryParse(string wire, out FriendState state)
        {
            switch (wire)
            {
                case InviteSentWire: state = FriendState.InviteSent; return true;
                case InviteReceivedWire: state = FriendState.InviteReceived; return true;
                case FriendWire: state = FriendState.Friend; return true;
                case BlockedWire: state = FriendState.Blocked; return true;
                default: state = default; return false;
            }
        }
    }
}
