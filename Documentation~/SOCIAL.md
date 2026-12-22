# Social — chat, friends, guilds and matchmaking on Nakama

This page covers the social client of the package: what the assemblies are, how to set
them up, how each feature behaves, and the matchmaking flow that ends in the existing
enter-world call. The design is ADR-37 (`backend/docs/ARCHITECTURE-DECISIONS.md` in
rpg-mmo-server). The server contract is `backend/nakama/docs/API.md`, section "Social,
moderation and matchmaking (ADR-37)". Where this page and that contract disagree, the
contract wins.

## What is in the package

| Assembly | Folder | Compiled | Content |
|---|---|---|---|
| `Cuvara.Netcode.Social` | `Runtime/Social` | always | Transport-neutral interfaces and value types. No Nakama reference. |
| `Cuvara.Netcode.Social.Nakama.Core` | `Runtime/SocialNakama/Core` | always | The services, the connection owner and the transport seam (`ISocialSocket`, `ISocialApi`). SDK-free logic. |
| `Cuvara.Netcode.Social.Nakama` | `Runtime/SocialNakama/Sdk` | only when `com.heroiclabs.nakama-unity` is installed | The binding of the seam to the Nakama Unity SDK, and `NakamaSocial.Create`. |

The Sdk assembly has the define constraint `CUVARA_NETCODE_NAKAMA`. A `versionDefines`
entry sets it when the package `com.heroiclabs.nakama-unity` is installed in version
3.9.0 up to, not including, 4.0.0 (`[3.9.0,4.0.0)`). Without the SDK
that assembly is excluded and the rest of the package compiles unchanged. The Core
assembly never references the SDK, so the services can run on any `ISocialSocket` and
`ISocialApi` (the EditMode tests use fakes).

### Cuvara.Netcode.Social

- **Services.** `IChatService`, `IFriendsService`, `IGuildService` and
  `IMatchmakingService`. Every async member throws `SocialException` on failure and
  `OperationCanceledException` on cancellation, never both for one cause.
- **Errors.** `SocialException.Code` is a `SocialErrorCode`: `Unknown`, `NotConnected`,
  `RateLimited`, `InvalidArgument`, `Refused`, `Muted`, `Banned`, `NotFound`, `Timeout`.
- **Main thread.** Every event is raised on the Unity main thread through
  `SocialMainThread`. A call made on the main thread invokes inline. A call from another
  thread posts to the player loop. One throwing handler is logged and does not stop the
  next one.
- **Chat limits** (`ChatLimits`): message length at most 200 UTF-16 code units, mask
  character `*`, room name at most 64 UTF-8 bytes, rate 1 message per second, burst 5.
  The server enforces the same values.
- **`ChatSendGuard`** runs the client-side checks of one send in this order: empty, too
  long, filter, rate limit. The rate limit runs last, so a send the client refuses anyway
  never takes a token. A token is taken only when every earlier check passed. This order
  differs from the server hook order (mute and ban, rate limit, length, filter) on purpose.
  The guard returns a `ChatSendStatus` (`Ok`, `Empty`, `TooLong`, `Filtered`,
  `RateLimited`). `ChatSendGuard.ToException` maps a failed status to `SocialException`
  (`RateLimited`, or `InvalidArgument` for the other three).
- **`ChatSendRateLimiter`** is a thread-safe token bucket. The bucket starts full. The
  defaults (1 per second, burst 5) match the server limiter. A clock can be injected.
- **Filter seam.** `IChatFilter.Filter(text)` returns `Allowed`, `Masked` or `Rejected`.
  The default is `PassThroughChatFilter`. The client may bind the Shared.GameLogic
  `ChatHooks` filter here. It is advisory: the Nakama hook filters every send again. A
  masked text is used only when it has the same length as the input. Otherwise the guard
  sends the input and the server masks it.
- **`MatchIds`** builds and parses the match party id, prefix `m:`.
  `MatchFound.PartyIdForEnterWorld` is `m:<match id>`.

### Cuvara.Netcode.Social.Nakama.Core and .Nakama

- `NakamaSocialConnection` owns the socket lifecycle: connect, reconnect with backoff,
  close.
- `NakamaChatService`, `NakamaFriendsService`, `NakamaGuildService` and
  `NakamaMatchmakingService` implement the four interfaces.
- `NakamaSocial.Create(...)` (Sdk assembly) builds all of them and returns a
  `NakamaSocialClient`. It has no container dependency. Register its parts in whatever
  container the game uses.

## Setup

1. Install `com.heroiclabs.nakama-unity`. Version 3.9.0 is the one tested in the client,
   and the binding compiles only for 3.9.0 up to below 4.0.0.
   The package lists it under `x-optionalDependencies`. A project without it still
   compiles Netcode.
2. Authenticate with Nakama as the client does today (device or other auth). The session
   must carry the `game` session variable (ADR-33): the hooks read the game from it.
3. Create the SDK client and socket, then the social client:

```csharp
using Cuvara.Netcode.Social;
using Cuvara.Netcode.Social.Nakama;

// client: Nakama.IClient; session: Nakama.ISession from the existing login.
Nakama.ISocket socket = client.NewSocket();

NakamaSocialClient social = NakamaSocial.Create(
    client,
    socket,
    async ct => await sessionStore.GetValidSessionAsync(ct), // refreshes an expired session
    game: "cuvara",
    userId: session.UserId);

await social.Connection.ConnectAsync(destroyToken);
```

- **Session provider.** It returns a valid session and refreshes it when it has expired.
  The adapter calls it before every connect and every HTTP call (RPCs, chat history).
  It returns null only when the user is logged out: that is treated as unauthenticated.
- **One owner of the socket.** `NakamaSocial.Create` takes ownership of the connect and
  close of the `socket` you pass. Create the socket from the same client and do not open
  it anywhere else.
- **Options** (`NakamaSocialOptions`, all optional): `Socket` (appear online, connect
  timeout, language tag), `Reconnect`, `ChatGuard` (your filter and limiter) and `Chat`
  (`AutoJoinWhispers`, default true).
- **Dispose.** `await social.CloseAsync()` closes the socket for good, then
  `social.Dispose()` releases the services.

### Connect and reconnect

`Connection.ConnectAsync` opens the socket. A second concurrent connect call throws
`InvalidOperationException`. A failed first connect may be retried by calling it again.
When an open socket drops, the owner reconnects on its own with exponential backoff and
jitter. These defaults are **placeholders for integration, not design values**:

| Option | Default |
|---|---|
| `InitialDelay` | 1 s |
| `MaxDelay` (including jitter) | 30 s |
| `Multiplier` | 2 |
| `JitterFraction` | 0.2 |
| `MaxAttempts` | 10 |

States: `Disconnected`, `Connecting`, `Connected`, `Reconnecting`, `Closed`
(`StateChanged`). `Reconnected` is raised after a successful recovery, never after the
first connect. `ReconnectFailed` is raised once when the attempt budget runs out or the
server refuses permanently. A session that stays unauthenticated after the refresh stops
the retries at once, and so does any failure the socket reports as a permanent refusal
(gRPC 7 or 16). A ban that lands while the session token is still valid fails the
WebSocket handshake. The SDK gives that failure no typed status, so it may surface as
`NotConnected` and be retried until the attempt budget runs out, instead of stopping at
once; this is unverified until a running Nakama confirms it (ADR-37 section 9,
`UsersBanId`). `Closed` is final.

The services listen to the socket and resynchronise on their own after a reconnect: chat
rejoins its channels (a channel the server now refuses is reported through `ChannelLeft`;
a rejoin that fails for another reason is retried, see Chat), friends follow their friends
again, and matchmaking drops a queued ticket (see
Limitations).

## Chat

Channels are `ChatChannelId` values. The factories build the join targets of ADR-37:

| Kind | Factory | Join target |
|---|---|---|
| Zone | `ChatChannelId.Zone(game, mapId)` | `zone.<game>.<map_id>` |
| Party | `ChatChannelId.Party(game, partyId)` | `party.<game>.<party id>` (storage party id) |
| Guild | `ChatChannelId.Guild(groupId)` | the Nakama group id |
| Whisper | `ChatChannelId.Whisper(targetUserId)` | `whisper.<target user id>` |

`game`, `mapId` and `partyId` must not contain `.`, and a zone or party name is at most 64
UTF-8 bytes. A factory throws `ArgumentException` otherwise.

- **Join first.** `JoinAsync` before `SendAsync` or `GetHistoryAsync`. The server checks
  the join: game scope, party or guild membership, mute and ban. A refusal is
  `SocialErrorCode.Refused` and is deliberately the same for every cause, so rooms cannot
  be probed. The server also re-checks the channel on every send.
- **Whisper is a per-game room.** The client sends `whisper.<user id>` and the server
  rewrites it to a room named `w.<sha256(game|lo|hi)>`, so whispers never share history
  across games. A Nakama direct-message channel is always refused and the package never
  opens one. The client never builds a `w.` name. The target gets a non-persistent
  notification (code 2001, no text). With `AutoJoinWhispers` the service joins the
  sender's room and raises the latest message through `MessageReceived`.
- **Send.** `SendAsync(channel, text)` runs `ChatSendGuard` before anything leaves the
  device. A failed check throws `SocialException` (`RateLimited`, or `InvalidArgument`)
  and sends nothing. The call returns the message with the text you submitted: the
  acknowledgement carries no content. The text the server stored (masked if needed) arrives
  through `MessageReceived`. The server is authoritative: it checks mute and ban, rate limit, shape and length, and masks words
  from its own list with `*`, one per UTF-16 code unit. A text over 200 UTF-16 code units
  is refused, never truncated. The Nakama word list is the authoritative one; the client
  filter is only a preview.
- **History.** `GetHistoryAsync(channel, limit)` returns the newest messages first. The
  limit is clamped to 1 through 100. The server applies the join check to the history call.
- **Events.** `MessageReceived` for each message in a joined channel, `ChannelLeft` when a
  channel is left by `LeaveAsync` or by the server.
- **Rejoin after a reconnect.** The service rejoins every joined channel with fresh ids. A
  refusal (`InvalidArgument`, `Refused`, `Muted`, `Banned`, `NotFound`) drops the channel at
  once and raises `ChannelLeft`. Any other failure (`Unknown`, `Timeout`, `NotConnected`)
  is retried: `NakamaChatOptions.RejoinAttempts` attempts in total (default 3, placeholder)
  with a wait that starts at `RejoinRetryDelay` (default 2 s, placeholder) and doubles. When
  the last attempt fails the channel is dropped and `ChannelLeft` is raised, so a channel
  never stays pending with no id. While a channel waits, `SendAsync` throws `NotConnected`.
  A new drop of the socket ends the retry; the next reconnect starts a fresh one. The
  rejoin and the whisper auto-join run in the background: their errors are never thrown to
  a caller, and a failed whisper auto-join is dropped.
- **Errors.** A muted caller gets `SocialErrorCode.Muted`, a banned caller
  `SocialErrorCode.Banned` (ban wins over mute on the server). The server rate limit is
  `RateLimited`.

## Friends

`IFriendsService` is a client of the `friend_*` RPCs. Friendship is per game: it is a
server-written edge with state `invite_sent`, `invite_received`, `friend` or `blocked`.

- `ListAsync`, `AddAsync` (invites, or accepts a pending invite), `AcceptAsync`,
  `RemoveAsync` (cancels, declines, unfriends or unblocks), `BlockAsync`.
- `FriendChanged` is raised when the other user or the server changes an edge (from the
  `friend_request` and `friend_accepted` notifications).
- `PresenceChanged(userId, online)` follows the online status of friends over the socket.
  Status is per account: a friend shows online while playing any game on the stack. The
  server keeps only friend edges of the session game in a follow request.
- The direct Nakama friend APIs are refused by the server. Use only this service.

## Guilds

`IGuildService` is a client of the `guild_*` RPCs. A guild is a Nakama group created by
the server with the game in its metadata. One guild per player per game.

- `CreateAsync`, `InviteAsync` (leader or officer), `AcceptInviteAsync`, `LeaveAsync`,
  `KickAsync`, `PromoteAsync` (member to officer, officer to leader, which transfers the
  leadership), `DemoteAsync` (leader only), `ListAsync(namePrefix, limit, cursor)`,
  `GetAsync`, `GetMyGuildAsync`.
- There is no direct join. A player enters a guild by accepting an invite.
- `MyGuild` holds the last seen guild (null when none). `MyGuildChanged` is raised when it
  changes.
- A role the server refuses is `SocialErrorCode.Refused`. An unknown guild, or a guild of
  another game, is `NotFound`.
- Guild chat uses the guild's group id: `ChatChannelId.Guild(guildId)`.
- A list page can be shorter than the limit while the cursor is not empty: keep paging
  until the cursor is empty.

## Matchmaking and the ADR-37 flow

`IMatchmakingService` queues the local player for a content id (a map or dungeon of the
game's content). The server packs tickets by **players**, not by tickets, and hands the
winning group an id that the existing enter-world call turns into an instance. No
`wire.proto` change and no protocol version change is involved: `party_id` is an existing
string field and `m:<match id>` is a new value of it.

```
 leader or solo player                 Nakama                          gateway
        |  QueueAsync(content)          |                                 |
        |------------------------------>|  before-hook: leader or solo,   |
        |   MatchmakerAdd               |  server sets game, content,     |
        |                               |  party_size; ticket record      |
        |<--- ticket id ----------------|                                 |
        |        ... matchmaker processor packs tickets by players ...    |
        |<== match_found notification (every member, code 3701) ==|       |
        |   match_id, party_id "m:<id>", content, expires_at              |
        |  EnterWorldAsync(map_id = ContentId,                            |
        |                  party_id = "m:<id>") ----------------------->  |
        |                               |<--- match_get {game, match} ----|
        |                               |---- members, content ---------->|
        |<-------------------- {ServerAddr, JoinToken} -------------------|
```

1. **Queue.** Call `QueueAsync(contentId)`. Only a solo player or the **leader** of a
   storage party may queue: one ticket stands for the whole party. The server overwrites
   every client value except the content id. The server refuses a party member who is not
   the leader, a party that already fills the content (it enters the instance directly
   with its party id), an unknown content id and a banned caller. A non-leader and a full
   party throw `SocialException` with `Refused`, an unknown content id with
   `InvalidArgument` and a ban with `Banned`. The binding recovers the first three from the
   server's fixed messages (see Limitations). The result is a
   `MatchmakingTicket`; `State` is `Queued` and `CurrentTicket` is the open ticket.
2. **Server packs.** The server's matchmaker processor packs tickets per game and content
   so that the summed party sizes fit the content bounds. A party is never split. A match
   record is written, valid for **120 s**.
3. **Match found.** The server sends a non-persistent `match_found` notification to every
   member, not only the leader. The service raises `MatchFound(MatchFound)` and sets
   `State` to `Matched`. The package takes the match id **only** from this notification.
   It ignores the match id or token inside Nakama's own `MatchmakerMatched` message.
4. **Enter.** Call the existing enter-world with the values the event carries:

```csharp
matchmaking.MatchFound += async found =>
{
    MapAssignment assignment = await gateway.EnterWorldAsync(
        found.ContentId,                 // map_id
        found.PartyIdForEnterWorld,      // party_id = "m:<match id>"
        characterId,
        ct);
};
```

5. **Gateway.** The gateway sees the `m:` prefix and resolves the id with the server-only
   RPC `match_get` within the 120 s window. It refuses an unknown or expired match, a
   caller who is not a member, and a `map_id` that differs from the match's content. It
   then allocates one instance per match id and returns the usual `{ServerAddr, JoinToken}`.
   An older gateway sends the id to `party_get`, gets `ErrPartyUnknown` and refuses
   cleanly.
6. **Cancel.** `CancelAsync` removes the open ticket and does nothing when none is open.
   `State` returns to `Idle`.
7. **Timeout and server cancel.**
   - `TicketTimedOut(MatchmakerTimeout)` is raised for the `matchmaker_timeout`
     notification, reason `expired` or `party_changed`. The ticket is gone and `State` is
     `Idle`.
   - `MatchCancelled(MatchCancelled)` is raised for the `match_cancelled` notification,
     reason `party_changed`, `ticket_gone` or `conflict`. `State` is `Idle`. The player may
     queue again. The reason string may be new on a newer server: use
     `MatchCancelReasons.IsKnown` and `MatchTimeoutReasons.IsKnown`.
   - `StateChanged` is raised before each of these events.
   - A `Matched` state whose `ExpiresAtUtc` has passed returns to `Idle` on the next read
     of `State`, `CurrentTicket` or call of `QueueAsync`.

**Notifications of another game are dropped.** Nakama notifications are per account, and a
second game on the same stack reaches the same socket. Every plugin notification carries
`game` in its content. The services drop one whose `game` is not the session game, or whose
content does not parse. The same rule applies to friend, guild and whisper notifications.

## Moderation

- A muted or banned caller gets `SocialErrorCode.Muted` or `SocialErrorCode.Banned` from
  chat, and `Banned` from a matchmaker ticket. The adapter reads the server's message to
  tell them apart (see Limitations).
- A game ban is only a record, and an account ban also refuses authentication on the
  stack. Both end the player's gateway session.
- **A moderator kick does not arrive on this socket.** It arrives on the gateway hop as
  `MsgKick` with reason `moderator_kick` (kick) or `account_banned` (ban), followed by
  `MsgDisconnect`, and the gameplay connection closes with the game server's reason
  `duplicate_login`. Show the reason from the gateway hop. An account-scope ban or kick
  also disconnects the Nakama socket. Whether reconnect then stops at once on the refusal
  or only after the attempt budget (`NotConnected`) is unverified (see Limitations).
- Players can report others with the `report_player` RPC. The package does not wrap it.

## Limitations

- **No client RPC reads a missed match record.** If the `match_found` notification is lost
  (socket down at that moment, or dropped as another game's), the client has no way to
  recover the match id. The player queues again.
- **Nakama tickets drop on reconnect.** When the socket reconnects, `NakamaMatchmakingService`
  clears a queued ticket and raises `MatchCancelled` with reason `ticket_gone`. The player
  queues again.
- **The SDK hides the realtime error code.** Nakama SDK 3.9.0 drops the error envelope
  code of a realtime failure and throws `WebSocketException` with state `InvalidState` and
  the message only. `NakamaSdkErrors` therefore infers banned or muted or not permitted
  (7), rate limited (8) and unauthenticated (16) from the message text, and the three
  fixed matchmaker refusals "only the party leader can queue" (9), "party already fills the
  content" (9) and "unknown content" (3). Any other realtime error reaches the services as
  `Unknown`. HTTP and RPC failures keep their code.
- **A ban during a live token may not stop reconnect at once.** The failed WebSocket
  handshake has no typed HTTP status in the SDK, so it may surface as `NotConnected` and be
  retried until the attempt budget runs out. Verify on a running Nakama (ADR-37 section 9).
- **Live Nakama behaviours are not verified by this package.** Section 9 of ADR-37 lists
  server behaviours that a running Nakama must confirm (what `MatchmakerMatched` returns
  for an empty id, bypass of before-hooks by server calls, `UsersBanId` ending live
  sockets, the order of storage lists, the hook ids, the `ChannelJoin` target rewrite and
  the processor configuration). The EditMode tests use fakes and do not talk to Nakama.
- **Unity EditMode evidence comes from CI only.** The tests of this package were not run in
  a local editor for this release; the package CI (`game-ci/unity-test-runner`) is the
  evidence.
- **Reconnect defaults are placeholders.** Tune them against a real Nakama.
- **Per-process server limits.** The server rate limit and mute cache live in Nakama
  process memory: with N Nakama instances a user gets N times the rate, and a new mute can
  take up to 10 s to apply.
- **Status is per account**, and a muted or banned player's first refused call is what
  reveals the state; there is no push for it on this socket.

## Tests

| Assembly | Folder | Covers |
|---|---|---|
| `Cuvara.Netcode.Social.Tests.Editor` | `Tests/Editor/Social` | channel ids, `ChatSendGuard` order, rate limiter, match ids and match view, enum maps, `SocialMainThread` |
| `Cuvara.Netcode.Social.Nakama.Tests.Editor` | `Tests/Editor/SocialNakama` | the services and the connection owner on `FakeSocialSocket` and `FakeSocialApi`: matched event to match id, cancel, rate limit before send, reconnect |

Both are EditMode assemblies and need no Nakama SDK: they reference only the always
compiled assemblies.
