using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// Guilds of the session game, one per player. Mirrors the guild RPCs of the server:
    /// create, invite, accept, leave, kick, promote, demote, list and get. There is no direct
    /// join: a player enters a guild by accepting an invite. Every async member throws
    /// <see cref="SocialException"/> on failure (a refused role check is
    /// <see cref="SocialErrorCode.Refused"/>, an unknown guild or user is
    /// <see cref="SocialErrorCode.NotFound"/>) and <see cref="OperationCanceledException"/> on
    /// cancellation. Every event is raised on the Unity main thread.
    /// </summary>
    public interface IGuildService
    {
        /// <summary>
        /// The guild of the local player as last seen, or null when the player is in none.
        /// Updated before <see cref="MyGuildChanged"/> is raised. Read on the Unity main thread.
        /// </summary>
        Guild MyGuild { get; }

        /// <summary>
        /// Raised when the local player joins, leaves or is removed from a guild, or when the
        /// guild's data changes. The argument is the new guild, or null when the player is in
        /// none. Raised on the Unity main thread.
        /// </summary>
        event Action<Guild> MyGuildChanged;

        /// <summary>Creates a guild. The caller becomes its leader.</summary>
        UniTask<Guild> CreateAsync(string name, string description, CancellationToken cancellationToken = default);

        /// <summary>Invites a user into the caller's guild (leader or officer).</summary>
        UniTask InviteAsync(string userId, CancellationToken cancellationToken = default);

        /// <summary>Accepts the invite the caller holds for a guild.</summary>
        UniTask<Guild> AcceptInviteAsync(string guildId, CancellationToken cancellationToken = default);

        /// <summary>Leaves the caller's guild.</summary>
        UniTask LeaveAsync(CancellationToken cancellationToken = default);

        /// <summary>Removes a member from the caller's guild.</summary>
        UniTask KickAsync(string userId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Promotes a member one step: member to officer; officer to leader, which transfers
        /// the leadership.
        /// </summary>
        UniTask PromoteAsync(string userId, CancellationToken cancellationToken = default);

        /// <summary>Demotes an officer to member (leader only).</summary>
        UniTask DemoteAsync(string userId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Lists the guilds of the session game, optionally by name prefix. Pass an empty
        /// cursor for the first page and the previous page's cursor for the next one. A limit
        /// of 0 selects the server default.
        /// </summary>
        UniTask<GuildPage> ListAsync(string namePrefix, int limit, string cursor, CancellationToken cancellationToken = default);

        /// <summary>Gets a guild and its members.</summary>
        UniTask<GuildDetails> GetAsync(string guildId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets the caller's own guild and its members, and refreshes <see cref="MyGuild"/>.
        /// Returns null when the caller is in no guild.
        /// </summary>
        UniTask<GuildDetails> GetMyGuildAsync(CancellationToken cancellationToken = default);
    }
}
