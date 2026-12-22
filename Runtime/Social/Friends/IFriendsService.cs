using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// The friends list of the local player in the session game: friends, invites and blocks.
    /// Every async member throws <see cref="SocialException"/> on failure and
    /// <see cref="OperationCanceledException"/> on cancellation. Every event is raised on the
    /// Unity main thread.
    /// </summary>
    public interface IFriendsService
    {
        /// <summary>
        /// Raised when an edge changes because of the other user or the server: an invite
        /// arrives, an invite is accepted, an edge is removed. Carries the new edge; a removed
        /// edge is reported with the state it had before and is then absent from
        /// <see cref="ListAsync"/>. Raised on the Unity main thread.
        /// </summary>
        event Action<Friend> FriendChanged;

        /// <summary>
        /// Raised when a followed friend goes online or offline: user id, online flag.
        /// Raised on the Unity main thread.
        /// </summary>
        event Action<string, bool> PresenceChanged;

        /// <summary>Lists every edge of the local player (all states).</summary>
        UniTask<IReadOnlyList<Friend>> ListAsync(CancellationToken cancellationToken = default);

        /// <summary>Invites a user, or accepts that user's pending invite.</summary>
        UniTask AddAsync(string userId, CancellationToken cancellationToken = default);

        /// <summary>Accepts an invite the local player received.</summary>
        UniTask AcceptAsync(string userId, CancellationToken cancellationToken = default);

        /// <summary>Cancels or declines an invite, removes a friend, or unblocks a user.</summary>
        UniTask RemoveAsync(string userId, CancellationToken cancellationToken = default);

        /// <summary>Blocks a user.</summary>
        UniTask BlockAsync(string userId, CancellationToken cancellationToken = default);
    }
}
