namespace Cuvara.Netcode.Social
{
    /// <summary>A guild of the session game. Immutable.</summary>
    public sealed class Guild
    {
        /// <summary>Creates a guild view.</summary>
        public Guild(string guildId, string displayName, string description, int memberCount, int maxMembers)
        {
            GuildId = guildId;
            DisplayName = displayName;
            Description = description;
            MemberCount = memberCount;
            MaxMembers = maxMembers;
        }

        /// <summary>
        /// The Nakama group id. It is also the target of the guild chat channel
        /// (<c>ChatChannelId</c> of kind guild).
        /// </summary>
        public string GuildId { get; }

        /// <summary>The name as the leader typed it.</summary>
        public string DisplayName { get; }

        /// <summary>The description; empty when none is set.</summary>
        public string Description { get; }

        /// <summary>The current number of members.</summary>
        public int MemberCount { get; }

        /// <summary>The member cap.</summary>
        public int MaxMembers { get; }
    }
}
