using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Json;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// Adapts the per-game friend RPCs. Notifications refresh durable state with friend_list.
    /// Mutations preserve cached usernames and use local UTC time for a changed state until
    /// the next list returns the authoritative Unix-seconds timestamp.
    /// </summary>
    public sealed class NakamaFriendsService : IFriendsService, IDisposable
    {
        private readonly ISocialSocket _socket;
        private readonly ISocialApi _api;
        private readonly SocialSessionInfo _session;
        private readonly object _gate = new object();
        private readonly Dictionary<string, Friend> _friends = new Dictionary<string, Friend>(StringComparer.Ordinal);
        private readonly HashSet<string> _followed = new HashSet<string>(StringComparer.Ordinal);
        private bool _disposed;

        /// <summary>Creates a friends client for the supplied socket and session.</summary>
        public NakamaFriendsService(ISocialSocket socket, ISocialApi api, SocialSessionInfo session)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _socket.Connected += OnConnected;
            _socket.Closed += OnClosed;
            _socket.StatusPresenceReceived += OnPresence;
            _socket.NotificationReceived += OnNotification;
        }

        /// <inheritdoc />
        public event Action<Friend> FriendChanged;
        /// <inheritdoc />
        public event Action<string, bool> PresenceChanged;

        /// <summary>
        /// Reads all edge states, with a maximum of twenty pages. Exceeding the bound
        /// throws Unknown instead of returning a truncated list. Follows friend edges
        /// when connected; otherwise presence is resolved on the next connection.
        /// </summary>
        public async UniTask<IReadOnlyList<Friend>> ListAsync(CancellationToken cancellationToken = default)
        {
            var all = new Dictionary<string, Friend>(StringComparer.Ordinal);
            var cursor = string.Empty;
            for (var page = 0; page < 20; page++)
            {
                var payload = new JsonBuilder().BeginObject();
                if (!string.IsNullOrEmpty(cursor)) payload.String("cursor", cursor);
                var root = await Call("friend_list", payload.EndObject().ToString(), cancellationToken);
                if (!root.TryGetMember("friends", out var array) || array.Kind != JsonKind.Array)
                    throw Unknown("Malformed friend list.");
                foreach (var item in array.Items)
                {
                    var friend = ParseFriend(item);
                    all[friend.UserId] = friend;
                }
                cursor = root.GetString("cursor");
                if (string.IsNullOrEmpty(cursor)) break;
                if (page == 19) throw Unknown("Friend list exceeded twenty pages.");
            }
            lock (_gate)
            {
                ThrowIfDisposed();
                _friends.Clear();
                foreach (var pair in all) _friends[pair.Key] = pair.Value;
            }
            await FollowFriends(cancellationToken);
            lock (_gate) return new List<Friend>(_friends.Values);
        }

        /// <inheritdoc />
        public UniTask AddAsync(string userId, CancellationToken cancellationToken = default) => Mutate("friend_add", userId, cancellationToken);
        /// <inheritdoc />
        public UniTask AcceptAsync(string userId, CancellationToken cancellationToken = default) => Mutate("friend_accept", userId, cancellationToken);
        /// <summary>
        /// Removes an edge and reports its cached previous state. When the edge has never
        /// been read, reads the list first to avoid inventing its previous relationship.
        /// </summary>
        public async UniTask RemoveAsync(string userId, CancellationToken cancellationToken = default)
        {
            bool known;
            lock (_gate) known = userId != null && _friends.ContainsKey(userId);
            if (!known) await ListAsync(cancellationToken);
            await Mutate("friend_remove", userId, cancellationToken);
        }
        /// <inheritdoc />
        public UniTask BlockAsync(string userId, CancellationToken cancellationToken = default) => Mutate("friend_block", userId, cancellationToken);

        private async UniTask Mutate(string rpc, string userId, CancellationToken token)
        {
            var payload = new JsonBuilder().BeginObject().String("user_id", userId).EndObject().ToString();
            var root = await Call(rpc, payload, token);
            var id = root.GetString("user_id");
            if (string.IsNullOrEmpty(id) || !string.Equals(id, userId, StringComparison.Ordinal) ||
                !root.TryGetMember("state", out var wire) || wire.Kind != JsonKind.String)
                throw Unknown("Malformed friend mutation response.");
            var stateText = wire.AsString();
            Friend changed;
            lock (_gate)
            {
                if (_disposed) return;
                _friends.TryGetValue(id, out var previous);
                if (stateText.Length == 0)
                {
                    if (rpc != "friend_remove") throw Unknown("Unexpected empty friend state.");
                    _friends.Remove(id);
                    changed = previous;
                }
                else
                {
                    if (!FriendStates.TryParse(stateText, out var state)) throw Unknown("Malformed friend state.");
                    changed = new Friend(id, previous?.Username ?? string.Empty, state,
                        previous != null && previous.State == state ? previous.SinceUtc : DateTime.UtcNow,
                        state == FriendState.Friend && previous != null && previous.Online);
                    _friends[id] = changed;
                }
            }
            if (changed != null) SocialMainThread.Raise(FriendChanged, changed);
            await FollowFriends(token);
        }

        private async UniTask FollowFriends(CancellationToken token)
        {
            var ids = new List<string>();
            var removed = new List<string>();
            lock (_gate)
            {
                if (_disposed) return;
                foreach (var friend in _friends.Values)
                    if (friend.State == FriendState.Friend) ids.Add(friend.UserId);
                foreach (var id in _followed) if (!ids.Contains(id)) removed.Add(id);
            }
            if (!_socket.IsConnected) return;
            IReadOnlyList<string> online;
            try
            {
                if (removed.Count != 0) await _socket.UnfollowUsersAsync(removed, token);
                online = ids.Count == 0 ? Array.Empty<string>() : await _socket.FollowUsersAsync(ids, token);
            }
            catch (SocialTransportException e) { throw SocialErrors.ToSocialException(e); }
            lock (_gate)
            {
                _followed.Clear();
                foreach (var id in ids) _followed.Add(id);
            }
            var set = new HashSet<string>(online ?? Array.Empty<string>(), StringComparer.Ordinal);
            foreach (var id in ids) UpdateOnline(id, set.Contains(id));
        }

        private void OnConnected() => FollowAfterConnectAsync().Forget();

        // Forgotten task: a failed follow is dropped and presence stays offline until the next
        // friends list refresh or reconnect repairs it. No exception escapes.
        private async UniTask FollowAfterConnectAsync()
        {
            try { await FollowFriends(CancellationToken.None); }
            catch (Exception) { }
        }
        private void OnClosed()
        {
            List<string> ids;
            lock (_gate)
            {
                ids = new List<string>(_friends.Keys);
                _followed.Clear();
            }
            foreach (var id in ids) UpdateOnline(id, false);
        }

        private void OnPresence(SocialStatusPresence presence)
        {
            if (presence == null) return;
            foreach (var id in presence.JoinedUserIds) UpdateOnline(id, true);
            foreach (var id in presence.LeftUserIds) UpdateOnline(id, false);
        }

        private void UpdateOnline(string id, bool online)
        {
            lock (_gate)
            {
                if (_disposed || id == null || !_friends.TryGetValue(id, out var friend) ||
                    friend.State != FriendState.Friend || friend.Online == online) return;
                _friends[id] = new Friend(friend.UserId, friend.Username, friend.State, friend.SinceUtc, online);
            }
            var handlers = PresenceChanged;
            if (handlers == null) return;
            foreach (Action<string, bool> handler in handlers.GetInvocationList())
                SocialMainThread.Raise(() => handler(id, online));
        }

        private void OnNotification(SocialNotification notification)
        {
            if (_disposed || notification == null ||
                (notification.Code != SocialNotificationCodes.FriendRequest && notification.Code != SocialNotificationCodes.FriendAccepted) ||
                !SocialNotifications.TryReadForGame(notification, _session.Game, out var content)) return;
            foreach (var value in content.GetArray("ids"))
            {
                var id = value.AsString();
                if (!string.IsNullOrEmpty(id)) RefreshEdge(id).Forget();
            }
        }

        private async UniTask RefreshEdge(string id)
        {
            // Pushes are best effort. An explicit list repairs a failed notification refresh.
            try
            {
                await ListAsync();
                Friend friend;
                lock (_gate)
                {
                    if (_disposed || !_friends.TryGetValue(id, out friend)) return;
                }
                SocialMainThread.Raise(FriendChanged, friend);
            }
            catch (Exception) { }
        }

        private static Friend ParseFriend(JsonValue value)
        {
            var id = value.GetString("user_id");
            if (string.IsNullOrEmpty(id) || !FriendStates.TryParse(value.GetString("state"), out var state) ||
                !value.TryGetMember("since", out var since) || since.Kind != JsonKind.Number)
                throw Unknown("Malformed friend response.");
            try
            {
                return new Friend(id, value.GetString("username"), state,
                    DateTimeOffset.FromUnixTimeSeconds(value.GetLong("since")).UtcDateTime, false);
            }
            catch (ArgumentOutOfRangeException e) { throw Unknown("Malformed friend timestamp.", e); }
        }

        private async UniTask<JsonValue> Call(string rpc, string payload, CancellationToken token)
        {
            lock (_gate) ThrowIfDisposed();
            token.ThrowIfCancellationRequested();
            try
            {
                var text = await _api.RpcAsync(rpc, payload, token);
                var root = JsonParser.Parse(text ?? string.Empty);
                if (root == null || root.Kind != JsonKind.Object) throw Unknown("Malformed RPC response.");
                return root;
            }
            catch (SocialTransportException e) { throw SocialErrors.ToSocialException(e); }
            catch (JsonParseException e) { throw Unknown("Malformed RPC response.", e); }
        }

        private static SocialException Unknown(string message, Exception inner = null) =>
            new SocialException(SocialErrorCode.Unknown, message, inner);

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NakamaFriendsService));
        }

        /// <summary>Unsubscribes from socket events. Does not close the shared socket.</summary>
        public void Dispose()
        {
            lock (_gate) { if (_disposed) return; _disposed = true; }
            _socket.Connected -= OnConnected;
            _socket.Closed -= OnClosed;
            _socket.StatusPresenceReceived -= OnPresence;
            _socket.NotificationReceived -= OnNotification;
        }
    }
}
