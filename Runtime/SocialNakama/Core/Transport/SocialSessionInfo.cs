using System;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// Who the social services act for: the session game (ADR-33 session variable <c>game</c>)
    /// and the local user id. Notifications of another game are dropped against <see cref="Game"/>.
    /// </summary>
    public sealed class SocialSessionInfo
    {
        /// <summary>Creates the info.</summary>
        /// <exception cref="ArgumentException">A value is null or empty.</exception>
        public SocialSessionInfo(string game, string userId)
        {
            if (string.IsNullOrEmpty(game)) throw new ArgumentException("Game must not be empty.", nameof(game));
            if (string.IsNullOrEmpty(userId)) throw new ArgumentException("User id must not be empty.", nameof(userId));
            Game = game;
            UserId = userId;
        }

        /// <summary>The session game id.</summary>
        public string Game { get; }

        /// <summary>The local user id.</summary>
        public string UserId { get; }
    }
}
