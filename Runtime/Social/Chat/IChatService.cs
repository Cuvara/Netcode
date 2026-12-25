using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// Transport-neutral chat service (ADR-37 decision 2). Async members throw
    /// <see cref="SocialException"/> on failure and <see cref="OperationCanceledException"/>
    /// on cancellation.
    /// </summary>
    public interface IChatService
    {
        /// <summary>Channels the service is joined to now.</summary>
        IReadOnlyCollection<ChatChannelId> JoinedChannels { get; }

        /// <summary>Raised on the Unity main thread for each message received in a joined channel.</summary>
        event Action<ChatMessage> MessageReceived;

        /// <summary>Raised on the Unity main thread when a channel is left, by <see cref="LeaveAsync"/> or by the server.</summary>
        event Action<ChatChannelId> ChannelLeft;

        /// <summary>Joins a channel. The server checks the join (game scope, membership, mute, ban).</summary>
        UniTask JoinAsync(ChatChannelId channel, CancellationToken cancellationToken = default);

        /// <summary>Leaves a channel.</summary>
        UniTask LeaveAsync(ChatChannelId channel, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends a message. The implementation runs <see cref="ChatSendGuard"/> first and
        /// throws <see cref="SocialException"/> with <see cref="SocialErrorCode.RateLimited"/>
        /// or <see cref="SocialErrorCode.InvalidArgument"/> without sending when a check fails.
        /// Returns the message as the server stored it.
        /// </summary>
        UniTask<ChatMessage> SendAsync(ChatChannelId channel, string text, CancellationToken cancellationToken = default);

        /// <summary>Reads up to <paramref name="limit"/> recent messages of a channel, newest first.</summary>
        UniTask<IReadOnlyList<ChatMessage>> GetHistoryAsync(ChatChannelId channel, int limit, CancellationToken cancellationToken = default);
    }
}
