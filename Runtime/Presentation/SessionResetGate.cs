namespace Cuvara.Netcode.Presentation
{
    using System;

    /// <summary>
    /// The routing of the session-start reset: both the per-frame check and the
    /// <c>Reconnected</c> event go through here, and the frame path guarantees the reset runs
    /// before the frame's binder feed. The presenter delegates to this class and holds
    /// no copy of the decision, so tests of this class are tests of the presenter's routing.
    /// </summary>
    /// <remarks>
    /// Plain C# on purpose, so it is testable without a scene or a live client. Idempotent per
    /// session object through <see cref="SessionBoundary"/>.
    /// </remarks>
    /// <typeparam name="TSession">The session object type; a new object means a new session.</typeparam>
    public sealed class SessionResetGate<TSession>
        where TSession : class
    {
        private readonly SessionBoundary boundary = new SessionBoundary();

        /// <summary>Sessions begun so far.</summary>
        public int Count => this.boundary.Count;

        /// <summary>
        /// One frame. While <paramref name="inWorld"/>, a session object not yet begun runs
        /// <paramref name="beginSession"/> first; then <paramref name="feed"/> runs, always, so the
        /// feed of a new session never precedes its reset.
        /// </summary>
        /// <param name="inWorld">True while the client is in the world.</param>
        /// <param name="session">The current session object, or null when there is none.</param>
        /// <param name="beginSession">Runs the session reset for a session object not yet begun.</param>
        /// <param name="feed">Runs the frame's feed, after any reset.</param>
        public void Tick(bool inWorld, TSession session, Action<TSession> beginSession, Action feed)
        {
            if (inWorld && this.boundary.TryBegin(session))
            {
                beginSession(session);
            }

            feed();
        }

        /// <summary>The <c>Reconnected</c> event: begins <paramref name="session"/> unless the frame check already did.</summary>
        /// <param name="session">The session object at callback time, or null when there is none.</param>
        /// <param name="beginSession">Runs the session reset when this call begins the session.</param>
        /// <returns>What the call did with the event.</returns>
        public ReconnectOutcome OnReconnected(TSession session, Action<TSession> beginSession)
        {
            if (session == null)
            {
                return ReconnectOutcome.NoSession;
            }

            if (!this.boundary.TryBegin(session))
            {
                return ReconnectOutcome.AlreadyBegun;
            }

            beginSession(session);
            return ReconnectOutcome.Began;
        }
    }
}
