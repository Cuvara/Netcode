using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// One friend edge of the local player in the session game: a friend, a pending invite
    /// in either direction, or a blocked user. Immutable.
    /// </summary>
    public sealed class Friend
    {
        /// <summary>Creates a friend edge.</summary>
        public Friend(string userId, string username, FriendState state, DateTime sinceUtc, bool online)
        {
            UserId = userId;
            Username = username;
            State = state;
            SinceUtc = sinceUtc;
            Online = online;
        }

        /// <summary>The other user's id.</summary>
        public string UserId { get; }

        /// <summary>The other user's display name; empty when the server could not resolve it.</summary>
        public string Username { get; }

        /// <summary>The relationship state.</summary>
        public FriendState State { get; }

        /// <summary>When the edge entered its current state, in UTC.</summary>
        public DateTime SinceUtc { get; }

        /// <summary>
        /// Whether the user is online. Only meaningful for <see cref="FriendState.Friend"/>
        /// edges, which are the ones the presence feed follows.
        /// </summary>
        public bool Online { get; }
    }
}
