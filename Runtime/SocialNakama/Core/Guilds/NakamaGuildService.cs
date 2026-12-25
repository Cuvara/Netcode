using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Json;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// Adapts the per-game guild RPCs. Kick, promote and demote responses do not contain
    /// member counts: call GetMyGuildAsync to refresh the cached view after these actions
    /// or after removal by another player, which has no server notification in this contract.
    /// </summary>
    public sealed class NakamaGuildService : IGuildService, IDisposable
    {
        private readonly ISocialSocket _socket;
        private readonly ISocialApi _api;
        private readonly SocialSessionInfo _session;
        private bool _disposed;

        /// <summary>Creates a guild client for the supplied socket and session.</summary>
        public NakamaGuildService(ISocialSocket socket, ISocialApi api, SocialSessionInfo session)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _socket.NotificationReceived += OnNotification;
        }

        /// <inheritdoc />
        public Guild MyGuild { get; private set; }

        /// <inheritdoc />
        public event Action<Guild> MyGuildChanged;

        /// <summary>Raised on the Unity main thread with the invited guild id and inviter id.</summary>
        public event Action<string, string> GuildInviteReceived;

        /// <inheritdoc />
        public async UniTask<Guild> CreateAsync(string name, string description, CancellationToken cancellationToken = default)
        {
            var payload = new JsonBuilder().BeginObject().String("name", name);
            if (!string.IsNullOrEmpty(description)) payload.String("description", description);
            var response = await Call("guild_create", payload.EndObject().ToString(), cancellationToken);
            return SetGuild(ParseGuild(response));
        }

        /// <inheritdoc />
        public async UniTask InviteAsync(string userId, CancellationToken cancellationToken = default)
        {
            ValidateAction(await Call("guild_invite", Payload("user_id", userId), cancellationToken), userId);
        }

        /// <inheritdoc />
        public async UniTask<Guild> AcceptInviteAsync(string guildId, CancellationToken cancellationToken = default)
        {
            var response = await Call("guild_accept", Payload("guild_id", guildId), cancellationToken);
            return SetGuild(ParseGuild(response));
        }

        /// <inheritdoc />
        public async UniTask LeaveAsync(CancellationToken cancellationToken = default)
        {
            ValidateAction(await Call("guild_leave", "{}", cancellationToken), _session.UserId, false);
            SetGuild(null);
        }

        /// <summary>Removes a member. The response has no updated member count; refresh with GetMyGuildAsync.</summary>
        public async UniTask KickAsync(string userId, CancellationToken cancellationToken = default)
        {
            ValidateAction(await Call("guild_kick", Payload("user_id", userId), cancellationToken), userId);
            if (string.Equals(userId, _session.UserId, StringComparison.Ordinal)) SetGuild(null);
        }

        /// <inheritdoc />
        public async UniTask PromoteAsync(string userId, CancellationToken cancellationToken = default)
        {
            var response = await Call("guild_promote", Payload("user_id", userId), cancellationToken);
            ValidateAction(response, userId);
            if (!GuildRoles.TryParse(response.GetString("role"), out _)) throw Unknown("Malformed guild role.");
        }

        /// <inheritdoc />
        public async UniTask DemoteAsync(string userId, CancellationToken cancellationToken = default)
        {
            var response = await Call("guild_demote", Payload("user_id", userId), cancellationToken);
            ValidateAction(response, userId);
            if (!GuildRoles.TryParse(response.GetString("role"), out _)) throw Unknown("Malformed guild role.");
        }

        /// <inheritdoc />
        public async UniTask<GuildPage> ListAsync(string namePrefix, int limit, string cursor, CancellationToken cancellationToken = default)
        {
            var payload = new JsonBuilder().BeginObject();
            if (!string.IsNullOrEmpty(namePrefix)) payload.String("name_prefix", namePrefix);
            if (limit != 0) payload.Number("limit", limit);
            if (!string.IsNullOrEmpty(cursor)) payload.String("cursor", cursor);
            var response = await Call("guild_list", payload.EndObject().ToString(), cancellationToken);
            var list = new List<Guild>();
            foreach (var value in ReadArray(response, "guilds")) list.Add(ParseGuild(value));
            return new GuildPage(list, response.GetString("cursor"));
        }

        /// <inheritdoc />
        public async UniTask<GuildDetails> GetAsync(string guildId, CancellationToken cancellationToken = default)
        {
            return ParseDetails(await Call("guild_get", Payload("guild_id", guildId), cancellationToken));
        }

        /// <inheritdoc />
        public async UniTask<GuildDetails> GetMyGuildAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var details = ParseDetails(await Call("guild_get", "{}", cancellationToken));
                SetGuild(details.Guild);
                return details;
            }
            catch (SocialException e) when (e.Code == SocialErrorCode.NotFound)
            {
                SetGuild(null);
                return null;
            }
        }

        private static GuildDetails ParseDetails(JsonValue response)
        {
            if (!response.TryGetMember("guild", out var view)) throw Unknown("Malformed guild response.");
            var guild = ParseGuild(view);
            var members = new List<GuildMember>();
            foreach (var member in ReadArray(response, "members"))
            {
                var id = member.GetString("user_id");
                if (string.IsNullOrEmpty(id) || !GuildRoles.TryParse(member.GetString("role"), out var role))
                    throw Unknown("Malformed guild member.");
                members.Add(new GuildMember(id, member.GetString("username"), role, false));
            }
            return new GuildDetails(guild, members);
        }

        private static IReadOnlyList<JsonValue> ReadArray(JsonValue response, string name)
        {
            if (!response.TryGetMember(name, out var array) || array.Kind != JsonKind.Array)
                throw Unknown("Malformed guild list.");
            return array.Items;
        }

        private static Guild ParseGuild(JsonValue value)
        {
            var id = value.GetString("guild_id");
            var name = value.GetString("name");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) ||
                !value.TryGetMember("member_count", out var count) || count.Kind != JsonKind.Number ||
                !value.TryGetMember("max_count", out var max) || max.Kind != JsonKind.Number)
                throw Unknown("Malformed guild view.");
            return new Guild(id, name, value.GetString("description"), value.GetInt("member_count"), value.GetInt("max_count"));
        }

        private static void ValidateAction(JsonValue response, string userId, bool requireGuild = true)
        {
            if (string.IsNullOrEmpty(response.GetString("user_id")) ||
                !string.Equals(response.GetString("user_id"), userId, StringComparison.Ordinal) ||
                (requireGuild && string.IsNullOrEmpty(response.GetString("guild_id"))))
                throw Unknown("Malformed guild action response.");
        }

        private Guild SetGuild(Guild guild)
        {
            if (_disposed) return guild;
            MyGuild = guild;
            SocialMainThread.Raise(MyGuildChanged, guild);
            return guild;
        }

        private void OnNotification(SocialNotification notification)
        {
            if (_disposed || notification == null || notification.Code != SocialNotificationCodes.GuildInvite ||
                !SocialNotifications.TryReadForGame(notification, _session.Game, out var content) ||
                !content.TryGetMember("ids", out var ids)) return;
            var guildId = ids.GetString("guild_id");
            var inviterId = ids.GetString("inviter_id");
            if (string.IsNullOrEmpty(guildId) || string.IsNullOrEmpty(inviterId)) return;
            var handlers = GuildInviteReceived;
            if (handlers == null) return;
            foreach (Action<string, string> handler in handlers.GetInvocationList())
                SocialMainThread.Raise(() => handler(guildId, inviterId));
        }

        private static string Payload(string key, string value) =>
            new JsonBuilder().BeginObject().String(key, value).EndObject().ToString();

        private async UniTask<JsonValue> Call(string rpc, string payload, CancellationToken cancellationToken)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NakamaGuildService));
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var text = await _api.RpcAsync(rpc, payload, cancellationToken);
                var response = JsonParser.Parse(text ?? string.Empty);
                if (response == null || response.Kind != JsonKind.Object) throw Unknown("Malformed guild response.");
                return response;
            }
            catch (SocialTransportException e) { throw SocialErrors.ToSocialException(e); }
            catch (JsonParseException e) { throw Unknown("Malformed guild response.", e); }
        }

        private static SocialException Unknown(string message, Exception inner = null) =>
            new SocialException(SocialErrorCode.Unknown, message, inner);

        /// <summary>Unsubscribes from notifications. Does not close the shared socket.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _socket.NotificationReceived -= OnNotification;
        }
    }
}
