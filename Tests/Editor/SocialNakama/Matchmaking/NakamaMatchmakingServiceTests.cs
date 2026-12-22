using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cuvara.Netcode.Social;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.Social.Nakama.Tests.Editor.Matchmaking
{
    /// <summary>Verifies matchmaker requests, authoritative notifications and event ordering.</summary>
    public sealed class NakamaMatchmakingServiceTests
    {
        private const string MatchId = "0123456789abcdef0123456789abcdef";
        private const string ContentId = "dungeon-01";
        private static readonly DateTime Now = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

        /// <summary>Only the content property is supplied, and ticket state precedes the event.</summary>
        [UnityTest]
        public IEnumerator Queue_SendsOnlyContent_AndMovesToQueued() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                var states = new List<MatchmakingState>();
                service.StateChanged += state =>
                {
                    states.Add(state);
                    Assert.AreEqual(MatchmakingState.Queued, service.State);
                    Assert.AreEqual("ticket-1", service.CurrentTicket.TicketId);
                };
                MatchmakingTicket ticket = await service.QueueAsync(ContentId);

                Assert.AreSame(ticket, service.CurrentTicket);
                Assert.AreEqual(ContentId, ticket.ContentId);
                Assert.AreEqual(Now, ticket.QueuedAtUtc);
                Assert.AreEqual(1, socket.MatchmakerRequests.Count);
                SocialMatchmakerRequest request = socket.MatchmakerRequests[0];
                Assert.AreEqual("*", request.Query);
                Assert.AreEqual(2, request.MinCount);
                Assert.AreEqual(2, request.MaxCount);
                Assert.AreEqual(1, request.StringProperties.Count);
                Assert.AreEqual(ContentId, request.StringProperties["content"]);
                Assert.AreEqual(0, request.NumericProperties.Count);
                CollectionAssert.AreEqual(new[] { MatchmakingState.Queued }, states);
            }
        });

        /// <summary>A queued match uses the notification id and UTC Unix-second expiry.</summary>
        [UnityTest]
        public IEnumerator MatchFound_MapsGatewayPartyId_Content_Expiry_AndEventOrder() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                await service.QueueAsync(ContentId);
                var order = new List<string>();
                MatchFound found = null;
                service.StateChanged += state => order.Add("state:" + state);
                service.MatchFound += value =>
                {
                    found = value;
                    order.Add("found");
                    Assert.AreEqual(MatchmakingState.Matched, service.State);
                    Assert.IsNull(service.CurrentTicket);
                };
                socket.RaiseNotification(Found());

                CollectionAssert.AreEqual(new[] { "state:Matched", "found" }, order);
                Assert.AreEqual(MatchId, found.MatchId);
                Assert.AreEqual("m:" + MatchId, found.PartyIdForEnterWorld);
                Assert.AreEqual(ContentId, found.ContentId);
                Assert.AreEqual(Now.AddMinutes(2), found.ExpiresAtUtc);
                Assert.AreEqual(DateTimeKind.Utc, found.ExpiresAtUtc.Kind);
            }
        });

        /// <summary>Party members receive a match while idle and ignore a conflicting party_id.</summary>
        [TestCase(null)]
        [TestCase("m:wrong-match")]
        [TestCase("storage-party")]
        public void MatchFound_WhileIdle_TrustsMatchIdInsteadOfPartyId(string partyId)
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                MatchFound found = null;
                service.MatchFound += value => found = value;
                socket.RaiseNotification(Found(partyId: partyId));
                Assert.AreEqual("m:" + MatchId, found.PartyIdForEnterWorld);
                Assert.AreEqual(MatchmakingState.Matched, service.State);
                Assert.IsNull(service.CurrentTicket);
                Assert.AreEqual(0, socket.MatchmakerRequests.Count);
            }
        }

        /// <summary>A notification scoped to a different game has no effect.</summary>
        [UnityTest]
        public IEnumerator Notifications_OfAnotherGame_AreDropped() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                MatchmakingTicket ticket = await service.QueueAsync(ContentId);
                int events = 0;
                service.StateChanged += _ => events++;
                service.MatchFound += _ => events++;
                service.TicketTimedOut += _ => events++;
                service.MatchCancelled += _ => events++;
                socket.RaiseNotification(Found(game: "other"));
                socket.RaiseNotification(Notification(SocialNotificationCodes.MatchmakerTimeout,
                    "{\"game\":\"other\",\"kind\":\"matchmaker_timeout\",\"ticket\":\"ticket-1\",\"reason\":\"expired\"}"));
                socket.RaiseNotification(Notification(SocialNotificationCodes.MatchCancelled,
                    "{\"game\":\"other\",\"kind\":\"match_cancelled\",\"reason\":\"party_changed\"}"));
                Assert.AreSame(ticket, service.CurrentTicket);
                Assert.AreEqual(MatchmakingState.Queued, service.State);
                Assert.AreEqual(0, events);
            }
        });

        /// <summary>Stale timeouts are ignored and current timeouts clear state before both events.</summary>
        [UnityTest]
        public IEnumerator Timeout_CurrentTicket_ClearsStateBeforeEvents_AndIgnoresStale() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                MatchmakingTicket ticket = await service.QueueAsync(ContentId);
                var order = new List<string>();
                MatchmakerTimeout received = null;
                service.StateChanged += state =>
                {
                    order.Add("state:" + state);
                    Assert.AreEqual(MatchmakingState.Idle, service.State);
                    Assert.IsNull(service.CurrentTicket);
                };
                service.TicketTimedOut += timeout =>
                {
                    received = timeout;
                    order.Add("timeout");
                    Assert.AreEqual(MatchmakingState.Idle, service.State);
                    Assert.IsNull(service.CurrentTicket);
                };

                socket.RaiseNotification(TimedOut("stale", MatchTimeoutReasons.Expired));
                Assert.AreSame(ticket, service.CurrentTicket);
                Assert.AreEqual(0, order.Count);
                socket.RaiseNotification(TimedOut(ticket.TicketId, MatchTimeoutReasons.PartyChanged));
                CollectionAssert.AreEqual(new[] { "state:Idle", "timeout" }, order);
                Assert.AreSame(ticket, received.Ticket);
                Assert.AreEqual(MatchTimeoutReasons.PartyChanged, received.Reason);
                socket.RaiseNotification(TimedOut(ticket.TicketId, MatchTimeoutReasons.Expired));
                Assert.AreEqual(2, order.Count);
            }
        });

        /// <summary>Server cancellation clears queued state before StateChanged and MatchCancelled.</summary>
        [UnityTest]
        public IEnumerator ServerCancelled_Queued_ClearsStateBeforeEvents() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                await service.QueueAsync(ContentId);
                AssertServerCancel(service, socket, MatchCancelReasons.PartyChanged);
            }
        });

        /// <summary>Server cancellation also clears matched state; idle duplicates have no effect.</summary>
        [TestCase(MatchCancelReasons.TicketGone)]
        [TestCase(MatchCancelReasons.Conflict)]
        public void ServerCancelled_Matched_ClearsStateBeforeEvents(string reason)
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                socket.RaiseNotification(Found());
                AssertServerCancel(service, socket, reason);
            }
        }

        /// <summary>A player's own cancel sends Remove with the exact ticket and no cancellation event.</summary>
        [UnityTest]
        public IEnumerator OwnCancel_RemovesTicket_WithoutMatchCancelled() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                MatchmakingTicket ticket = await service.QueueAsync(ContentId);
                int cancelled = 0;
                var states = new List<MatchmakingState>();
                service.MatchCancelled += _ => cancelled++;
                service.StateChanged += states.Add;
                await service.CancelAsync();
                Assert.AreEqual(MatchmakingState.Idle, service.State);
                Assert.IsNull(service.CurrentTicket);
                Assert.AreEqual(1, socket.CountCalls("Remove:" + ticket.TicketId));
                Assert.AreEqual(0, cancelled);
                CollectionAssert.AreEqual(new[] { MatchmakingState.Idle }, states);
                await service.CancelAsync();
                Assert.AreEqual(1, socket.CountCalls("Remove:"));
            }
        });

        /// <summary>Cancelling without an open ticket makes no socket call or state event.</summary>
        [UnityTest]
        public IEnumerator Cancel_WithoutTicket_DoesNothing() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                int changes = 0;
                service.StateChanged += _ => changes++;
                await service.CancelAsync();
                Assert.AreEqual(0, socket.Calls.Count);
                Assert.AreEqual(0, changes);
            }
        });

        /// <summary>A disconnected or missing server ticket clears local state without a server-cancel event.</summary>
        [UnityTest]
        public IEnumerator Cancel_TicketGoneOrNotConnected_StillBecomesIdle() => UniTask.ToCoroutine(async () =>
        {
            foreach (int code in new[] { 5, SocialTransportException.NotConnectedCode })
            {
                var socket = ConnectedSocket();
                using (var service = NewService(socket))
                {
                    await service.QueueAsync(ContentId);
                    int cancelled = 0;
                    service.MatchCancelled += _ => cancelled++;
                    socket.OnRemoveMatchmaker = _ => throw new SocialTransportException(code, "gone");
                    await service.CancelAsync();
                    Assert.AreEqual(MatchmakingState.Idle, service.State);
                    Assert.IsNull(service.CurrentTicket);
                    Assert.AreEqual(0, cancelled);
                }
            }
        });

        /// <summary>Other removal failures are mapped and keep the current ticket available to retry.</summary>
        [UnityTest]
        public IEnumerator Cancel_OtherFailure_KeepsTicket() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                MatchmakingTicket ticket = await service.QueueAsync(ContentId);
                socket.OnRemoveMatchmaker = _ => throw new SocialTransportException(9, "refused");
                await ExpectSocialError(() => service.CancelAsync(), SocialErrorCode.Refused);
                Assert.AreSame(ticket, service.CurrentTicket);
                Assert.AreEqual(MatchmakingState.Queued, service.State);
            }
        });

        /// <summary>Nakama's native matched id and token never alter either idle or queued state.</summary>
        [UnityTest]
        public IEnumerator NakamaMatchedMessage_IsIgnored() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                int found = 0;
                int changes = 0;
                service.MatchFound += _ => found++;
                service.StateChanged += _ => changes++;
                socket.RaiseMatched(new SocialMatchmakerMatched("ticket-1", "native-id", "native-token"));
                Assert.AreEqual(MatchmakingState.Idle, service.State);
                Assert.AreEqual(0, changes);
                MatchmakingTicket ticket = await service.QueueAsync(ContentId);
                socket.RaiseMatched(new SocialMatchmakerMatched(ticket.TicketId, "native-id", "native-token"));
                Assert.AreEqual(MatchmakingState.Queued, service.State);
                Assert.AreSame(ticket, service.CurrentTicket);
                Assert.AreEqual(0, found);
                Assert.AreEqual(1, changes);
            }
        });

        /// <summary>A reconnect after construction with a connected socket infers ticket_gone in order.</summary>
        [UnityTest]
        public IEnumerator Reconnect_WhileQueued_RaisesIdleThenTicketGone() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                await service.QueueAsync(ContentId);
                var order = new List<string>();
                service.StateChanged += state => order.Add("state:" + state);
                service.MatchCancelled += value =>
                {
                    order.Add(value.Reason);
                    Assert.AreEqual(MatchmakingState.Idle, service.State);
                    Assert.IsNull(service.CurrentTicket);
                };
                socket.Drop();
                Assert.AreEqual(MatchmakingState.Queued, service.State);
                await socket.ConnectAsync(CancellationToken.None);
                CollectionAssert.AreEqual(new[] { "state:Idle", MatchCancelReasons.TicketGone }, order);
                Assert.AreEqual(0, socket.CountCalls("Remove:"));
            }
        });

        /// <summary>The initial connection is not mistaken for a reconnect.</summary>
        [UnityTest]
        public IEnumerator InitialConnect_ThenReconnect_OnlyReconnectCancels() => UniTask.ToCoroutine(async () =>
        {
            var socket = new FakeSocialSocket();
            using (var service = NewService(socket))
            {
                var states = new List<MatchmakingState>();
                service.StateChanged += states.Add;
                await socket.ConnectAsync(CancellationToken.None);
                Assert.AreEqual(0, states.Count);
                await service.QueueAsync(ContentId);
                socket.Drop();
                await socket.ConnectAsync(CancellationToken.None);
                CollectionAssert.AreEqual(new[] { MatchmakingState.Queued, MatchmakingState.Idle }, states);
            }
        });

        /// <summary>Known server refusals are mapped and do not leave a phantom local ticket.</summary>
        [UnityTest]
        public IEnumerator Queue_MapsRefusals_AndRemainsIdle() => UniTask.ToCoroutine(async () =>
        {
            int[] codes = { 9, 9, 7, 3 };
            string[] messages = { "only the party leader can queue", "party already fills the content", "banned", "unknown content" };
            SocialErrorCode[] expected = { SocialErrorCode.Refused, SocialErrorCode.Refused, SocialErrorCode.Banned, SocialErrorCode.InvalidArgument };
            for (int i = 0; i < codes.Length; i++)
            {
                var socket = ConnectedSocket();
                int index = i;
                socket.OnAddMatchmaker = _ => throw new SocialTransportException(codes[index], messages[index]);
                using (var service = NewService(socket))
                {
                    await ExpectSocialError(async () => { await service.QueueAsync(ContentId); }, expected[i]);
                    Assert.AreEqual(MatchmakingState.Idle, service.State);
                    Assert.IsNull(service.CurrentTicket);
                    socket.OnAddMatchmaker = _ => "retry";
                    Assert.AreEqual("retry", (await service.QueueAsync(ContentId)).TicketId);
                }
            }
        });

        /// <summary>Empty content and a second queued request fail before another socket call.</summary>
        [UnityTest]
        public IEnumerator Queue_InvalidContent_AndAlreadyQueued_AreRejectedLocally() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                foreach (string invalid in new[] { null, string.Empty })
                    await ExpectSocialError(async () => { await service.QueueAsync(invalid); }, SocialErrorCode.InvalidArgument);
                Assert.AreEqual(0, socket.MatchmakerRequests.Count);
                await service.QueueAsync(ContentId);
                await ExpectSocialError(async () => { await service.QueueAsync(ContentId); }, SocialErrorCode.InvalidArgument);
                Assert.AreEqual(1, socket.MatchmakerRequests.Count);
            }
        });

        /// <summary>An unexpired match prevents requeue; expiry is lazy and emits only Idle.</summary>
        [UnityTest]
        public IEnumerator Matched_ExpiresOnStateRead_AndAllowsRequeue() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            DateTime now = Now;
            using (var service = new NakamaMatchmakingService(socket, Session(), () => now))
            {
                socket.RaiseNotification(Found());
                await ExpectSocialError(async () => { await service.QueueAsync(ContentId); }, SocialErrorCode.InvalidArgument);
                var states = new List<MatchmakingState>();
                int cancelled = 0;
                service.StateChanged += states.Add;
                service.MatchCancelled += _ => cancelled++;
                now = Now.AddMinutes(2);
                Assert.AreEqual(MatchmakingState.Matched, service.State);
                now = now.AddTicks(1);
                Assert.AreEqual(MatchmakingState.Idle, service.State);
                Assert.IsNull(service.CurrentTicket);
                Assert.AreEqual(MatchmakingState.Idle, service.State);
                Assert.AreEqual(0, cancelled);
                await service.QueueAsync(ContentId);
                CollectionAssert.AreEqual(new[] { MatchmakingState.Idle, MatchmakingState.Queued }, states);
            }
        });

        /// <summary>Requeue after expiry works without first reading State.</summary>
        [UnityTest]
        public IEnumerator Matched_ExpiresOnQueue_WithoutPriorStateRead() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            DateTime now = Now;
            using (var service = new NakamaMatchmakingService(socket, Session(), () => now))
            {
                socket.RaiseNotification(Found());
                var states = new List<MatchmakingState>();
                service.StateChanged += states.Add;
                now = Now.AddMinutes(3);
                await service.QueueAsync(ContentId);
                Assert.AreEqual(MatchmakingState.Queued, service.State);
                CollectionAssert.AreEqual(new[] { MatchmakingState.Idle, MatchmakingState.Queued }, states);
            }
        });

        /// <summary>A notification received inside Add cannot be overwritten by its later ticket reply.</summary>
        [UnityTest]
        public IEnumerator MatchFound_DuringQueueReply_IsPreserved() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                socket.OnAddMatchmaker = _ =>
                {
                    socket.RaiseNotification(Found());
                    return "ticket-1";
                };
                var states = new List<MatchmakingState>();
                service.StateChanged += states.Add;
                await service.QueueAsync(ContentId);
                Assert.AreEqual(MatchmakingState.Matched, service.State);
                Assert.IsNull(service.CurrentTicket);
                CollectionAssert.AreEqual(new[] { MatchmakingState.Matched }, states);
            }
        });

        /// <summary>A late remove reply cannot clear a match delivered while cancellation was in flight.</summary>
        [UnityTest]
        public IEnumerator MatchFound_DuringCancelReply_IsPreserved() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                await service.QueueAsync(ContentId);
                socket.OnRemoveMatchmaker = _ => socket.RaiseNotification(Found());
                await service.CancelAsync();
                Assert.AreEqual(MatchmakingState.Matched, service.State);
                Assert.IsNull(service.CurrentTicket);
            }
        });

        /// <summary>Disposal detaches all owned events and is idempotent.</summary>
        [UnityTest]
        public IEnumerator Dispose_DetachesSocketEvents() => UniTask.ToCoroutine(async () =>
        {
            var socket = ConnectedSocket();
            var service = NewService(socket);
            await service.QueueAsync(ContentId);
            int events = 0;
            service.StateChanged += _ => events++;
            service.MatchFound += _ => events++;
            service.MatchCancelled += _ => events++;
            service.Dispose();
            service.Dispose();
            socket.RaiseNotification(Found());
            socket.RaiseNotification(Cancelled(MatchCancelReasons.Conflict));
            socket.RaiseMatched(new SocialMatchmakerMatched("ticket-1", "native-id", "token"));
            await socket.ConnectAsync(CancellationToken.None);
            Assert.AreEqual(0, events);
            Assert.AreEqual(0, socket.CountCalls("Remove:"));
        });

        /// <summary>Malformed match payloads do not surface unusable gateway ids or dates.</summary>
        [TestCase("{\"game\":\"cuvara\",\"match_id\":\"\",\"content\":\"x\",\"expires_at\":1797941000}")]
        [TestCase("{\"game\":\"cuvara\",\"match_id\":\"m:wrong\",\"content\":\"x\",\"expires_at\":1797941000}")]
        [TestCase("{\"game\":\"cuvara\",\"match_id\":\"valid\",\"content\":\"\",\"expires_at\":1797941000}")]
        [TestCase("{\"game\":\"cuvara\",\"match_id\":\"valid\",\"content\":\"x\",\"expires_at\":\"1797941000\"}")]
        [TestCase("{\"game\":\"cuvara\",\"match_id\":\"valid\",\"content\":\"x\",\"expires_at\":1.5}")]
        [TestCase("{\"game\":\"cuvara\",\"match_id\":\"valid\",\"content\":\"x\",\"expires_at\":1e300}")]
        [TestCase("{\"game\":\"cuvara\",\"match_id\":\"valid\",\"content\":\"x\"}")]
        [TestCase("not JSON")]
        public void MatchFound_MalformedPayload_IsIgnored(string json)
        {
            var socket = ConnectedSocket();
            using (var service = NewService(socket))
            {
                int events = 0;
                service.MatchFound += _ => events++;
                service.StateChanged += _ => events++;
                socket.RaiseNotification(Notification(SocialNotificationCodes.MatchFound, json));
                Assert.AreEqual(MatchmakingState.Idle, service.State);
                Assert.AreEqual(0, events);
            }
        }

        private static void AssertServerCancel(NakamaMatchmakingService service, FakeSocialSocket socket, string reason)
        {
            var order = new List<string>();
            service.StateChanged += state =>
            {
                order.Add("state:" + state);
                Assert.AreEqual(MatchmakingState.Idle, service.State);
                Assert.IsNull(service.CurrentTicket);
            };
            service.MatchCancelled += cancelled =>
            {
                order.Add("cancel:" + cancelled.Reason);
                Assert.AreEqual(MatchmakingState.Idle, service.State);
                Assert.IsNull(service.CurrentTicket);
            };
            socket.RaiseNotification(Cancelled(reason));
            socket.RaiseNotification(Cancelled(reason));
            CollectionAssert.AreEqual(new[] { "state:Idle", "cancel:" + reason }, order);
        }

        private static async UniTask ExpectSocialError(Func<UniTask> action, SocialErrorCode expected)
        {
            try
            {
                await action();
                Assert.Fail("Expected a SocialException.");
            }
            catch (SocialException exception)
            {
                Assert.AreEqual(expected, exception.Code);
            }
        }

        private static FakeSocialSocket ConnectedSocket() =>
            new FakeSocialSocket { IsConnected = true, OnAddMatchmaker = _ => "ticket-1" };

        private static SocialSessionInfo Session() => new SocialSessionInfo("cuvara", "user-1");

        private static NakamaMatchmakingService NewService(FakeSocialSocket socket) =>
            new NakamaMatchmakingService(socket, Session(), () => Now);

        private static SocialNotification Notification(int code, string json) => FakeSocialSocket.Notification(code, json);

        private static SocialNotification Found(string game = "cuvara", string partyId = "m:" + MatchId)
        {
            string expires = new DateTimeOffset(Now.AddMinutes(2)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            string party = partyId == null ? string.Empty : ",\"party_id\":\"" + partyId + "\"";
            return Notification(SocialNotificationCodes.MatchFound,
                "{\"game\":\"" + game + "\",\"kind\":\"match_found\",\"match_id\":\"" + MatchId +
                "\",\"content\":\"" + ContentId + "\",\"expires_at\":" + expires + party + "}");
        }

        private static SocialNotification TimedOut(string ticket, string reason) =>
            Notification(SocialNotificationCodes.MatchmakerTimeout,
                "{\"game\":\"cuvara\",\"kind\":\"matchmaker_timeout\",\"ticket\":\"" + ticket + "\",\"reason\":\"" + reason + "\"}");

        private static SocialNotification Cancelled(string reason) =>
            Notification(SocialNotificationCodes.MatchCancelled,
                "{\"game\":\"cuvara\",\"kind\":\"match_cancelled\",\"reason\":\"" + reason + "\"}");
    }
}
