using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Nakama.Tests.Editor
{
    /// <summary>Contract checks for the friends RPC adapter.</summary>
    public sealed class NakamaFriendsServiceTests
    {
        private FakeSocialSocket _socket;
        private FakeSocialApi _api;
        private NakamaFriendsService _service;
        private const string Edge = "{\"user_id\":\"other\",\"username\":\"Other\",\"state\":\"friend\",\"since\":1700000000}";

        /// <summary>Creates a connected fake session.</summary>
        [SetUp]
        public void SetUp()
        {
            _socket = new FakeSocialSocket { IsConnected = true };
            _api = new FakeSocialApi();
            _service = new NakamaFriendsService(_socket, _api, new SocialSessionInfo("cuvara", "me"));
            _api.Rpcs["friend_list"] = _ => "{\"friends\":[" + Edge + "],\"cursor\":\"\"}";
        }

        /// <summary>Releases event subscriptions.</summary>
        [TearDown]
        public void TearDown() => _service.Dispose();

        /// <summary>Checks every mutation id, payload and mapped state.</summary>
        [TestCase("friend_add", FriendState.InviteSent, "invite_sent")]
        [TestCase("friend_accept", FriendState.Friend, "friend")]
        [TestCase("friend_block", FriendState.Blocked, "blocked")]
        public async Task MutationMatchesContract(string rpc, FriendState expected, string wire)
        {
            _api.Rpcs[rpc] = _ => "{\"user_id\":\"other\",\"state\":\"" + wire + "\"}";
            Friend changed = null;
            _service.FriendChanged += f => changed = f;
            if (rpc == "friend_add") await _service.AddAsync("other");
            else if (rpc == "friend_accept") await _service.AcceptAsync("other");
            else await _service.BlockAsync("other");
            Assert.That(_api.RpcCalls[0], Is.EqualTo((rpc, "{\"user_id\":\"other\"}")));
            Assert.That(changed.UserId, Is.EqualTo("other"));
            Assert.That(changed.State, Is.EqualTo(expected));
        }

        /// <summary>Removal reports the previous edge and unfollows it.</summary>
        [Test]
        public async Task RemovePreservesPreviousState()
        {
            await _service.ListAsync();
            _api.Rpcs["friend_remove"] = _ => "{\"user_id\":\"other\",\"state\":\"\"}";
            Friend removed = null;
            _service.FriendChanged += f => removed = f;
            await _service.RemoveAsync("other");
            Assert.That(_api.RpcCalls[1], Is.EqualTo(("friend_remove", "{\"user_id\":\"other\"}")));
            Assert.That(removed.State, Is.EqualTo(FriendState.Friend));
            Assert.That(_socket.CountCalls("Unfollow:1"), Is.EqualTo(1));
        }

        /// <summary>Paging follows only friend edges and merges initial online status.</summary>
        [Test]
        public async Task ListPagesMapsTimestampAndPresence()
        {
            _api.Rpcs["friend_list"] = p => p == "{}"
                ? "{\"friends\":[" + Edge + "],\"cursor\":\"next\"}"
                : "{\"friends\":[{\"user_id\":\"pending\",\"state\":\"invite_received\",\"since\":1}],\"cursor\":\"\"}";
            _socket.OnFollow = ids => { Assert.That(ids, Is.EqualTo(new[] { "other" })); return new[] { "other" }; };
            var list = await _service.ListAsync();
            Assert.That(list.Count, Is.EqualTo(2));
            Assert.That(_api.RpcCalls[1].Payload, Is.EqualTo("{\"cursor\":\"next\"}"));
            var friend = Find(list, "other");
            Assert.That(friend.Username, Is.EqualTo("Other"));
            Assert.That(friend.SinceUtc, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime));
            Assert.That(friend.Online, Is.True);
            Assert.That(Find(list, "pending").State, Is.EqualTo(FriendState.InviteReceived));
        }

        /// <summary>Reconnect renews status follows.</summary>
        [Test]
        public async Task ReconnectFollowsCachedFriends()
        {
            await _service.ListAsync();
            _socket.Drop();
            await _socket.ConnectAsync(CancellationToken.None);
            Assert.That(_socket.CountCalls("Follow:1"), Is.EqualTo(2));
        }

        /// <summary>A follow that fails after a reconnect is dropped without an unobserved task exception.</summary>
        [Test]
        public async Task ReconnectFollowFailure_DoesNotEscape()
        {
            await _service.ListAsync();
            _socket.OnFollow = ids => throw new SocialTransportException(4, "timeout");
            var unobserved = new List<Exception>();
            Action<Exception> handler = unobserved.Add;
            Cysharp.Threading.Tasks.UniTaskScheduler.UnobservedTaskException += handler;
            try
            {
                _socket.Drop();
                await _socket.ConnectAsync(CancellationToken.None);
            }
            finally { Cysharp.Threading.Tasks.UniTaskScheduler.UnobservedTaskException -= handler; }
            Assert.That(unobserved, Is.Empty);
            Assert.That(_socket.CountCalls("Follow:1"), Is.EqualTo(2));
        }

        /// <summary>Status joins and leaves become presence events.</summary>
        [Test]
        public async Task PresenceChangesAreRaised()
        {
            await _service.ListAsync();
            var changes = new List<bool>();
            _service.PresenceChanged += (id, online) => { Assert.That(id, Is.EqualTo("other")); changes.Add(online); };
            _socket.RaiseStatus(new SocialStatusPresence(new[] { "other" }, Array.Empty<string>()));
            _socket.RaiseStatus(new SocialStatusPresence(Array.Empty<string>(), new[] { "other" }));
            Assert.That(changes, Is.EqualTo(new[] { true, false }));
        }

        /// <summary>Only the current game's push triggers a durable refresh and edge event.</summary>
        [TestCase(1101, "invite_received")]
        [TestCase(1102, "friend")]
        public void NotificationsAreScopedAndRefreshState(int code, string state)
        {
            _api.Rpcs["friend_list"] = _ => "{\"friends\":[{\"user_id\":\"other\",\"state\":\"" + state + "\",\"since\":1}]}";
            Friend changed = null;
            _service.FriendChanged += f => changed = f;
            _socket.RaiseNotification(FakeSocialSocket.Notification(code, "{\"game\":\"elsewhere\",\"ids\":[\"other\"]}"));
            Assert.That(_api.RpcCalls.Count, Is.Zero);
            _socket.RaiseNotification(FakeSocialSocket.Notification(code, "{\"game\":\"cuvara\",\"ids\":[\"other\"]}"));
            Assert.That(changed.UserId, Is.EqualTo("other"));
            Assert.That(changed.State, Is.EqualTo(FriendStates.Parse(state)));
        }

        /// <summary>Transport refusals retain their social classification.</summary>
        [TestCase(7, SocialErrorCode.Refused)]
        [TestCase(8, SocialErrorCode.RateLimited)]
        public void ErrorsAreMapped(int code, SocialErrorCode expected)
        {
            _api.Rpcs["friend_add"] = _ => throw new SocialTransportException(code, "permission denied");
            var error = Assert.ThrowsAsync<SocialException>(async () => await _service.AddAsync("other"));
            Assert.That(error.Code, Is.EqualTo(expected));
        }

        /// <summary>Malformed wire data is Unknown.</summary>
        [TestCase("not json")]
        [TestCase("{\"friends\":[{\"user_id\":\"other\",\"state\":\"bad\",\"since\":1}]}")]
        [TestCase("{}")]
        public void MalformedResponseIsUnknown(string response)
        {
            _api.Rpcs["friend_list"] = _ => response;
            var error = Assert.ThrowsAsync<SocialException>(async () => await _service.ListAsync());
            Assert.That(error.Code, Is.EqualTo(SocialErrorCode.Unknown));
        }

        /// <summary>Unending cursors stop at the documented limit.</summary>
        [Test]
        public void PagingIsBounded()
        {
            _api.Rpcs["friend_list"] = _ => "{\"friends\":[],\"cursor\":\"same\"}";
            Assert.ThrowsAsync<SocialException>(async () => await _service.ListAsync());
            Assert.That(_api.RpcCalls.Count, Is.EqualTo(20));
        }

        /// <summary>Dispose detaches push handlers.</summary>
        [Test]
        public void DisposeUnsubscribes()
        {
            _service.Dispose();
            _socket.RaiseNotification(FakeSocialSocket.Notification(1101, "{\"game\":\"cuvara\",\"ids\":[\"other\"]}"));
            Assert.That(_api.RpcCalls.Count, Is.Zero);
        }

        private static Friend Find(IReadOnlyList<Friend> friends, string id)
        {
            foreach (var friend in friends) if (friend.UserId == id) return friend;
            throw new InvalidOperationException("Missing friend.");
        }
    }
}
