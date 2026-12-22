using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Nakama.Tests.Editor
{
    /// <summary>Contract checks for the guild RPC adapter.</summary>
    public sealed class NakamaGuildServiceTests
    {
        private FakeSocialApi _api;
        private FakeSocialSocket _socket;
        private NakamaGuildService _service;
        private const string View = "{\"guild_id\":\"g1\",\"name\":\"Heroes\",\"description\":\"Welcome\",\"member_count\":3,\"max_count\":100}";
        private const string Details = "{\"guild\":" + View + ",\"members\":[{\"user_id\":\"me\",\"username\":\"Leader\",\"role\":\"leader\"},{\"user_id\":\"other\",\"role\":\"officer\"},{\"user_id\":\"third\",\"role\":\"member\"}]}";

        /// <summary>Creates a fake session.</summary>
        [SetUp]
        public void SetUp()
        {
            _api = new FakeSocialApi();
            _socket = new FakeSocialSocket { IsConnected = true };
            _service = new NakamaGuildService(_socket, _api, new SocialSessionInfo("cuvara", "me"));
        }

        /// <summary>Releases notification subscriptions.</summary>
        [TearDown]
        public void TearDown() => _service.Dispose();

        /// <summary>Create maps the view and updates the cache before its event.</summary>
        [Test]
        public async Task CreateMapsAndPublishesGuild()
        {
            _api.Rpcs["guild_create"] = _ => View;
            Guild raised = null;
            _service.MyGuildChanged += guild => { Assert.That(_service.MyGuild, Is.SameAs(guild)); raised = guild; };
            var result = await _service.CreateAsync("Heroes", "Welcome");
            Assert.That(_api.RpcCalls[0], Is.EqualTo(("guild_create", "{\"name\":\"Heroes\",\"description\":\"Welcome\"}")));
            Assert.That(raised, Is.SameAs(result));
            Assert.That(result.GuildId, Is.EqualTo("g1"));
            Assert.That(result.DisplayName, Is.EqualTo("Heroes"));
            Assert.That(result.Description, Is.EqualTo("Welcome"));
            Assert.That(result.MemberCount, Is.EqualTo(3));
            Assert.That(result.MaxMembers, Is.EqualTo(100));
        }

        /// <summary>Accept and leave update MyGuild and emit events in order.</summary>
        [Test]
        public async Task AcceptAndLeaveUpdateCache()
        {
            _api.Rpcs["guild_accept"] = _ => View;
            _api.Rpcs["guild_leave"] = _ => "{\"user_id\":\"me\"}";
            var changes = new List<Guild>();
            _service.MyGuildChanged += guild => { Assert.That(_service.MyGuild, Is.SameAs(guild)); changes.Add(guild); };
            await _service.AcceptInviteAsync("g1");
            await _service.LeaveAsync();
            Assert.That(_api.RpcCalls[0], Is.EqualTo(("guild_accept", "{\"guild_id\":\"g1\"}")));
            Assert.That(_api.RpcCalls[1], Is.EqualTo(("guild_leave", "{}")));
            Assert.That(changes.Count, Is.EqualTo(2));
            Assert.That(changes[0].GuildId, Is.EqualTo("g1"));
            Assert.That(changes[1], Is.Null);
            Assert.That(_service.MyGuild, Is.Null);
        }

        /// <summary>Every user action sends its exact RPC id and target payload.</summary>
        [TestCase("guild_invite")]
        [TestCase("guild_kick")]
        [TestCase("guild_promote")]
        [TestCase("guild_demote")]
        public async Task TargetActionsMatchContract(string rpc)
        {
            _api.Rpcs[rpc] = _ => "{\"guild_id\":\"g1\",\"user_id\":\"other\",\"role\":\"officer\"}";
            if (rpc == "guild_invite") await _service.InviteAsync("other");
            else if (rpc == "guild_kick") await _service.KickAsync("other");
            else if (rpc == "guild_promote") await _service.PromoteAsync("other");
            else await _service.DemoteAsync("other");
            Assert.That(_api.RpcCalls[0], Is.EqualTo((rpc, "{\"user_id\":\"other\"}")));
        }

        /// <summary>The guild list uses name_prefix, limit and cursor as sent by the caller.</summary>
        [Test]
        public async Task ListPayloadAndResponseMatchContract()
        {
            _api.Rpcs["guild_list"] = _ => "{\"guilds\":[" + View + "],\"cursor\":\"next\"}";
            var result = await _service.ListAsync("He", 12, "previous");
            Assert.That(_api.RpcCalls[0], Is.EqualTo(("guild_list", "{\"name_prefix\":\"He\",\"limit\":12,\"cursor\":\"previous\"}")));
            Assert.That(result.Cursor, Is.EqualTo("next"));
            Assert.That(result.Guilds[0].GuildId, Is.EqualTo("g1"));
        }

        /// <summary>Default list arguments produce an empty request.</summary>
        [Test]
        public async Task ListOmitsOptionalDefaults()
        {
            _api.Rpcs["guild_list"] = _ => "{\"guilds\":[]}";
            await _service.ListAsync(null, 0, null);
            Assert.That(_api.RpcCalls[0].Payload, Is.EqualTo("{}"));
        }

        /// <summary>Guild details use the committed role mapping and default presence to offline.</summary>
        [Test]
        public async Task GetMapsMembersAndRoles()
        {
            _api.Rpcs["guild_get"] = _ => Details;
            var result = await _service.GetAsync("g1");
            Assert.That(_api.RpcCalls[0], Is.EqualTo(("guild_get", "{\"guild_id\":\"g1\"}")));
            Assert.That(result.Members[0].Role, Is.EqualTo(GuildRole.Leader));
            Assert.That(result.Members[1].Role, Is.EqualTo(GuildRole.Officer));
            Assert.That(result.Members[2].Role, Is.EqualTo(GuildRole.Member));
            Assert.That(result.Members[0].Username, Is.EqualTo("Leader"));
            Assert.That(result.Members[1].Online, Is.False);
        }

        /// <summary>Own-guild reads refresh the cache; not found clears it.</summary>
        [Test]
        public async Task GetMyGuildRefreshesThenNotFoundClears()
        {
            _api.Rpcs["guild_get"] = _ => Details;
            var details = await _service.GetMyGuildAsync();
            Assert.That(_api.RpcCalls[0].Payload, Is.EqualTo("{}"));
            Assert.That(_service.MyGuild, Is.SameAs(details.Guild));
            _api.Rpcs["guild_get"] = _ => throw new SocialTransportException(5, "guild not found");
            Assert.That(await _service.GetMyGuildAsync(), Is.Null);
            Assert.That(_service.MyGuild, Is.Null);
            var error = Assert.ThrowsAsync<SocialException>(async () => await _service.GetAsync("missing"));
            Assert.That(error.Code, Is.EqualTo(SocialErrorCode.NotFound));
        }

        /// <summary>Guild invitations from another game are dropped.</summary>
        [Test]
        public void InvitationIsScopedToSessionGame()
        {
            var invites = new List<(string, string)>();
            _service.GuildInviteReceived += (guild, inviter) => invites.Add((guild, inviter));
            _socket.RaiseNotification(FakeSocialSocket.Notification(301, "{\"game\":\"another\",\"ids\":{\"guild_id\":\"g1\",\"inviter_id\":\"other\"}}"));
            Assert.That(invites.Count, Is.Zero);
            _socket.RaiseNotification(FakeSocialSocket.Notification(301, "{\"game\":\"cuvara\",\"ids\":{\"guild_id\":\"g1\",\"inviter_id\":\"other\"}}"));
            Assert.That(invites, Is.EqualTo(new[] { ("g1", "other") }));
            _service.Dispose();
            _socket.RaiseNotification(FakeSocialSocket.Notification(301, "{\"game\":\"cuvara\",\"ids\":{\"guild_id\":\"g1\",\"inviter_id\":\"other\"}}"));
            Assert.That(invites.Count, Is.EqualTo(1));
        }

        /// <summary>Permission and rate failures map to social error codes.</summary>
        [TestCase(7, SocialErrorCode.Refused)]
        [TestCase(8, SocialErrorCode.RateLimited)]
        public void ErrorsAreMapped(int code, SocialErrorCode expected)
        {
            _api.Rpcs["guild_invite"] = _ => throw new SocialTransportException(code, "permission denied");
            var error = Assert.ThrowsAsync<SocialException>(async () => await _service.InviteAsync("other"));
            Assert.That(error.Code, Is.EqualTo(expected));
        }

        /// <summary>Malformed views cannot replace MyGuild.</summary>
        [TestCase("not json")]
        [TestCase("{}")]
        [TestCase("{\"guild_id\":\"g1\"}")]
        public void MalformedCreateIsUnknown(string response)
        {
            _api.Rpcs["guild_create"] = _ => response;
            var error = Assert.ThrowsAsync<SocialException>(async () => await _service.CreateAsync("Heroes", null));
            Assert.That(error.Code, Is.EqualTo(SocialErrorCode.Unknown));
            Assert.That(_service.MyGuild, Is.Null);
        }
    }
}
