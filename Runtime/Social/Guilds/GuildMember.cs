namespace Cuvara.Netcode.Social
{
    /// <summary>One member of a guild. Immutable.</summary>
    public sealed class GuildMember
    {
        /// <summary>Creates a guild member view.</summary>
        public GuildMember(string userId, string username, GuildRole role, bool online)
        {
            UserId = userId;
            Username = username;
            Role = role;
            Online = online;
        }

        /// <summary>The member's user id.</summary>
        public string UserId { get; }

        /// <summary>The member's display name; empty when the server could not resolve it.</summary>
        public string Username { get; }

        /// <summary>The member's rank.</summary>
        public GuildRole Role { get; }

        /// <summary>
        /// Whether the member is online. The server does not send presence with the member list,
        /// so an adapter sets this from what it knows and defaults to false.
        /// </summary>
        public bool Online { get; }
    }
}
