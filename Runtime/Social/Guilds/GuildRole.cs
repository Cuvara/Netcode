using System;

namespace Cuvara.Netcode.Social
{
    /// <summary>A member's rank in a guild, in descending authority.</summary>
    public enum GuildRole
    {
        /// <summary>The guild leader (wire: leader).</summary>
        Leader = 0,
        /// <summary>An officer (wire: officer).</summary>
        Officer = 1,
        /// <summary>A plain member (wire: member).</summary>
        Member = 2,
    }

    /// <summary>Maps <see cref="GuildRole"/> to and from the role strings of the guild RPCs.</summary>
    public static class GuildRoles
    {
        /// <summary>Wire string of <see cref="GuildRole.Leader"/>.</summary>
        public const string LeaderWire = "leader";
        /// <summary>Wire string of <see cref="GuildRole.Officer"/>.</summary>
        public const string OfficerWire = "officer";
        /// <summary>Wire string of <see cref="GuildRole.Member"/>.</summary>
        public const string MemberWire = "member";

        /// <summary>Returns the wire string of a role.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is not a defined role.</exception>
        public static string ToWire(GuildRole role)
        {
            switch (role)
            {
                case GuildRole.Leader: return LeaderWire;
                case GuildRole.Officer: return OfficerWire;
                case GuildRole.Member: return MemberWire;
                default: throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown guild role.");
            }
        }

        /// <summary>Parses a wire string. The match is exact and case-sensitive.</summary>
        /// <exception cref="ArgumentException">The string is null, empty or not a known role.</exception>
        public static GuildRole Parse(string wire)
        {
            if (!TryParse(wire, out var role))
            {
                throw new ArgumentException("Unknown guild role: '" + wire + "'.", nameof(wire));
            }
            return role;
        }

        /// <summary>Parses a wire string; returns false for null, empty or unknown values.</summary>
        public static bool TryParse(string wire, out GuildRole role)
        {
            switch (wire)
            {
                case LeaderWire: role = GuildRole.Leader; return true;
                case OfficerWire: role = GuildRole.Officer; return true;
                case MemberWire: role = GuildRole.Member; return true;
                default: role = default; return false;
            }
        }
    }
}
