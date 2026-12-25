#if CUVARA_NETCODE_NAKAMA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using NakamaSdk = global::Nakama;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>Options of <see cref="NakamaSdkSocialSocket"/>.</summary>
    public sealed class NakamaSocialSocketOptions
    {
        private int _connectTimeoutSeconds = 30;

        /// <summary>Creates the default options.</summary>
        public NakamaSocialSocketOptions() { }

        /// <summary>Whether the user appears online to followed friends. Defaults to true.</summary>
        public bool AppearOnline { get; set; } = true;

        /// <summary>Seconds the SDK waits for the socket to open. Must be positive. Defaults to 30.</summary>
        public int ConnectTimeoutSeconds
        {
            get => _connectTimeoutSeconds;
            set
            {
                if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), value, "Connect timeout must be positive.");
                _connectTimeoutSeconds = value;
            }
        }

        /// <summary>The language tag the SDK sends when the socket opens. Defaults to <c>en</c>.</summary>
        public string LangTag { get; set; } = "en";
    }

    /// <summary>
    /// <see cref="ISocialSocket"/> over <c>Nakama.ISocket</c> of the Nakama Unity SDK
    /// (ADR-37 decision 1: chat, notifications, the matchmaker and status only). A thin
    /// adapter: it converts SDK types to the transport DTOs, SDK tasks to UniTask and SDK
    /// failures to <see cref="SocialTransportException"/>; the Core services carry the logic.
    /// </summary>
    /// <remarks>
    /// The SDK has no cancellation token on socket calls. A cancelled token stops the wait and
    /// throws <see cref="OperationCanceledException"/>; the call itself still reaches the
    /// server. Events are raised on the thread that delivers them in the SDK. The adapter does
    /// not own the socket: <see cref="Dispose"/> only detaches the event handlers.
    /// </remarks>
    public sealed class NakamaSdkSocialSocket : ISocialSocket, IDisposable
    {
        private readonly NakamaSdk.ISocket _socket;
        private readonly Func<CancellationToken, UniTask<NakamaSdk.ISession>> _sessionProvider;
        private readonly bool _appearOnline;
        private readonly int _connectTimeoutSeconds;
        private readonly string _langTag;
        private int _disposed;

        /// <summary>Creates the adapter and attaches to the SDK socket's events.</summary>
        /// <param name="socket">The SDK socket. It must not be opened by anyone but <see cref="ConnectAsync"/>.</param>
        /// <param name="sessionProvider">Returns a valid session, refreshing it when it has expired. Called before every connect.</param>
        /// <param name="options">Options (copied), or the defaults when null.</param>
        /// <exception cref="ArgumentNullException"><paramref name="socket"/> or <paramref name="sessionProvider"/> is null.</exception>
        public NakamaSdkSocialSocket(
            NakamaSdk.ISocket socket,
            Func<CancellationToken, UniTask<NakamaSdk.ISession>> sessionProvider,
            NakamaSocialSocketOptions options = null)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _sessionProvider = sessionProvider ?? throw new ArgumentNullException(nameof(sessionProvider));
            var copy = options ?? new NakamaSocialSocketOptions();
            _appearOnline = copy.AppearOnline;
            _connectTimeoutSeconds = copy.ConnectTimeoutSeconds;
            _langTag = copy.LangTag ?? "en";

            _socket.Connected += OnSocketConnected;
            _socket.Closed += OnSocketClosed;
            _socket.ReceivedError += OnSocketError;
            _socket.ReceivedChannelMessage += OnSocketChannelMessage;
            _socket.ReceivedNotification += OnSocketNotification;
            _socket.ReceivedMatchmakerMatched += OnSocketMatchmakerMatched;
            _socket.ReceivedStatusPresence += OnSocketStatusPresence;
        }

        /// <inheritdoc />
        public bool IsConnected => _socket.IsConnected;

        /// <inheritdoc />
        public event Action Connected;

        /// <inheritdoc />
        public event Action Closed;

        /// <inheritdoc />
        public event Action<Exception> ErrorReceived;

        /// <inheritdoc />
        public event Action<SocialChannelMessage> ChannelMessageReceived;

        /// <inheritdoc />
        public event Action<SocialNotification> NotificationReceived;

        /// <inheritdoc />
        public event Action<SocialMatchmakerMatched> MatchmakerMatched;

        /// <inheritdoc />
        public event Action<SocialStatusPresence> StatusPresenceReceived;

        /// <summary>
        /// Gets a valid session from the provider, then opens the SDK socket with it using the
        /// options (appear online, connect timeout, language tag).
        /// </summary>
        /// <exception cref="SocialTransportException">The session or the connect failed.</exception>
        /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
        public async UniTask ConnectAsync(CancellationToken cancellationToken)
        {
            var session = await NakamaSdkErrors.GetSessionAsync(_sessionProvider, cancellationToken);
            await NakamaSdkErrors.RunAsync(
                () => _socket.ConnectAsync(session, _appearOnline, _connectTimeoutSeconds, _langTag),
                cancellationToken);
        }

        /// <inheritdoc />
        public UniTask CloseAsync() =>
            NakamaSdkErrors.RunAsync(() => _socket.CloseAsync(), CancellationToken.None);

        /// <inheritdoc />
        public async UniTask<SocialChannel> JoinChatAsync(
            string target, SocialChannelType type, bool persistence, bool hidden, CancellationToken cancellationToken)
        {
            var channelType = ToChannelType(type);
            var channel = await NakamaSdkErrors.RunAsync(
                () => _socket.JoinChatAsync(target, channelType, persistence, hidden),
                cancellationToken);
            return new SocialChannel(channel?.Id, channel?.RoomName, channel?.GroupId);
        }

        /// <inheritdoc />
        public UniTask LeaveChatAsync(string channelId, CancellationToken cancellationToken) =>
            NakamaSdkErrors.RunAsync(() => _socket.LeaveChatAsync(channelId), cancellationToken);

        /// <inheritdoc />
        public async UniTask<SocialMessageAck> WriteChatMessageAsync(
            string channelId, string contentJson, CancellationToken cancellationToken)
        {
            var ack = await NakamaSdkErrors.RunAsync(
                () => _socket.WriteChatMessageAsync(channelId, contentJson),
                cancellationToken);
            return new SocialMessageAck(ack?.ChannelId, ack?.MessageId, ack?.Username, NakamaSdkMapping.ParseTime(ack?.CreateTime));
        }

        /// <inheritdoc />
        public async UniTask<string> AddMatchmakerAsync(SocialMatchmakerRequest request, CancellationToken cancellationToken)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            // The SDK keeps the dictionaries until the message is sent; copy so a caller cannot change them in flight.
            var stringProperties = new Dictionary<string, string>();
            foreach (var pair in request.StringProperties) stringProperties[pair.Key] = pair.Value;
            var numericProperties = new Dictionary<string, double>();
            foreach (var pair in request.NumericProperties) numericProperties[pair.Key] = pair.Value;

            var ticket = await NakamaSdkErrors.RunAsync(
                () => _socket.AddMatchmakerAsync(
                    request.Query, request.MinCount, request.MaxCount, stringProperties, numericProperties, null),
                cancellationToken);
            return ticket?.Ticket ?? string.Empty;
        }

        /// <inheritdoc />
        public UniTask RemoveMatchmakerAsync(string ticket, CancellationToken cancellationToken) =>
            NakamaSdkErrors.RunAsync(() => _socket.RemoveMatchmakerAsync(ticket), cancellationToken);

        /// <inheritdoc />
        public async UniTask<IReadOnlyList<string>> FollowUsersAsync(
            IReadOnlyList<string> userIds, CancellationToken cancellationToken)
        {
            if (userIds == null) throw new ArgumentNullException(nameof(userIds));
            IEnumerable<string> ids = userIds;
            var status = await NakamaSdkErrors.RunAsync(
                () => _socket.FollowUsersAsync(ids, Array.Empty<string>()),
                cancellationToken);

            var online = new List<string>();
            if (status?.Presences != null)
            {
                foreach (var presence in status.Presences)
                    if (presence != null && !string.IsNullOrEmpty(presence.UserId)) online.Add(presence.UserId);
            }

            return online;
        }

        /// <inheritdoc />
        public UniTask UnfollowUsersAsync(IReadOnlyList<string> userIds, CancellationToken cancellationToken)
        {
            if (userIds == null) throw new ArgumentNullException(nameof(userIds));
            IEnumerable<string> ids = userIds;
            return NakamaSdkErrors.RunAsync(() => _socket.UnfollowUsersAsync(ids), cancellationToken);
        }

        /// <summary>Detaches from the SDK socket's events. Does not close the socket; close it through the connection owner.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _socket.Connected -= OnSocketConnected;
            _socket.Closed -= OnSocketClosed;
            _socket.ReceivedError -= OnSocketError;
            _socket.ReceivedChannelMessage -= OnSocketChannelMessage;
            _socket.ReceivedNotification -= OnSocketNotification;
            _socket.ReceivedMatchmakerMatched -= OnSocketMatchmakerMatched;
            _socket.ReceivedStatusPresence -= OnSocketStatusPresence;
        }

        private void OnSocketConnected() => Connected?.Invoke();

        private void OnSocketClosed() => Closed?.Invoke();

        private void OnSocketError(Exception exception) =>
            ErrorReceived?.Invoke(NakamaSdkErrors.Map(exception ?? new InvalidOperationException("The socket reported an unknown error.")));

        private void OnSocketChannelMessage(NakamaSdk.IApiChannelMessage message)
        {
            var handler = ChannelMessageReceived;
            if (handler == null || message == null) return;
            handler(NakamaSdkMapping.ToChannelMessage(message));
        }

        private void OnSocketNotification(NakamaSdk.IApiNotification notification)
        {
            var handler = NotificationReceived;
            if (handler == null || notification == null) return;
            handler(new SocialNotification(
                notification.Id,
                notification.Code,
                notification.Subject,
                notification.Content,
                notification.SenderId,
                NakamaSdkMapping.ParseTime(notification.CreateTime)));
        }

        private void OnSocketMatchmakerMatched(NakamaSdk.IMatchmakerMatched matched)
        {
            var handler = MatchmakerMatched;
            if (handler == null || matched == null) return;
            handler(new SocialMatchmakerMatched(matched.Ticket, matched.MatchId, matched.Token));
        }

        private void OnSocketStatusPresence(NakamaSdk.IStatusPresenceEvent presence)
        {
            var handler = StatusPresenceReceived;
            if (handler == null || presence == null) return;
            handler(new SocialStatusPresence(UserIds(presence.Joins), UserIds(presence.Leaves)));
        }

        private static List<string> UserIds(IEnumerable<NakamaSdk.IUserPresence> presences)
        {
            var ids = new List<string>();
            if (presences == null) return ids;
            foreach (var presence in presences)
                if (presence != null && !string.IsNullOrEmpty(presence.UserId)) ids.Add(presence.UserId);
            return ids;
        }

        private static NakamaSdk.ChannelType ToChannelType(SocialChannelType type)
        {
            switch (type)
            {
                case SocialChannelType.Room: return NakamaSdk.ChannelType.Room;
                case SocialChannelType.DirectMessage: return NakamaSdk.ChannelType.DirectMessage;
                case SocialChannelType.Group: return NakamaSdk.ChannelType.Group;
                default: throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown channel type.");
            }
        }
    }
}
#endif
