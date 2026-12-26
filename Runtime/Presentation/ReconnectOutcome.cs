namespace Cuvara.Netcode.Presentation
{
    /// <summary>What <see cref="SessionResetGate{TSession}.OnReconnected"/> did with a <c>Reconnected</c> event.</summary>
    public enum ReconnectOutcome
    {
        /// <summary>The event began the session: the reset ran now.</summary>
        Began,

        /// <summary>The per-frame check had already begun this session object; no second reset.</summary>
        AlreadyBegun,

        /// <summary>No session object at callback time; the per-frame check will begin it when one appears.</summary>
        NoSession,
    }
}
