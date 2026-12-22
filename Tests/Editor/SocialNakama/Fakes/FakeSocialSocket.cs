using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social.Nakama.Tests.Editor
{
    /// <summary>
    /// Scriptable <see cref="ISocialSocket"/>. Every call is recorded in <see cref="Calls"/>
    /// (for example "Join:zone.cuvara.map_01", "Write:ch1", "AddMatchmaker", "Remove:t1",
    /// "Follow:2", "Leave:ch1", "Connect", "Close"). Each call runs its handler when set and
    /// otherwise a default; a handler may throw <see cref="SocialTransportException"/>. The
    /// Raise* methods deliver server pushes synchronously on the calling thread.
    /// </summary>
    public sealed class FakeSocialSocket : ISocialSocket
    {
        private int _nextId;

        public readonly List<string> Calls = new List<string>();
        public readonly List<(string ChannelId, string ContentJson)> Writes = new List<(string, string)>();
        public readonly List<SocialMatchmakerRequest> MatchmakerRequests = new List<SocialMatchmakerRequest>();

        public Func<CancellationToken, UniTask> OnConnect;
        public Func<string, SocialChannelType, SocialChannel> OnJoin;
        public Func<string, string, SocialMessageAck> OnWrite;
        public Func<SocialMatchmakerRequest, string> OnAddMatchmaker;
        public Action<string> OnRemoveMatchmaker;
        public Func<IReadOnlyList<string>, IReadOnlyList<string>> OnFollow;

        public bool IsConnected { get; set; }

        public event Action Connected;
        public event Action Closed;
        public event Action<Exception> ErrorReceived;
        public event Action<SocialChannelMessage> ChannelMessageReceived;
        public event Action<SocialNotification> NotificationReceived;
        public event Action<SocialMatchmakerMatched> MatchmakerMatched;
        public event Action<SocialStatusPresence> StatusPresenceReceived;

        public int CountCalls(string prefix)
        {
            int n = 0;
            foreach (string call in Calls)
            {
                if (call.StartsWith(prefix, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        public async UniTask ConnectAsync(CancellationToken cancellationToken)
        {
            Calls.Add("Connect");
            cancellationToken.ThrowIfCancellationRequested();
            if (OnConnect != null) await OnConnect(cancellationToken);
            IsConnected = true;
            Connected?.Invoke();
        }

        public UniTask CloseAsync()
        {
            Calls.Add("Close");
            bool was = IsConnected;
            IsConnected = false;
            if (was) Closed?.Invoke();
            return UniTask.CompletedTask;
        }

        public UniTask<SocialChannel> JoinChatAsync(string target, SocialChannelType type, bool persistence, bool hidden, CancellationToken cancellationToken)
        {
            Calls.Add("Join:" + target);
            cancellationToken.ThrowIfCancellationRequested();
            RequireConnected();
            SocialChannel channel = OnJoin != null
                ? OnJoin(target, type)
                : new SocialChannel("ch-" + target, type == SocialChannelType.Group ? string.Empty : target, type == SocialChannelType.Group ? target : string.Empty);
            return UniTask.FromResult(channel);
        }

        public UniTask LeaveChatAsync(string channelId, CancellationToken cancellationToken)
        {
            Calls.Add("Leave:" + channelId);
            RequireConnected();
            return UniTask.CompletedTask;
        }

        public UniTask<SocialMessageAck> WriteChatMessageAsync(string channelId, string contentJson, CancellationToken cancellationToken)
        {
            Calls.Add("Write:" + channelId);
            cancellationToken.ThrowIfCancellationRequested();
            RequireConnected();
            Writes.Add((channelId, contentJson));
            SocialMessageAck ack = OnWrite != null
                ? OnWrite(channelId, contentJson)
                : new SocialMessageAck(channelId, "msg-" + (++_nextId), "me", new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc));
            return UniTask.FromResult(ack);
        }

        public UniTask<string> AddMatchmakerAsync(SocialMatchmakerRequest request, CancellationToken cancellationToken)
        {
            Calls.Add("AddMatchmaker");
            cancellationToken.ThrowIfCancellationRequested();
            RequireConnected();
            MatchmakerRequests.Add(request);
            return UniTask.FromResult(OnAddMatchmaker != null ? OnAddMatchmaker(request) : "ticket-" + (++_nextId));
        }

        public UniTask RemoveMatchmakerAsync(string ticket, CancellationToken cancellationToken)
        {
            Calls.Add("Remove:" + ticket);
            RequireConnected();
            OnRemoveMatchmaker?.Invoke(ticket);
            return UniTask.CompletedTask;
        }

        public UniTask<IReadOnlyList<string>> FollowUsersAsync(IReadOnlyList<string> userIds, CancellationToken cancellationToken)
        {
            Calls.Add("Follow:" + userIds.Count);
            RequireConnected();
            return UniTask.FromResult(OnFollow != null ? OnFollow(userIds) : (IReadOnlyList<string>)Array.Empty<string>());
        }

        public UniTask UnfollowUsersAsync(IReadOnlyList<string> userIds, CancellationToken cancellationToken)
        {
            Calls.Add("Unfollow:" + userIds.Count);
            RequireConnected();
            return UniTask.CompletedTask;
        }

        /// <summary>Simulates a dropped link: marks the socket closed and raises <see cref="Closed"/>.</summary>
        public void Drop()
        {
            IsConnected = false;
            Closed?.Invoke();
        }

        public void RaiseError(Exception error) => ErrorReceived?.Invoke(error);
        public void RaiseMessage(SocialChannelMessage message) => ChannelMessageReceived?.Invoke(message);
        public void RaiseNotification(SocialNotification notification) => NotificationReceived?.Invoke(notification);
        public void RaiseMatched(SocialMatchmakerMatched matched) => MatchmakerMatched?.Invoke(matched);
        public void RaiseStatus(SocialStatusPresence presence) => StatusPresenceReceived?.Invoke(presence);

        /// <summary>Builds a notification with the given code and JSON content.</summary>
        public static SocialNotification Notification(int code, string contentJson, string senderId = "") =>
            new SocialNotification("n-" + code, code, string.Empty, contentJson, senderId, new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc));

        private void RequireConnected()
        {
            if (!IsConnected) throw new SocialTransportException(SocialTransportException.NotConnectedCode, "socket not connected");
        }
    }
}
