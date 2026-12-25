using System;
using System.Collections.Generic;
using System.Threading;
using Cuvara.Netcode.Json;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// Implements the transport-neutral matchmaker service on Nakama's realtime socket.
    /// Nakama's own <see cref="SocialMatchmakerMatched"/> message is deliberately ignored:
    /// ADR-37 puts the authoritative match id in the non-persistent <c>match_found</c>
    /// notification instead.
    /// A match expires lazily on the next state read or operation, with no timer or
    /// cancellation event. Reconnecting invalidates a queued ticket: <c>ticket_gone</c>
    /// is a client-side inference that Nakama dropped the old socket session's tickets.
    /// </summary>
    public sealed class NakamaMatchmakingService : IMatchmakingService, IDisposable
    {
        private readonly ISocialSocket _socket;
        private readonly SocialSessionInfo _session;
        private readonly Func<DateTime> _utcNow;
        private readonly object _gate = new object();

        private MatchmakingState _state = MatchmakingState.Idle;
        private MatchmakingTicket _currentTicket;
        private bool _queueInFlight;
        private bool _disposed;
        private bool _receivedFirstConnected;
        private long _revision;
        private DateTime _lastMatchExpiresAtUtc;

        /// <summary>
        /// Creates a matchmaking service for one Nakama socket session.
        /// </summary>
        /// <param name="socket">The connected or connectable social socket.</param>
        /// <param name="session">The game used to filter notifications.</param>
        /// <param name="utcNow">UTC clock, or <see cref="DateTime.UtcNow"/> when omitted.</param>
        /// <exception cref="ArgumentNullException">A required argument is null.</exception>
        public NakamaMatchmakingService(ISocialSocket socket, SocialSessionInfo session, Func<DateTime> utcNow = null)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _receivedFirstConnected = socket.IsConnected;

            _socket.Connected += OnConnected;
            _socket.NotificationReceived += OnNotificationReceived;
            // This message contains Nakama's ephemeral match id/token. ADR-37 explicitly
            // does not use either value; subscribing makes that choice explicit and keeps
            // the service independent of a binding that may otherwise surface the event.
            _socket.MatchmakerMatched += OnMatchmakerMatched;
        }

        /// <summary>The current state; reading it also releases an expired match.</summary>
        public MatchmakingState State
        {
            get
            {
                bool expired;
                MatchmakingState value;
                lock (_gate)
                {
                    ThrowIfDisposedLocked();
                    expired = ExpireMatchedIfNeededLocked();
                    value = _state;
                }

                if (expired) RaiseStateChanged(MatchmakingState.Idle);
                return value;
            }
        }

        /// <inheritdoc />
        public MatchmakingTicket CurrentTicket
        {
            get
            {
                bool expired;
                MatchmakingTicket value;
                lock (_gate)
                {
                    ThrowIfDisposedLocked();
                    expired = ExpireMatchedIfNeededLocked();
                    value = _currentTicket;
                }

                if (expired) RaiseStateChanged(MatchmakingState.Idle);
                return value;
            }
        }

        /// <inheritdoc />
        public event Action<MatchFound> MatchFound;

        /// <inheritdoc />
        public event Action<MatchmakerTimeout> TicketTimedOut;

        /// <inheritdoc />
        public event Action<MatchCancelled> MatchCancelled;

        /// <inheritdoc />
        public event Action<MatchmakingState> StateChanged;

        /// <summary>
        /// Queues the session for a content id. The request intentionally sends only the
        /// <c>content</c> string property; the server overwrites the query and player bounds.
        /// </summary>
        /// <param name="contentId">The map or dungeon content id.</param>
        /// <param name="cancellationToken">Cancellation for the socket call.</param>
        /// <returns>The ticket issued by Nakama.</returns>
        /// <exception cref="SocialException">
        /// Empty content, a concurrent queue, or an unexpired queued/matched state yields
        /// <see cref="SocialErrorCode.InvalidArgument"/>. A reconnect that invalidates the
        /// pending request yields <see cref="SocialErrorCode.Refused"/>. Server errors use
        /// <see cref="SocialErrors"/> (9 Refused, 7 banned Banned, 3 InvalidArgument).
        /// </exception>
        public async UniTask<MatchmakingTicket> QueueAsync(string contentId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(contentId))
                throw new SocialException(SocialErrorCode.InvalidArgument, "Content id must not be empty.");

            bool expired;
            long revision;
            lock (_gate)
            {
                ThrowIfDisposedLocked();
                expired = ExpireMatchedIfNeededLocked();
                if (_queueInFlight || _state != MatchmakingState.Idle)
                    throw new SocialException(SocialErrorCode.InvalidArgument, "The matchmaker is already queued or matched.");
                _queueInFlight = true;
                revision = _revision;
            }

            if (expired) RaiseStateChanged(MatchmakingState.Idle);

            MatchmakingTicket ticket;
            bool stateChanged;
            try
            {
                var request = new SocialMatchmakerRequest(
                    "*",
                    2,
                    2,
                    new Dictionary<string, string> { ["content"] = contentId },
                    new Dictionary<string, double>());
                string ticketId = await _socket.AddMatchmakerAsync(request, cancellationToken);
                if (string.IsNullOrEmpty(ticketId))
                    throw new SocialException(SocialErrorCode.Unknown, "Nakama returned an empty matchmaker ticket.");

                ticket = new MatchmakingTicket(ticketId, contentId, NormalizeUtc(_utcNow()));
                lock (_gate)
                {
                    ThrowIfDisposedLocked();
                    // A notification may beat the Add reply. Keep a match received in the
                    // meantime, and never resurrect a ticket invalidated by a reconnect.
                    stateChanged = _revision == revision && _state == MatchmakingState.Idle;
                    if (stateChanged)
                    {
                        _currentTicket = ticket;
                        _state = MatchmakingState.Queued;
                        _revision++;
                    }
                    else if (_state != MatchmakingState.Matched)
                    {
                        throw new SocialException(SocialErrorCode.Refused, "The matchmaker session changed while queueing.");
                    }
                }

            }
            catch (SocialTransportException exception)
            {
                throw SocialErrors.ToSocialException(exception);
            }
            finally
            {
                lock (_gate) _queueInFlight = false;
            }

            if (stateChanged) RaiseStateChanged(MatchmakingState.Queued);
            return ticket;
        }

        /// <summary>
        /// Removes the current ticket. A missing ticket is a no-op. If Nakama reports that
        /// the socket is disconnected or the ticket is already gone, the local state still
        /// becomes idle because the ticket cannot remain in the server pool. A player's own
        /// cancel never raises <see cref="IMatchmakingService.MatchCancelled"/>.
        /// </summary>
        /// <param name="cancellationToken">Cancellation for the socket call.</param>
        public async UniTask CancelAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MatchmakingTicket ticket;
            bool expired;
            lock (_gate)
            {
                ThrowIfDisposedLocked();
                expired = ExpireMatchedIfNeededLocked();
                ticket = _currentTicket;
            }

            if (expired) RaiseStateChanged(MatchmakingState.Idle);

            if (ticket == null) return;

            try
            {
                await _socket.RemoveMatchmakerAsync(ticket.TicketId, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SocialTransportException exception)
            {
                SocialException mapped = SocialErrors.ToSocialException(exception);
                if (mapped.Code != SocialErrorCode.NotConnected && mapped.Code != SocialErrorCode.NotFound)
                    throw mapped;
            }
            catch (SocialException exception)
            {
                if (exception.Code != SocialErrorCode.NotConnected && exception.Code != SocialErrorCode.NotFound)
                    throw;
            }

            bool stateChanged;
            lock (_gate)
            {
                stateChanged = !_disposed && ReferenceEquals(_currentTicket, ticket);
                if (stateChanged)
                {
                    _currentTicket = null;
                    _state = MatchmakingState.Idle;
                    _revision++;
                }
            }

            if (stateChanged)
                RaiseStateChanged(MatchmakingState.Idle);
        }

        /// <summary>Unsubscribes from the socket. Disposing does not send a matchmaker remove.</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _revision++;
            }

            _socket.Connected -= OnConnected;
            _socket.NotificationReceived -= OnNotificationReceived;
            _socket.MatchmakerMatched -= OnMatchmakerMatched;
        }

        private void OnConnected()
        {
            MatchmakingTicket ticket = null;
            lock (_gate)
            {
                if (_disposed) return;
                if (!_receivedFirstConnected)
                {
                    _receivedFirstConnected = true;
                    return;
                }

                _revision++;

                if (_state == MatchmakingState.Queued)
                {
                    ticket = _currentTicket;
                    _currentTicket = null;
                    _state = MatchmakingState.Idle;
                }
            }

            if (ticket == null) return;
            RaiseStateChanged(MatchmakingState.Idle,
                () => SocialMainThread.Raise(MatchCancelled, new MatchCancelled(MatchCancelReasons.TicketGone)));
        }

        private void OnMatchmakerMatched(SocialMatchmakerMatched ignored)
        {
            // ADR-37: only the match_found notification carries the authoritative id.
        }

        private void OnNotificationReceived(SocialNotification notification)
        {
            if (!SocialNotifications.TryReadForGame(notification, _session.Game, out JsonValue content)) return;

            switch (notification.Code)
            {
                case SocialNotificationCodes.MatchFound:
                    HandleMatchFound(content);
                    break;
                case SocialNotificationCodes.MatchmakerTimeout:
                    HandleTimeout(content);
                    break;
                case SocialNotificationCodes.MatchCancelled:
                    HandleCancelled(content);
                    break;
            }
        }

        private void HandleMatchFound(JsonValue content)
        {
            string matchId = content.GetString("match_id");
            if (string.IsNullOrEmpty(matchId) || matchId.IndexOf(':') >= 0) return;
            string contentId = content.GetString("content");
            if (string.IsNullOrEmpty(contentId) ||
                !content.TryGetMember("expires_at", out JsonValue expiresAt) || expiresAt.Kind != JsonKind.Number) return;
            double seconds = expiresAt.AsNumber();
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds != Math.Truncate(seconds) ||
                seconds < -62135596800d || seconds > 253402300799d) return;

            DateTime expiresAtUtc;
            try
            {
                expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds((long)seconds).UtcDateTime;
            }
            catch (ArgumentOutOfRangeException)
            {
                return;
            }

            MatchFound found;
            lock (_gate)
            {
                if (_disposed) return;
                // The notification's party_id is informational. Trust match_id because the
                // gateway contract always derives EnterWorld party_id as m:<match_id>.
                found = new MatchFound(matchId, contentId, expiresAtUtc);
                _currentTicket = null;
                _state = MatchmakingState.Matched;
                _lastMatchExpiresAtUtc = expiresAtUtc;
                _revision++;
            }

            RaiseStateChanged(MatchmakingState.Matched, () => SocialMainThread.Raise(MatchFound, found));
        }

        private void HandleTimeout(JsonValue content)
        {
            string ticketId = content.GetString("ticket");
            string reason = content.GetString("reason");
            MatchmakingTicket ticket;
            lock (_gate)
            {
                if (_disposed || _currentTicket == null || !string.Equals(_currentTicket.TicketId, ticketId, StringComparison.Ordinal)) return;
                ticket = _currentTicket;
                _currentTicket = null;
                _state = MatchmakingState.Idle;
                _revision++;
            }

            RaiseStateChanged(MatchmakingState.Idle,
                () => SocialMainThread.Raise(TicketTimedOut, new MatchmakerTimeout(ticket, reason)));
        }

        private void HandleCancelled(JsonValue content)
        {
            string reason = content.GetString("reason");
            lock (_gate)
            {
                if (_disposed || (_state != MatchmakingState.Queued && _state != MatchmakingState.Matched)) return;
                _currentTicket = null;
                _state = MatchmakingState.Idle;
                _revision++;
            }

            RaiseStateChanged(MatchmakingState.Idle, () => SocialMainThread.Raise(MatchCancelled, new MatchCancelled(reason)));
        }

        private bool ExpireMatchedIfNeededLocked()
        {
            if (_state != MatchmakingState.Matched) return false;
            // MatchFound is raised before this state is observable; expiry is checked lazily
            // on the next State/CurrentTicket read or QueueAsync call.
            if (NormalizeUtc(_utcNow()) <= _lastMatchExpiresAtUtc) return false;
            _state = MatchmakingState.Idle;
            _currentTicket = null;
            _revision++;
            return true;
        }

        private void RaiseStateChanged(MatchmakingState state, Action after = null)
        {
            // A single main-thread dispatch keeps StateChanged ahead of its related event,
            // including when the socket invokes this service from a background thread.
            SocialMainThread.Raise(() =>
            {
                SocialMainThread.Raise(StateChanged, state);
                after?.Invoke();
            });
        }

        private static DateTime NormalizeUtc(DateTime value)
        {
            return value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
        }

        private void ThrowIfDisposedLocked()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NakamaMatchmakingService));
        }
    }
}
