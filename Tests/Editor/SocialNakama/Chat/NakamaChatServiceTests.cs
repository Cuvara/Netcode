using System;
using System.Collections.Generic;
using System.Threading;
using Cuvara.Netcode.Json;
using NUnit.Framework;

namespace Cuvara.Netcode.Social.Nakama.Tests.Editor
{
    /// <summary>Chat adapter contract checks using the shared fake transports.</summary>
    public sealed class NakamaChatServiceTests
    {
        private static readonly DateTime Created = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);
        private static readonly ChatChannelId Zone = ChatChannelId.Zone("cuvara", "map_01");

        /// <summary>Each channel uses its ADR-37 target and transport type.</summary>
        [TestCase(ChatChannelKind.Zone, "zone.cuvara.map_01", SocialChannelType.Room)]
        [TestCase(ChatChannelKind.Party, "party.cuvara.party-1", SocialChannelType.Room)]
        [TestCase(ChatChannelKind.Guild, "guild-1", SocialChannelType.Group)]
        [TestCase(ChatChannelKind.Whisper, "whisper.other", SocialChannelType.Room)]
        public void Join_MapsEachKind(ChatChannelKind kind, string expectedTarget, SocialChannelType expectedType)
        {
            var socket = Socket();
            string target = null;
            SocialChannelType type = default;
            socket.OnJoin = (requested, requestedType) =>
            {
                target = requested;
                type = requestedType;
                return new SocialChannel("server-id", "w.rewritten", string.Empty);
            };
            ChatChannelId channel = Channel(kind);
            using (var service = Service(socket))
            {
                service.JoinAsync(channel).GetAwaiter().GetResult();
                service.JoinAsync(channel).GetAwaiter().GetResult();

                Assert.AreEqual(expectedTarget, target);
                Assert.AreEqual(expectedType, type);
                Assert.AreEqual(1, socket.CountCalls("Join:"));
                CollectionAssert.AreEquivalent(new[] { channel }, service.JoinedChannels);
            }
        }

        /// <summary>Whisper sends use the returned id rather than the rewritten room name.</summary>
        [Test]
        public void Whisper_UsesReturnedChannelIdForSendHistoryAndLeave()
        {
            var socket = Socket();
            var api = new FakeSocialApi();
            var channel = ChatChannelId.Whisper("other");
            socket.OnJoin = (target, type) => new SocialChannel("whisper-channel", "w.server-hash", string.Empty);
            using (var service = Service(socket, api))
            {
                service.JoinAsync(channel).GetAwaiter().GetResult();
                service.SendAsync(channel, "hello").GetAwaiter().GetResult();
                service.GetHistoryAsync(channel, 1).GetAwaiter().GetResult();
                service.LeaveAsync(channel).GetAwaiter().GetResult();

                Assert.AreEqual("whisper-channel", socket.Writes[0].ChannelId);
                Assert.AreEqual("whisper-channel", api.HistoryCalls[0].ChannelId);
                CollectionAssert.Contains(socket.Calls, "Leave:whisper-channel");
            }
        }

        /// <summary>A previously exhausted bucket refuses the send before the transport is called.</summary>
        [Test]
        public void Send_ExhaustedLimiter_DoesNotWrite()
        {
            var socket = Socket();
            var limiter = new ChatSendRateLimiter(1, 1, () => 0);
            Assert.IsTrue(limiter.TryAcquire());
            using (var service = Service(socket, guard: new ChatSendGuard(limiter: limiter)))
            {
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                SocialException error = Assert.Throws<SocialException>(() => service.SendAsync(Zone, "hello").GetAwaiter().GetResult());

                Assert.AreEqual(SocialErrorCode.RateLimited, error.Code);
                Assert.AreEqual(0, socket.CountCalls("Write:"));
                Assert.IsEmpty(socket.Writes);
            }
        }

        /// <summary>Invalid text is rejected without any transport write.</summary>
        [TestCase(null)]
        [TestCase("")]
        [TestCase(" \t\n")]
        [TestCase("too-long")]
        public void Send_InvalidText_DoesNotWrite(string text)
        {
            if (text == "too-long") text = new string('a', 201);
            var socket = Socket();
            using (var service = Service(socket))
            {
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                SocialException error = Assert.Throws<SocialException>(() => service.SendAsync(Zone, text).GetAwaiter().GetResult());

                Assert.AreEqual(SocialErrorCode.InvalidArgument, error.Code);
                Assert.AreEqual(0, socket.CountCalls("Write:"));
                Assert.IsEmpty(socket.Writes);
            }
        }

        /// <summary>Filter rejection and rate limiting precede channel lookup too.</summary>
        [Test]
        public void Send_GuardRunsBeforeChannelLookup()
        {
            var socket = Socket();
            var limiter = new ChatSendRateLimiter(1, 1, () => 0);
            limiter.TryAcquire();
            using (var service = Service(socket, guard: new ChatSendGuard(limiter: limiter)))
            {
                SocialException error = Assert.Throws<SocialException>(() => service.SendAsync(Zone, "hello").GetAwaiter().GetResult());
                Assert.AreEqual(SocialErrorCode.RateLimited, error.Code);
                Assert.AreEqual(0, socket.Calls.Count);
            }
            using (var service = Service(socket, guard: new ChatSendGuard(new RejectingFilter())))
            {
                SocialException error = Assert.Throws<SocialException>(() => service.SendAsync(Zone, "hello").GetAwaiter().GetResult());
                Assert.AreEqual(SocialErrorCode.InvalidArgument, error.Code);
                Assert.IsEmpty(socket.Writes);
            }
        }

        /// <summary>A send needs a prior join and never joins implicitly.</summary>
        [Test]
        public void Send_UnjoinedChannel_ThrowsInvalidArgument()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                SocialException error = Assert.Throws<SocialException>(() => service.SendAsync(Zone, "hello").GetAwaiter().GetResult());
                Assert.AreEqual(SocialErrorCode.InvalidArgument, error.Code);
                Assert.IsEmpty(socket.Calls);
            }
        }

        /// <summary>The payload has exactly one escaped text member; the acknowledgement supplies message metadata.</summary>
        [Test]
        public void Send_WritesExactEscapedJson_AndMapsAck()
        {
            var socket = Socket();
            const string text = "quote\" slash\\ newline\n tab\t\u0001";
            socket.OnWrite = (id, content) => new SocialMessageAck(id, "ack-id", "local-name", Created);
            using (var service = Service(socket))
            {
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                ChatMessage sent = service.SendAsync(Zone, text).GetAwaiter().GetResult();

                Assert.AreEqual("{\"text\":\"quote\\\" slash\\\\ newline\\n tab\\t\\u0001\"}", socket.Writes[0].ContentJson);
                Assert.AreEqual(text, JsonParser.Parse(socket.Writes[0].ContentJson).GetString("text"));
                Assert.AreEqual("ack-id", sent.MessageId);
                Assert.AreEqual(Zone, sent.Channel);
                Assert.AreEqual("local-user", sent.SenderUserId);
                Assert.AreEqual("local-name", sent.SenderUsername);
                Assert.AreEqual(text, sent.Text);
                Assert.AreEqual(Created, sent.CreatedAtUtc);
            }
        }

        /// <summary>The text returned by the guard's filter is the text written to the socket.</summary>
        [Test]
        public void Send_UsesGuardFilteredText()
        {
            var socket = Socket();
            using (var service = Service(socket, guard: new ChatSendGuard(new MaskingFilter())))
            {
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                ChatMessage sent = service.SendAsync(Zone, "bad").GetAwaiter().GetResult();

                Assert.AreEqual("{\"text\":\"***\"}", socket.Writes[0].ContentJson);
                Assert.AreEqual("***", sent.Text);
            }
        }

        /// <summary>The acknowledgement does not suppress the authoritative echoed content.</summary>
        [Test]
        public void Send_EchoCarriesServerMaskedText()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                var received = new List<ChatMessage>();
                service.MessageReceived += received.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                ChatMessage sent = service.SendAsync(Zone, "bad").GetAwaiter().GetResult();
                socket.RaiseMessage(Message(Id(Zone), sent.MessageId, "{\"text\":\"***\",\"game\":\"cuvara\"}"));

                Assert.AreEqual("bad", sent.Text);
                Assert.AreEqual(1, received.Count);
                Assert.AreEqual("***", received[0].Text);
            }
        }

        /// <summary>Incoming messages map by id and duplicates are raised only once.</summary>
        [Test]
        public void Incoming_MapsMessage_AndDeduplicates()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                var received = new List<ChatMessage>();
                service.MessageReceived += received.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                var incoming = Message(Id(Zone), "m-1", "{\"text\":\"hello\",\"game\":\"cuvara\"}");
                socket.RaiseMessage(incoming);
                socket.RaiseMessage(incoming);

                Assert.AreEqual(1, received.Count);
                Assert.AreEqual(Zone, received[0].Channel);
                Assert.AreEqual("m-1", received[0].MessageId);
                Assert.AreEqual("other", received[0].SenderUserId);
                Assert.AreEqual("other-name", received[0].SenderUsername);
                Assert.AreEqual("hello", received[0].Text);
                Assert.AreEqual(Created, received[0].CreatedAtUtc);
            }
        }

        /// <summary>Messages from another game, unknown channels and malformed content are dropped without marking the id seen.</summary>
        [Test]
        public void Incoming_DropsUnrelatedAndInvalidMessages()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                var received = new List<ChatMessage>();
                service.MessageReceived += received.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                socket.RaiseMessage(Message(Id(Zone), "m-1", "{\"text\":\"wrong\",\"game\":\"other-game\"}"));
                socket.RaiseMessage(Message("unknown", "m-1", "{\"text\":\"unknown\"}"));
                socket.RaiseMessage(Message(Id(Zone), "m-1", "not json"));
                socket.RaiseMessage(Message(Id(Zone), "m-1", "{\"text\":123}"));
                socket.RaiseMessage(Message(Id(Zone), "m-1", "{\"text\":\"wrong game type\",\"game\":null}"));
                Assert.IsEmpty(received);

                socket.RaiseMessage(Message(Id(Zone), "m-1", "{\"text\":\"legacy without game\"}"));
                Assert.AreEqual(1, received.Count);
            }
        }

        /// <summary>The deduplication window is bounded to the latest 1024 ids.</summary>
        [Test]
        public void Incoming_DedupeWindowIsBounded()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                int count = 0;
                service.MessageReceived += _ => count++;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                for (int i = 0; i < 1025; i++) socket.RaiseMessage(Message(Id(Zone), "m-" + i));
                socket.RaiseMessage(Message(Id(Zone), "m-1024"));
                socket.RaiseMessage(Message(Id(Zone), "m-0"));
                Assert.AreEqual(1026, count);
            }
        }

        /// <summary>History uses the returned channel id, descending time order, game filtering and bounded limits.</summary>
        [TestCase(-1, 1)]
        [TestCase(25, 25)]
        [TestCase(101, 100)]
        public void History_MapsNewestFirst_AndClampsLimit(int requested, int expected)
        {
            var socket = Socket();
            var api = new FakeSocialApi();
            api.OnHistory = (id, limit, forward, cursor) => new SocialMessagePage(new[]
            {
                Message(id, "older", created: Created.AddMinutes(-1)),
                Message(id, "newer", "{\"text\":\"newest\",\"game\":\"cuvara\"}"),
                Message(id, "other-game", "{\"text\":\"drop\",\"game\":\"another\"}"),
                Message("unknown", "wrong-channel")
            }, "next-cursor");
            using (var service = Service(socket, api))
            {
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                IReadOnlyList<ChatMessage> history = service.GetHistoryAsync(Zone, requested).GetAwaiter().GetResult();

                Assert.AreEqual(1, api.HistoryCalls.Count);
                Assert.AreEqual(Id(Zone), api.HistoryCalls[0].ChannelId);
                Assert.AreEqual(expected, api.HistoryCalls[0].Limit);
                Assert.IsFalse(api.HistoryCalls[0].Forward);
                Assert.AreEqual(string.Empty, api.HistoryCalls[0].Cursor);
                Assert.AreEqual(Math.Min(2, expected), history.Count);
                Assert.AreEqual("newer", history[0].MessageId);
                if (expected > 1) Assert.AreEqual("older", history[1].MessageId);
                Assert.AreEqual(Zone, history[0].Channel);
                Assert.AreEqual("newest", history[0].Text);
            }
        }

        /// <summary>A same-game whisper nudge joins its sender and surfaces the latest stored message only once.</summary>
        [Test]
        public void WhisperNotification_AutoJoins_ReadsLatest_AndDeduplicatesEcho()
        {
            var socket = Socket();
            var api = new FakeSocialApi();
            var whisper = ChatChannelId.Whisper("other");
            socket.OnJoin = (target, type) => new SocialChannel("rewritten-channel", "w.hash", string.Empty);
            api.OnHistory = (id, limit, forward, cursor) => new SocialMessagePage(new[] { Message(id, "whisper-message") }, string.Empty);
            using (var service = Service(socket, api))
            {
                var received = new List<ChatMessage>();
                service.MessageReceived += received.Add;
                SocialNotification nudge = FakeSocialSocket.Notification(2001, "{\"game\":\"cuvara\",\"kind\":\"whisper\",\"from\":\"other\"}");
                socket.RaiseNotification(nudge);
                socket.RaiseNotification(nudge);
                socket.RaiseMessage(Message("rewritten-channel", "whisper-message"));

                Assert.AreEqual(1, socket.CountCalls("Join:whisper.other"));
                Assert.AreEqual(2, api.HistoryCalls.Count);
                Assert.AreEqual(1, api.HistoryCalls[0].Limit);
                Assert.AreEqual("rewritten-channel", api.HistoryCalls[0].ChannelId);
                Assert.AreEqual(1, received.Count);
                Assert.AreEqual(whisper, received[0].Channel);
                Assert.AreEqual("hello", received[0].Text);
            }
        }

        /// <summary>Foreign, invalid and unrelated nudges cannot join channels.</summary>
        [TestCase(2001, "{\"game\":\"other\",\"kind\":\"whisper\",\"from\":\"other\"}")]
        [TestCase(2001, "{\"kind\":\"whisper\",\"from\":\"other\"}")]
        [TestCase(2001, "{\"game\":\"cuvara\",\"kind\":\"whisper\"}")]
        [TestCase(2001, "{\"game\":\"cuvara\",\"kind\":\"wrong\",\"from\":\"other\"}")]
        [TestCase(2001, "invalid")]
        [TestCase(1101, "{\"game\":\"cuvara\",\"kind\":\"whisper\",\"from\":\"other\"}")]
        public void WhisperNotification_DropsInvalidNudges(int code, string content)
        {
            var socket = Socket();
            var api = new FakeSocialApi();
            using (var service = Service(socket, api))
            {
                socket.RaiseNotification(FakeSocialSocket.Notification(code, content));
                Assert.IsEmpty(socket.Calls);
                Assert.IsEmpty(api.HistoryCalls);
            }
        }

        /// <summary>Auto-join can be disabled and options are copied on construction.</summary>
        [Test]
        public void WhisperNotification_AutoJoinCanBeDisabled()
        {
            var socket = Socket();
            var options = new NakamaChatOptions { AutoJoinWhispers = false };
            using (var service = Service(socket, options: options))
            {
                options.AutoJoinWhispers = true;
                socket.RaiseNotification(FakeSocialSocket.Notification(2001, "{\"game\":\"cuvara\",\"kind\":\"whisper\",\"from\":\"other\"}"));
                Assert.IsEmpty(socket.Calls);
            }
        }

        /// <summary>Reconnect rejoins every prior channel and replaces obsolete transport ids.</summary>
        [Test]
        public void Reconnect_RejoinsAllChannels_WithFreshIds()
        {
            var socket = Socket();
            int next = 0;
            socket.OnJoin = (target, type) => new SocialChannel("channel-" + ++next, target, string.Empty);
            using (var service = Service(socket))
            {
                var party = ChatChannelId.Party("cuvara", "party-1");
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                service.JoinAsync(party).GetAwaiter().GetResult();
                socket.Drop();
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();
                service.SendAsync(Zone, "after reconnect").GetAwaiter().GetResult();
                service.SendAsync(party, "party reconnect").GetAwaiter().GetResult();

                Assert.AreEqual(2, socket.CountCalls("Join:" + Zone.Target));
                Assert.AreEqual(2, socket.CountCalls("Join:" + party.Target));
                Assert.AreNotEqual("channel-1", socket.Writes[0].ChannelId);
                Assert.AreNotEqual("channel-2", socket.Writes[1].ChannelId);
                var received = new List<ChatMessage>();
                service.MessageReceived += received.Add;
                socket.RaiseMessage(Message("channel-1", "stale"));
                socket.RaiseMessage(Message(socket.Writes[0].ChannelId, "fresh"));
                Assert.AreEqual(1, received.Count);
                Assert.AreEqual(Zone, received[0].Channel);
            }
        }

        /// <summary>The first connection does not issue rejoin calls.</summary>
        [Test]
        public void InitialConnect_DoesNotRejoin()
        {
            var socket = new FakeSocialSocket();
            using (var service = Service(socket))
            {
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();
                Assert.AreEqual(0, socket.CountCalls("Join:"));
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                Assert.AreEqual(1, socket.CountCalls("Join:"));
            }
        }

        /// <summary>A server refusal during reconnect removes that channel and raises a leave.</summary>
        [Test]
        public void Reconnect_RefusedChannel_RaisesLeft_AndContinues()
        {
            var socket = Socket();
            var guild = ChatChannelId.Guild("guild-1");
            using (var service = Service(socket))
            {
                var left = new List<ChatChannelId>();
                service.ChannelLeft += left.Add;
                service.JoinAsync(guild).GetAwaiter().GetResult();
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                socket.OnJoin = (target, type) => target == guild.Target
                    ? throw new SocialTransportException(7, "chat: not permitted")
                    : new SocialChannel("new-zone", target, string.Empty);
                socket.Drop();
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();

                CollectionAssert.AreEqual(new[] { guild }, left);
                CollectionAssert.AreEquivalent(new[] { Zone }, service.JoinedChannels);
                Assert.AreEqual(2, socket.CountCalls("Join:" + Zone.Target));
            }
        }

        /// <summary>A non-refusal rejoin failure is retried with a doubling delay and then recovers.</summary>
        [Test]
        public void Reconnect_TransientFailure_RetriesWithBackoff_AndRecovers()
        {
            var socket = Socket();
            var waits = new List<TimeSpan>();
            var options = new NakamaChatOptions { RejoinAttempts = 4, RejoinRetryDelay = TimeSpan.FromSeconds(1) };
            using (var service = Service(socket, options: options, delay: Record(waits)))
            {
                var left = new List<ChatChannelId>();
                service.ChannelLeft += left.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                int failures = 2;
                socket.OnJoin = (target, type) => failures-- > 0
                    ? throw new SocialTransportException(SocialTransportException.NotConnectedCode, "socket busy")
                    : new SocialChannel("fresh", target, string.Empty);
                socket.Drop();
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();

                CollectionAssert.AreEqual(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) }, waits);
                Assert.AreEqual(4, socket.CountCalls("Join:" + Zone.Target));
                Assert.IsEmpty(left);
                service.SendAsync(Zone, "after retries").GetAwaiter().GetResult();
                Assert.AreEqual("fresh", socket.Writes[0].ChannelId);
            }
        }

        /// <summary>A channel that still fails after the last attempt leaves, so none stays pending with a null id.</summary>
        [TestCase(typeof(SocialTransportException))]
        [TestCase(typeof(InvalidOperationException))]
        public void Reconnect_TransientFailure_Exhausted_RaisesLeft(Type failure)
        {
            var socket = Socket();
            var waits = new List<TimeSpan>();
            var options = new NakamaChatOptions { RejoinAttempts = 3, RejoinRetryDelay = TimeSpan.FromSeconds(1) };
            using (var service = Service(socket, options: options, delay: Record(waits)))
            {
                var left = new List<ChatChannelId>();
                service.ChannelLeft += left.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                socket.OnJoin = (target, type) => failure == typeof(InvalidOperationException)
                    ? throw new InvalidOperationException("boom")
                    : throw new SocialTransportException(4, "timeout");
                UnobservedFailures(() =>
                {
                    socket.Drop();
                    socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();
                }, out List<Exception> unobserved);

                Assert.IsEmpty(unobserved);
                Assert.AreEqual(2, waits.Count);
                Assert.AreEqual(4, socket.CountCalls("Join:" + Zone.Target));
                CollectionAssert.AreEqual(new[] { Zone }, left);
                Assert.IsEmpty(service.JoinedChannels);
                var error = Assert.Throws<SocialException>(() => service.SendAsync(Zone, "late").GetAwaiter().GetResult());
                Assert.AreEqual(SocialErrorCode.InvalidArgument, error.Code);
            }
        }

        /// <summary>A refusal never retries, even with attempts left.</summary>
        [Test]
        public void Reconnect_Refusal_DoesNotRetry()
        {
            var socket = Socket();
            var waits = new List<TimeSpan>();
            using (var service = Service(socket, delay: Record(waits)))
            {
                var left = new List<ChatChannelId>();
                service.ChannelLeft += left.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                socket.OnJoin = (target, type) => throw new SocialTransportException(7, "chat: not permitted");
                socket.Drop();
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();

                Assert.IsEmpty(waits);
                CollectionAssert.AreEqual(new[] { Zone }, left);
            }
        }

        /// <summary>A link that drops during the retry wait ends that retry; the next reconnect rejoins once.</summary>
        [Test]
        public void Reconnect_DropDuringRetryWait_StopsRetry_AndNextReconnectRejoins()
        {
            var socket = Socket();
            int waits = 0;
            Func<TimeSpan, CancellationToken, Cysharp.Threading.Tasks.UniTask> delay = (wait, token) =>
            {
                waits++;
                socket.Drop();
                return Cysharp.Threading.Tasks.UniTask.CompletedTask;
            };
            using (var service = Service(socket, delay: delay))
            {
                var left = new List<ChatChannelId>();
                service.ChannelLeft += left.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                socket.OnJoin = (target, type) => throw new SocialTransportException(SocialTransportException.NotConnectedCode, "busy");
                socket.Drop();
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();
                Assert.AreEqual(1, waits);
                Assert.AreEqual(2, socket.CountCalls("Join:" + Zone.Target));

                socket.OnJoin = (target, type) => new SocialChannel("again", target, string.Empty);
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();
                service.SendAsync(Zone, "recovered").GetAwaiter().GetResult();
                Assert.AreEqual("again", socket.Writes[0].ChannelId);
                Assert.IsEmpty(left);
            }
        }

        /// <summary>A failed whisper join or history read is dropped without an unobserved task exception.</summary>
        [TestCase("join")]
        [TestCase("history")]
        public void WhisperNotification_Failure_DoesNotEscape(string failing)
        {
            var socket = Socket();
            var api = new FakeSocialApi();
            if (failing == "join") socket.OnJoin = (target, type) => throw new SocialTransportException(7, "chat: muted");
            else api.OnHistory = (id, limit, forward, cursor) => throw new SocialTransportException(4, "timeout");
            using (var service = Service(socket, api))
            {
                var received = new List<ChatMessage>();
                service.MessageReceived += received.Add;
                UnobservedFailures(() => socket.RaiseNotification(FakeSocialSocket.Notification(2001,
                    "{\"game\":\"cuvara\",\"kind\":\"whisper\",\"from\":\"other\"}")), out List<Exception> unobserved);

                Assert.IsEmpty(unobserved);
                Assert.IsEmpty(received);
            }
        }

        /// <summary>Rejects invalid rejoin options.</summary>
        [Test]
        public void Options_RejectNonPositiveRejoinValues()
        {
            var options = new NakamaChatOptions();
            Assert.Throws<ArgumentOutOfRangeException>(() => options.RejoinAttempts = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => options.RejoinRetryDelay = TimeSpan.Zero);
        }

        /// <summary>Channel snapshots are detached and a disconnected leave prevents later rejoin.</summary>
        [Test]
        public void Leave_Disconnected_RemovesRejoinIntent_AndRaisesOnce()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                var left = new List<ChatChannelId>();
                service.ChannelLeft += left.Add;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                IReadOnlyCollection<ChatChannelId> snapshot = service.JoinedChannels;
                socket.Drop();
                service.LeaveAsync(Zone).GetAwaiter().GetResult();
                service.LeaveAsync(Zone).GetAwaiter().GetResult();
                socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();

                CollectionAssert.AreEqual(new[] { Zone }, snapshot);
                Assert.IsEmpty(service.JoinedChannels);
                CollectionAssert.AreEqual(new[] { Zone }, left);
                Assert.AreEqual(1, socket.CountCalls("Join:"));
                Assert.AreEqual(0, socket.CountCalls("Leave:"));
            }
        }

        /// <summary>An explicit leave raises the channel and drops later traffic.</summary>
        [Test]
        public void Leave_RemovesMapping_AndRaisesLeft()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                var left = new List<ChatChannelId>();
                int messages = 0;
                service.ChannelLeft += left.Add;
                service.MessageReceived += _ => messages++;
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                service.LeaveAsync(Zone).GetAwaiter().GetResult();
                socket.RaiseMessage(Message(Id(Zone), "after-leave"));

                CollectionAssert.AreEqual(new[] { Zone }, left);
                Assert.AreEqual(1, socket.CountCalls("Leave:"));
                Assert.AreEqual(0, messages);
                Assert.IsEmpty(service.JoinedChannels);
            }
        }

        /// <summary>Every public transport path maps the server's muted refusal.</summary>
        [TestCase("join")]
        [TestCase("send")]
        [TestCase("history")]
        public void Transport_MutedRefusal_MapsToMuted(string operation)
        {
            var socket = Socket();
            var api = new FakeSocialApi();
            using (var service = Service(socket, api))
            {
                if (operation != "join") service.JoinAsync(Zone).GetAwaiter().GetResult();
                socket.OnJoin = (target, type) => throw new SocialTransportException(7, "chat: you are muted");
                socket.OnWrite = (id, json) => throw new SocialTransportException(7, "chat: you are muted");
                api.OnHistory = (id, limit, forward, cursor) => throw new SocialTransportException(7, "chat: you are muted");
                SocialException error = Assert.Throws<SocialException>(() =>
                {
                    if (operation == "join") service.JoinAsync(Zone).GetAwaiter().GetResult();
                    else if (operation == "send") service.SendAsync(Zone, "hello").GetAwaiter().GetResult();
                    else service.GetHistoryAsync(Zone, 1).GetAwaiter().GetResult();
                });

                Assert.AreEqual(SocialErrorCode.Muted, error.Code);
                Assert.IsInstanceOf<SocialTransportException>(error.InnerException);
            }
        }

        /// <summary>A leave maps a transport failure and keeps the channel membership for retry.</summary>
        [Test]
        public void Leave_TransportFailure_IsMapped()
        {
            var socket = Socket();
            using (var service = Service(socket))
            {
                service.JoinAsync(Zone).GetAwaiter().GetResult();
                socket.IsConnected = false;
                SocialException error = Assert.Throws<SocialException>(() => service.LeaveAsync(Zone).GetAwaiter().GetResult());

                Assert.AreEqual(SocialErrorCode.NotConnected, error.Code);
                Assert.IsInstanceOf<SocialTransportException>(error.InnerException);
                CollectionAssert.AreEqual(new[] { Zone }, service.JoinedChannels);
            }
        }

        /// <summary>Disposal prevents socket pushes and reconnect work.</summary>
        [Test]
        public void Dispose_UnsubscribesAndClearsState()
        {
            var socket = Socket();
            var service = Service(socket);
            int messages = 0;
            service.MessageReceived += _ => messages++;
            service.JoinAsync(Zone).GetAwaiter().GetResult();
            service.Dispose();
            service.Dispose();
            socket.RaiseMessage(Message(Id(Zone), "disposed"));
            socket.RaiseNotification(FakeSocialSocket.Notification(2001, "{\"game\":\"cuvara\",\"kind\":\"whisper\",\"from\":\"other\"}"));
            socket.Drop();
            socket.ConnectAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreEqual(0, messages);
            Assert.IsEmpty(service.JoinedChannels);
            Assert.AreEqual(1, socket.CountCalls("Join:"));
        }

        private static FakeSocialSocket Socket() => new FakeSocialSocket { IsConnected = true };

        private static NakamaChatService Service(FakeSocialSocket socket, FakeSocialApi api = null,
            ChatSendGuard guard = null, NakamaChatOptions options = null,
            Func<TimeSpan, CancellationToken, Cysharp.Threading.Tasks.UniTask> delay = null) =>
            new NakamaChatService(socket, api ?? new FakeSocialApi(), new SocialSessionInfo("cuvara", "local-user"), guard, options,
                delay ?? ((wait, token) => Cysharp.Threading.Tasks.UniTask.CompletedTask));

        private static Func<TimeSpan, CancellationToken, Cysharp.Threading.Tasks.UniTask> Record(List<TimeSpan> waits) =>
            (wait, token) =>
            {
                waits.Add(wait);
                return Cysharp.Threading.Tasks.UniTask.CompletedTask;
            };

        // Forgotten tasks publish their exceptions here; a clean service publishes none.
        private static void UnobservedFailures(Action action, out List<Exception> unobserved)
        {
            var seen = new List<Exception>();
            Action<Exception> handler = seen.Add;
            Cysharp.Threading.Tasks.UniTaskScheduler.UnobservedTaskException += handler;
            try { action(); }
            finally { Cysharp.Threading.Tasks.UniTaskScheduler.UnobservedTaskException -= handler; }
            unobserved = seen;
        }

        private static string Id(ChatChannelId channel) => "ch-" + channel.Target;

        private static SocialChannelMessage Message(string id, string messageId,
            string content = "{\"text\":\"hello\",\"game\":\"cuvara\"}", DateTime? created = null) =>
            new SocialChannelMessage(id, messageId, "other", "other-name", content, created ?? Created, "ignored-room-name", string.Empty);

        private static ChatChannelId Channel(ChatChannelKind kind)
        {
            switch (kind)
            {
                case ChatChannelKind.Zone: return Zone;
                case ChatChannelKind.Party: return ChatChannelId.Party("cuvara", "party-1");
                case ChatChannelKind.Guild: return ChatChannelId.Guild("guild-1");
                default: return ChatChannelId.Whisper("other");
            }
        }

        private sealed class RejectingFilter : IChatFilter
        {
            /// <summary>Refuses any text.</summary>
            public ChatFilterResult Filter(string text) => new ChatFilterResult(ChatFilterVerdict.Rejected, null);
        }

        private sealed class MaskingFilter : IChatFilter
        {
            /// <summary>Masks the whole input while preserving its length.</summary>
            public ChatFilterResult Filter(string text) => new ChatFilterResult(ChatFilterVerdict.Masked, new string('*', text.Length));
        }
    }
}
