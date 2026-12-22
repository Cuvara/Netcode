using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// The matchmaker queue of the session game. One ticket stands for the whole party, so only
    /// a party leader or a player without a party can queue. Every async member throws
    /// <see cref="SocialException"/> on failure and <see cref="OperationCanceledException"/> on
    /// cancellation. Every event is raised on the Unity main thread.
    /// </summary>
    public interface IMatchmakingService
    {
        /// <summary>The current state. Read on the Unity main thread.</summary>
        MatchmakingState State { get; }

        /// <summary>The open ticket while <see cref="State"/> is <see cref="MatchmakingState.Queued"/>; otherwise null.</summary>
        MatchmakingTicket CurrentTicket { get; }

        /// <summary>
        /// Raised when a match was found. Hand <see cref="MatchFound.PartyIdForEnterWorld"/> and
        /// <see cref="MatchFound.ContentId"/> to the enter-world call. Raised on the Unity main thread.
        /// </summary>
        event Action<MatchFound> MatchFound;

        /// <summary>
        /// Raised when the server timed the ticket out (notification <c>matchmaker_timeout</c>,
        /// reason <see cref="MatchTimeoutReasons.Expired"/> or
        /// <see cref="MatchTimeoutReasons.PartyChanged"/>). The ticket is gone:
        /// <see cref="CurrentTicket"/> is null and <see cref="State"/> is
        /// <see cref="MatchmakingState.Idle"/> when the handler runs, and
        /// <see cref="StateChanged"/> is raised before this event. The player may queue again.
        /// Raised on the Unity main thread.
        /// </summary>
        event Action<MatchmakerTimeout> TicketTimedOut;

        /// <summary>
        /// Raised when the server cancelled a match or ticket (notification
        /// <c>match_cancelled</c>, reason <see cref="MatchCancelReasons.PartyChanged"/>,
        /// <see cref="MatchCancelReasons.TicketGone"/> or <see cref="MatchCancelReasons.Conflict"/>).
        /// The state moves from <see cref="MatchmakingState.Queued"/> or
        /// <see cref="MatchmakingState.Matched"/> to <see cref="MatchmakingState.Idle"/> and
        /// <see cref="CurrentTicket"/> is null when the handler runs; <see cref="StateChanged"/>
        /// is raised before this event. A UI tells this apart from the player's own cancel
        /// by this event. The player may queue again. Raised on the Unity main thread.
        /// </summary>
        event Action<MatchCancelled> MatchCancelled;

        /// <summary>Raised after <see cref="State"/> changed. Raised on the Unity main thread.</summary>
        event Action<MatchmakingState> StateChanged;

        /// <summary>
        /// Queues for a content id. Only a party leader or a solo player may queue: the server
        /// refuses a party member, a party that already fills the content, an unknown content id
        /// and a banned caller, and the call throws <see cref="SocialException"/> with
        /// <see cref="SocialErrorCode.Refused"/>.
        /// </summary>
        UniTask<MatchmakingTicket> QueueAsync(string contentId, CancellationToken cancellationToken = default);

        /// <summary>Cancels the open ticket. Does nothing when no ticket is open.</summary>
        UniTask CancelAsync(CancellationToken cancellationToken = default);
    }
}
