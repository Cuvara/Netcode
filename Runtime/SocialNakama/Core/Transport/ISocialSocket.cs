using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// The part of Nakama's realtime socket the social services use (ADR-37 decision 1: chat,
    /// notifications, the matchmaker and status only). The Nakama Unity SDK binding
    /// (assembly Cuvara.Netcode.Social.Nakama, compiled only with the SDK) implements it on
    /// <c>Nakama.ISocket</c>; tests implement it with a fake. Every member that talks to the
    /// server throws <see cref="SocialTransportException"/> when the server refuses or the
    /// socket fails, and <see cref="OperationCanceledException"/> on cancellation.
    /// Events may be raised on any thread; the services move them to the main thread.
    /// </summary>
    public interface ISocialSocket
    {
        /// <summary>Whether the socket is connected now.</summary>
        bool IsConnected { get; }

        /// <summary>Raised after every successful connect, the first and each reconnect.</summary>
        event Action Connected;

        /// <summary>Raised when the socket closes, by <see cref="CloseAsync"/> or because the link dropped.</summary>
        event Action Closed;

        /// <summary>Raised when the socket reports an error that is not the reply to a call.</summary>
        event Action<Exception> ErrorReceived;

        /// <summary>Raised for each chat message in a joined channel.</summary>
        event Action<SocialChannelMessage> ChannelMessageReceived;

        /// <summary>Raised for each in-app notification (non-persistent pushes of the plugin).</summary>
        event Action<SocialNotification> NotificationReceived;

        /// <summary>Raised for Nakama's own matchmaker-matched message. ADR-37: the client ignores its id and token; the match id arrives as a notification.</summary>
        event Action<SocialMatchmakerMatched> MatchmakerMatched;

        /// <summary>Raised when a followed user goes online or offline.</summary>
        event Action<SocialStatusPresence> StatusPresenceReceived;

        /// <summary>Opens the socket with the current session. Refreshes an expired session first where the binding can.</summary>
        UniTask ConnectAsync(CancellationToken cancellationToken);

        /// <summary>Closes the socket. Raises <see cref="Closed"/>.</summary>
        UniTask CloseAsync();

        /// <summary>
        /// Joins a chat channel. <paramref name="target"/> is the room name or group id the client
        /// asks for; the server may rewrite it (a whisper target becomes a <c>w.</c> room), so the
        /// returned <see cref="SocialChannel"/> is what the server joined.
        /// </summary>
        UniTask<SocialChannel> JoinChatAsync(string target, SocialChannelType type, bool persistence, bool hidden, CancellationToken cancellationToken);

        /// <summary>Leaves a joined channel by its channel id.</summary>
        UniTask LeaveChatAsync(string channelId, CancellationToken cancellationToken);

        /// <summary>Writes a message (<paramref name="contentJson"/> is the JSON object <c>{"text": "..."}</c>).</summary>
        UniTask<SocialMessageAck> WriteChatMessageAsync(string channelId, string contentJson, CancellationToken cancellationToken);

        /// <summary>Adds a matchmaker ticket and returns its ticket id. The server overwrites everything except the <c>content</c> string property.</summary>
        UniTask<string> AddMatchmakerAsync(SocialMatchmakerRequest request, CancellationToken cancellationToken);

        /// <summary>Removes a matchmaker ticket.</summary>
        UniTask RemoveMatchmakerAsync(string ticket, CancellationToken cancellationToken);

        /// <summary>Follows users' online status and returns the ids of those online now. The server keeps only friend edges.</summary>
        UniTask<IReadOnlyList<string>> FollowUsersAsync(IReadOnlyList<string> userIds, CancellationToken cancellationToken);

        /// <summary>Stops following users' online status.</summary>
        UniTask UnfollowUsersAsync(IReadOnlyList<string> userIds, CancellationToken cancellationToken);
    }

    /// <summary>
    /// The HTTP side of Nakama the social services use: client RPCs (friends, guild,
    /// <c>report_player</c>) and the checked chat history call. Throws
    /// <see cref="SocialTransportException"/> on a refusal or failure and
    /// <see cref="OperationCanceledException"/> on cancellation.
    /// </summary>
    public interface ISocialApi
    {
        /// <summary>Calls a client-session RPC with a JSON payload and returns the JSON response (empty when the RPC returns none).</summary>
        UniTask<string> RpcAsync(string rpcId, string payloadJson, CancellationToken cancellationToken);

        /// <summary>Lists messages of a channel. <paramref name="forward"/> false lists newest first.</summary>
        UniTask<SocialMessagePage> ListChannelMessagesAsync(string channelId, int limit, bool forward, string cursor, CancellationToken cancellationToken);
    }
}
