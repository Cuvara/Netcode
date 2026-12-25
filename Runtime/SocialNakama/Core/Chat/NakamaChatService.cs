using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Json;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// Chat over the social socket and checked history API (ADR-37 decisions 1, 2 and 6).
    /// Join a channel before sending or reading history. Concurrent membership operations
    /// are serialized; socket callbacks and channel snapshots are safe on any thread.
    /// The most recent 1024 received message ids are retained to suppress duplicate events.
    /// </summary>
    public sealed class NakamaChatService : IChatService, IDisposable
    {
        private const int SeenCapacity = 1024;
        private readonly ISocialSocket _socket;
        private readonly ISocialApi _api;
        private readonly SocialSessionInfo _session;
        private readonly ChatSendGuard _guard;
        private readonly bool _autoJoinWhispers;
        private readonly int _rejoinAttempts;
        private readonly TimeSpan _rejoinRetryDelay;
        private readonly Func<TimeSpan, CancellationToken, UniTask> _delay;
        private readonly object _gate = new object();
        private readonly SemaphoreSlim _membership = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly CancellationToken _lifetimeToken;
        private readonly Dictionary<ChatChannelId, ChannelState> _joined = new Dictionary<ChatChannelId, ChannelState>();
        private readonly Dictionary<string, ChatChannelId> _byId = new Dictionary<string, ChatChannelId>(StringComparer.Ordinal);
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<string> _seenOrder = new Queue<string>();
        private bool _hasConnected;
        private bool _disposed;
        private long _generation;

        /// <summary>Creates a service and subscribes to socket events. It does not open or own the socket.</summary>
        /// <param name="socket">Social realtime transport.</param>
        /// <param name="api">Social HTTP transport for checked history.</param>
        /// <param name="session">Local user and game.</param>
        /// <param name="guard">Send checks, or the default guard when null.</param>
        /// <param name="options">Options, or defaults when null. Values are copied.</param>
        /// <param name="delay">Injectable rejoin retry delay; defaults to a realtime UniTask delay with immediate cancellation.</param>
        public NakamaChatService(ISocialSocket socket, ISocialApi api, SocialSessionInfo session,
            ChatSendGuard guard = null, NakamaChatOptions options = null,
            Func<TimeSpan, CancellationToken, UniTask> delay = null)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _guard = guard ?? new ChatSendGuard();
            _autoJoinWhispers = options?.AutoJoinWhispers ?? true;
            _rejoinAttempts = options?.RejoinAttempts ?? new NakamaChatOptions().RejoinAttempts;
            _rejoinRetryDelay = options?.RejoinRetryDelay ?? new NakamaChatOptions().RejoinRetryDelay;
            _delay = delay ?? DefaultDelay;
            _lifetimeToken = _lifetime.Token;
            _hasConnected = socket.IsConnected;
            _socket.Connected += OnConnected;
            _socket.Closed += OnClosed;
            _socket.ChannelMessageReceived += OnMessage;
            _socket.NotificationReceived += OnNotification;
        }

        /// <summary>A snapshot of joined channels, including channels awaiting a reconnect rejoin.</summary>
        public IReadOnlyCollection<ChatChannelId> JoinedChannels
        {
            get { lock (_gate) return new List<ChatChannelId>(_joined.Keys).AsReadOnly(); }
        }

        /// <summary>Raised on the Unity main thread with stored, server-filtered text.</summary>
        public event Action<ChatMessage> MessageReceived;

        /// <summary>
        /// Raised on the Unity main thread after a leave, a refused reconnect rejoin, or a reconnect rejoin
        /// that still fails after <see cref="NakamaChatOptions.RejoinAttempts"/> attempts. The channel is no
        /// longer joined; join it again to resume.
        /// </summary>
        public event Action<ChatChannelId> ChannelLeft;

        /// <summary>Joins persistently with visible presence. An already joined channel is a no-op.</summary>
        public async UniTask JoinAsync(ChatChannelId channel, CancellationToken cancellationToken = default)
        {
            ValidateChannel(channel);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken))
            {
                await _membership.WaitAsync(linked.Token);
                try
                {
                    long generation;
                    lock (_gate)
                    {
                        ThrowIfDisposed();
                        if (_joined.ContainsKey(channel)) return;
                        generation = _generation;
                    }
                    SocialChannel joined = await JoinTransportAsync(channel, linked.Token);
                    lock (_gate)
                    {
                        ThrowIfDisposed();
                        RequireGeneration(generation);
                        RecordChannel(new ChannelState(channel), joined);
                    }
                }
                finally { _membership.Release(); }
            }
        }

        /// <summary>Leaves a joined channel and raises <see cref="ChannelLeft"/>. An unjoined channel is a no-op.</summary>
        public async UniTask LeaveAsync(ChatChannelId channel, CancellationToken cancellationToken = default)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken))
            {
                await _membership.WaitAsync(linked.Token);
                bool left = false;
                try
                {
                    ChannelState state;
                    string id;
                    lock (_gate)
                    {
                        ThrowIfDisposed();
                        if (!_joined.TryGetValue(channel, out state)) return;
                        id = state.Id;
                    }
                    if (id != null)
                    {
                        try { await _socket.LeaveChatAsync(id, linked.Token); }
                        catch (SocialTransportException error) { throw SocialErrors.ToSocialException(error); }
                    }
                    lock (_gate)
                    {
                        if (!_disposed) left = RemoveChannel(state);
                    }
                }
                finally { _membership.Release(); }
                if (left) SocialMainThread.Raise(ChannelLeft, channel);
            }
        }

        /// <summary>
        /// Runs the send guard first, then sends only to an already joined channel.
        /// An unjoined channel throws InvalidArgument; a pending rejoin throws NotConnected.
        /// The acknowledgement has no content: the returned message contains the submitted
        /// text. The server may mask it; <see cref="MessageReceived"/> carries the stored text.
        /// </summary>
        public async UniTask<ChatMessage> SendAsync(ChatChannelId channel, string text, CancellationToken cancellationToken = default)
        {
            ChatSendCheck check;
            lock (_gate) check = _guard.Check(text);
            if (check.Status != ChatSendStatus.Ok) throw ChatSendGuard.ToException(check.Status);
            string id = RequireChannelId(channel);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken))
            {
                string json = new JsonBuilder().BeginObject().String("text", check.Text).EndObject().ToString();
                SocialMessageAck ack;
                try { ack = await _socket.WriteChatMessageAsync(id, json, linked.Token); }
                catch (SocialTransportException error) { throw SocialErrors.ToSocialException(error); }
                return new ChatMessage(ack.MessageId, channel, _session.UserId, ack.Username, check.Text, ack.CreateTimeUtc);
            }
        }

        /// <summary>Reads an already joined channel, newest first, with the limit clamped to 1 through 100. History reads do not consume event deduplication ids.</summary>
        public async UniTask<IReadOnlyList<ChatMessage>> GetHistoryAsync(ChatChannelId channel, int limit, CancellationToken cancellationToken = default)
        {
            string id = RequireChannelId(channel);
            limit = Math.Max(1, Math.Min(100, limit));
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken))
            {
                SocialMessagePage page;
                try { page = await _api.ListChannelMessagesAsync(id, limit, false, string.Empty, linked.Token); }
                catch (SocialTransportException error) { throw SocialErrors.ToSocialException(error); }
                var messages = new List<ChatMessage>();
                foreach (SocialChannelMessage item in page.Messages)
                {
                    if (item == null || !string.Equals(item.ChannelId, id, StringComparison.Ordinal)) continue;
                    if (TryMap(item, out ChatMessage message) && message.Channel == channel) messages.Add(message);
                }
                messages.Sort((left, right) => right.CreatedAtUtc.CompareTo(left.CreatedAtUtc));
                if (messages.Count > limit) messages.RemoveRange(limit, messages.Count - limit);
                return messages.AsReadOnly();
            }
        }

        /// <summary>Unsubscribes callbacks, cancels pending operations and clears local state. Does not close the shared socket.</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _generation++;
                _joined.Clear();
                _byId.Clear();
                _seen.Clear();
                _seenOrder.Clear();
            }
            _socket.Connected -= OnConnected;
            _socket.Closed -= OnClosed;
            _socket.ChannelMessageReceived -= OnMessage;
            _socket.NotificationReceived -= OnNotification;
            _lifetime.Cancel();
            _lifetime.Dispose();
        }

        private async UniTask<SocialChannel> JoinTransportAsync(ChatChannelId channel, CancellationToken token)
        {
            try
            {
                SocialChannel joined = await _socket.JoinChatAsync(channel.Target,
                    channel.Kind == ChatChannelKind.Guild ? SocialChannelType.Group : SocialChannelType.Room,
                    true, false, token);
                if (joined == null || string.IsNullOrEmpty(joined.ChannelId))
                    throw new SocialException(SocialErrorCode.Unknown, "Chat join returned no channel id.");
                return joined;
            }
            catch (SocialTransportException error) { throw SocialErrors.ToSocialException(error); }
        }

        private void OnClosed()
        {
            lock (_gate)
            {
                if (_disposed) return;
                InvalidateChannelIds();
            }
        }

        private void OnConnected()
        {
            long generation;
            lock (_gate)
            {
                if (_disposed) return;
                if (!_hasConnected) { _hasConnected = true; return; }
                InvalidateChannelIds();
                generation = _generation;
            }
            RejoinAsync(generation).Forget();
        }

        // Runs after a reconnect. Refused channels leave at once. Channels that fail for another reason
        // (Unknown, Timeout, NotConnected) are retried with a doubling delay, up to _rejoinAttempts
        // attempts, and then leave too, so no channel stays pending with a null id. The wait between
        // rounds holds no lock, so Leave and Join stay responsive. No exception escapes: this runs
        // as a forgotten task.
        private async UniTask RejoinAsync(long generation)
        {
            try
            {
                TimeSpan wait = _rejoinRetryDelay;
                for (int attempt = 1; ; attempt++)
                {
                    bool pending = await RejoinRoundAsync(generation, attempt >= _rejoinAttempts);
                    if (!pending) return;
                    await _delay(wait, _lifetimeToken);
                    lock (_gate) { if (_disposed || generation != _generation) return; }
                    wait = wait.Ticks > TimeSpan.MaxValue.Ticks / 2 ? wait : TimeSpan.FromTicks(wait.Ticks * 2);
                }
            }
            catch (Exception)
            {
                // Cancellation, disposal or an unexpected transport error. Channels still pending keep
                // their join intent and rejoin on the next reconnect.
            }
        }

        // Tries every channel that still has no id. Returns true when some channels failed for a
        // non-refusal reason and may be retried; false when done, superseded or disposed.
        private async UniTask<bool> RejoinRoundAsync(long generation, bool last)
        {
            var left = new List<ChatChannelId>();
            bool retry = false;
            await _membership.WaitAsync(_lifetimeToken);
            try
            {
                List<ChannelState> channels;
                lock (_gate)
                {
                    if (_disposed || generation != _generation) return false;
                    channels = new List<ChannelState>();
                    foreach (ChannelState state in _joined.Values)
                        if (state.Id == null) channels.Add(state);
                }
                foreach (ChannelState state in channels)
                {
                    lock (_gate) { if (_disposed || generation != _generation) return false; }
                    try
                    {
                        SocialChannel joined = await JoinTransportAsync(state.Channel, _lifetimeToken);
                        lock (_gate)
                        {
                            if (_disposed || generation != _generation) return false;
                            if (_joined.TryGetValue(state.Channel, out ChannelState current) && ReferenceEquals(current, state))
                                RecordChannel(state, joined);
                        }
                    }
                    catch (Exception error) when (!(error is OperationCanceledException))
                    {
                        SocialErrorCode code = error is SocialException social ? social.Code : SocialErrorCode.Unknown;
                        lock (_gate)
                        {
                            if (_disposed || generation != _generation) return false;
                            if (IsJoinRefusal(code) || last)
                            {
                                if (RemoveChannel(state)) left.Add(state.Channel);
                            }
                            else retry = true;
                        }
                    }
                }
                return retry;
            }
            finally
            {
                _membership.Release();
                foreach (ChatChannelId channel in left) SocialMainThread.Raise(ChannelLeft, channel);
            }
        }

        private void OnMessage(SocialChannelMessage incoming)
        {
            if (TryMap(incoming, out ChatMessage message)) RaiseMessage(message, incoming.ChannelId);
        }

        private void OnNotification(SocialNotification notification)
        {
            if (!_autoJoinWhispers || notification == null || notification.Code != SocialNotificationCodes.Whisper) return;
            if (!SocialNotifications.TryReadForGame(notification, _session.Game, out JsonValue content)) return;
            if (content.GetString("kind") != "whisper") return;
            string from = content.GetString("from");
            if (string.IsNullOrWhiteSpace(from)) return;
            lock (_gate) { if (_disposed) return; }
            ReadWhisperAsync(ChatChannelId.Whisper(from)).Forget();
        }

        private async UniTask ReadWhisperAsync(ChatChannelId channel)
        {
            try
            {
                await JoinAsync(channel, _lifetimeToken);
                IReadOnlyList<ChatMessage> history = await GetHistoryAsync(channel, 1, _lifetimeToken);
                foreach (ChatMessage message in history) RaiseMessage(message);
            }
            catch (Exception)
            {
                // Best effort and forgotten: a failed join or history read (muted, offline, disposed)
                // is dropped; the message still arrives through the channel once it is joined.
            }
        }

        private static UniTask DefaultDelay(TimeSpan delay, CancellationToken cancellationToken)
        {
#if UNITY_5_3_OR_NEWER
            return UniTask.Delay(delay, DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken, cancelImmediately: true);
#else
            // UniTask's standalone .NET build omits its Unity player-loop helpers.
            return System.Threading.Tasks.Task.Delay(delay, cancellationToken).AsUniTask();
#endif
        }

        private bool TryMap(SocialChannelMessage incoming, out ChatMessage message)
        {
            message = null;
            if (incoming == null) return false;
            ChatChannelId channel;
            lock (_gate)
            {
                if (_disposed || !_byId.TryGetValue(incoming.ChannelId, out channel)) return false;
            }
            JsonValue content;
            try { content = JsonParser.Parse(incoming.ContentJson); }
            catch (JsonParseException) { return false; }
            if (content.Kind != JsonKind.Object || !content.TryGetMember("text", out JsonValue text) || text.Kind != JsonKind.String) return false;
            if (content.TryGetMember("game", out JsonValue game) &&
                (game.Kind != JsonKind.String || !string.Equals(game.AsString(), _session.Game, StringComparison.Ordinal))) return false;
            message = new ChatMessage(incoming.MessageId, channel, incoming.SenderId, incoming.Username, text.AsString(), incoming.CreateTimeUtc);
            return true;
        }

        private void RaiseMessage(ChatMessage message, string channelId = null)
        {
            lock (_gate)
            {
                if (_disposed || !_joined.TryGetValue(message.Channel, out ChannelState state) || state.Id == null) return;
                if (channelId != null && !string.Equals(state.Id, channelId, StringComparison.Ordinal)) return;
                if (!string.IsNullOrEmpty(message.MessageId))
                {
                    if (!_seen.Add(message.MessageId)) return;
                    _seenOrder.Enqueue(message.MessageId);
                    if (_seenOrder.Count > SeenCapacity) _seen.Remove(_seenOrder.Dequeue());
                }
            }
            SocialMainThread.Raise(MessageReceived, message);
        }

        private string RequireChannelId(ChatChannelId channel)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                if (!_joined.TryGetValue(channel, out ChannelState state))
                    throw new SocialException(SocialErrorCode.InvalidArgument, "Join the chat channel before using it.");
                if (state.Id == null) throw new SocialException(SocialErrorCode.NotConnected, "Chat channel is awaiting reconnect.");
                return state.Id;
            }
        }

        private void RecordChannel(ChannelState state, SocialChannel joined)
        {
            if (state.Id != null) _byId.Remove(state.Id);
            state.Id = joined.ChannelId;
            _joined[state.Channel] = state;
            _byId[state.Id] = state.Channel;
        }

        private bool RemoveChannel(ChannelState state)
        {
            if (state.Id != null) _byId.Remove(state.Id);
            return _joined.Remove(state.Channel);
        }

        private void InvalidateChannelIds()
        {
            _generation++;
            _byId.Clear();
            foreach (ChannelState state in _joined.Values) state.Id = null;
        }

        private void RequireGeneration(long generation)
        {
            if (generation != _generation) throw new SocialException(SocialErrorCode.NotConnected, "Chat connection changed during the operation.");
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NakamaChatService));
        }

        private static void ValidateChannel(ChatChannelId channel)
        {
            if (string.IsNullOrWhiteSpace(channel.Target) || channel.Kind < ChatChannelKind.Zone || channel.Kind > ChatChannelKind.Whisper)
                throw new SocialException(SocialErrorCode.InvalidArgument, "Chat channel is invalid.");
        }

        private static bool IsJoinRefusal(SocialErrorCode code) => code == SocialErrorCode.InvalidArgument ||
            code == SocialErrorCode.Refused || code == SocialErrorCode.Muted || code == SocialErrorCode.Banned || code == SocialErrorCode.NotFound;

        private sealed class ChannelState
        {
            /// <summary>The client join target and channel kind.</summary>
            public readonly ChatChannelId Channel;
            /// <summary>The server id, or null while awaiting reconnect.</summary>
            public string Id;
            /// <summary>Creates pending membership state.</summary>
            public ChannelState(ChatChannelId channel) => Channel = channel;
        }
    }
}
