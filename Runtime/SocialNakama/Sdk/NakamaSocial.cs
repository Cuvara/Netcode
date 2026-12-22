#if CUVARA_NETCODE_NAKAMA
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NakamaSdk = global::Nakama;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>Options for <see cref="NakamaSocial.Create"/>. Every part is optional; null uses its defaults.</summary>
    public sealed class NakamaSocialOptions
    {
        /// <summary>Options of the SDK socket adapter (appear online, connect timeout, language tag).</summary>
        public NakamaSocialSocketOptions Socket { get; set; }

        /// <summary>The reconnect policy of <see cref="NakamaSocialConnection"/>.</summary>
        public SocialReconnectOptions Reconnect { get; set; }

        /// <summary>The send guard of the chat service: its profanity filter and rate limiter. Null uses <see cref="ChatSendGuard"/> defaults.</summary>
        public ChatSendGuard ChatGuard { get; set; }

        /// <summary>Options of the chat service.</summary>
        public NakamaChatOptions Chat { get; set; }
    }

    /// <summary>
    /// Builds the social client on the Nakama Unity SDK (ADR-37 decision 1): the socket and
    /// HTTP adapters, the connection owner and the chat, friends, guild and matchmaking
    /// services. The result has no container dependency; register its parts in whatever
    /// container the game uses.
    /// </summary>
    public static class NakamaSocial
    {
        /// <summary>
        /// Creates the social client. Nothing connects until <c>Connection.ConnectAsync</c> is called on the result.
        /// </summary>
        /// <param name="client">The SDK client, used for RPCs and chat history.</param>
        /// <param name="socket">The SDK socket. The returned client owns its connect and close; create it with the same client and do not open it elsewhere.</param>
        /// <param name="sessionProvider">Returns a valid session, refreshing it when it has expired. Called before every connect and HTTP call.</param>
        /// <param name="game">The session game id (ADR-33 session variable <c>game</c>).</param>
        /// <param name="userId">The local user id.</param>
        /// <param name="options">Options, or the defaults when null.</param>
        /// <exception cref="ArgumentNullException">A required argument is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="game"/> or <paramref name="userId"/> is empty.</exception>
        public static NakamaSocialClient Create(
            NakamaSdk.IClient client,
            NakamaSdk.ISocket socket,
            Func<CancellationToken, UniTask<NakamaSdk.ISession>> sessionProvider,
            string game,
            string userId,
            NakamaSocialOptions options = null)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            if (socket == null) throw new ArgumentNullException(nameof(socket));
            if (sessionProvider == null) throw new ArgumentNullException(nameof(sessionProvider));
            var session = new SocialSessionInfo(game, userId);
            var settings = options ?? new NakamaSocialOptions();

            var transport = new NakamaSdkSocialSocket(socket, sessionProvider, settings.Socket);
            NakamaSocialConnection connection = null;
            NakamaChatService chat = null;
            NakamaFriendsService friends = null;
            NakamaGuildService guilds = null;
            NakamaMatchmakingService matchmaking = null;
            try
            {
                var api = new NakamaSdkSocialApi(client, sessionProvider);
                connection = new NakamaSocialConnection(transport, settings.Reconnect);
                chat = new NakamaChatService(transport, api, session, settings.ChatGuard, settings.Chat);
                friends = new NakamaFriendsService(transport, api, session);
                guilds = new NakamaGuildService(transport, api, session);
                matchmaking = new NakamaMatchmakingService(transport, session);
                return new NakamaSocialClient(transport, connection, chat, friends, guilds, matchmaking);
            }
            catch
            {
                matchmaking?.Dispose();
                guilds?.Dispose();
                friends?.Dispose();
                chat?.Dispose();
                connection?.Dispose();
                transport.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// The social services of one Nakama session, built by <see cref="NakamaSocial.Create"/>.
    /// Call <c>Connection.ConnectAsync</c> to open the socket; the services join their channels
    /// and follow friends on their own when the socket connects.
    /// </summary>
    public sealed class NakamaSocialClient : IDisposable
    {
        private readonly NakamaSdkSocialSocket _transport;
        private int _disposed;

        internal NakamaSocialClient(
            NakamaSdkSocialSocket transport,
            NakamaSocialConnection connection,
            NakamaChatService chat,
            NakamaFriendsService friends,
            NakamaGuildService guilds,
            NakamaMatchmakingService matchmaking)
        {
            _transport = transport;
            Connection = connection;
            ChatService = chat;
            FriendsService = friends;
            GuildService = guilds;
            MatchmakingService = matchmaking;
        }

        /// <summary>Owns the socket's connection lifecycle: connect, reconnect with backoff, close.</summary>
        public NakamaSocialConnection Connection { get; }

        /// <summary>Chat: join zone, party, guild and whisper channels, send, history.</summary>
        public IChatService Chat => ChatService;

        /// <summary>Friends: list, requests, online status.</summary>
        public IFriendsService Friends => FriendsService;

        /// <summary>Guilds: my guild, members, invites.</summary>
        public IGuildService Guilds => GuildService;

        /// <summary>Matchmaking: ticket add, cancel and the match found event.</summary>
        public IMatchmakingService Matchmaking => MatchmakingService;

        /// <summary>The concrete chat service.</summary>
        public NakamaChatService ChatService { get; }

        /// <summary>The concrete friends service.</summary>
        public NakamaFriendsService FriendsService { get; }

        /// <summary>The concrete guild service.</summary>
        public NakamaGuildService GuildService { get; }

        /// <summary>The concrete matchmaking service.</summary>
        public NakamaMatchmakingService MatchmakingService { get; }

        /// <summary>Closes the socket for good through <see cref="Connection"/>. Dispose afterwards.</summary>
        public UniTask CloseAsync() => Connection.CloseAsync();

        /// <summary>
        /// Disposes the services, the connection owner and the socket adapter, in the reverse of
        /// the order <see cref="NakamaSocial.Create"/> built them. Does not close the socket;
        /// call <see cref="CloseAsync"/> first when the server should see a clean close.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            MatchmakingService.Dispose();
            GuildService.Dispose();
            FriendsService.Dispose();
            ChatService.Dispose();
            Connection.Dispose();
            _transport.Dispose();
        }
    }
}
#endif
