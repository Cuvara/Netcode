using System.Collections.Generic;

namespace Cuvara.Netcode.Social
{
    /// <summary>A guild with its member list, as <c>guild_get</c> returns it. Immutable.</summary>
    public sealed class GuildDetails
    {
        /// <summary>Creates guild details.</summary>
        public GuildDetails(Guild guild, IReadOnlyList<GuildMember> members)
        {
            Guild = guild;
            Members = members;
        }

        /// <summary>The guild.</summary>
        public Guild Guild { get; }

        /// <summary>Every member of the guild.</summary>
        public IReadOnlyList<GuildMember> Members { get; }
    }

    /// <summary>One page of <c>guild_list</c>. Immutable.</summary>
    public sealed class GuildPage
    {
        /// <summary>Creates a guild page.</summary>
        public GuildPage(IReadOnlyList<Guild> guilds, string cursor)
        {
            Guilds = guilds;
            Cursor = cursor ?? string.Empty;
        }

        /// <summary>The guilds of this page.</summary>
        public IReadOnlyList<Guild> Guilds { get; }

        /// <summary>The cursor of the next page; empty on the last page.</summary>
        public string Cursor { get; }
    }
}
