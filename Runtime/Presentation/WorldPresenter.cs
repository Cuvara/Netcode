using System;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.View;

namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// The shared, engine-free frame driver of the presentation core: one <see cref="Frame"/> per
    /// rendered frame runs the session reset, the input send and the binder feed in a fixed order.
    /// Engine adapters (a MonoBehaviour, a DOTS system) own the lifecycle and call
    /// <see cref="Frame"/>; they hold no copy of the order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outside the world, <see cref="Frame"/> only steps the input egress to restart its schedule;
    /// it polls no input, sends nothing and leaves the binder and predictor idle. Existing views
    /// stay frozen until the next BeginSession. A host can call <see cref="WorldViewBinder.Reset"/>
    /// on <see cref="Binder"/> on Ended or Disconnected, or hide the world root.
    /// </para>
    /// <para><b>Frame order.</b> One in-world <see cref="Frame"/> does exactly this:</para>
    /// <list type="number">
    /// <item><description>
    /// <b>Session gate.</b> <c>gate.Tick(true, session.Session, BeginSession, Feed)</c>.
    /// While in the world, a session object not yet begun runs <c>BeginSession</c> BEFORE the feed,
    /// so the first frame of a new session never meets the old session's binder or predictor state.
    /// </description></item>
    /// <item><description>
    /// <b>BeginSession.</b> <see cref="WorldViewBinder.Reset"/> (despawns every entity, resets the
    /// binder's predictor and clock steering); <see cref="LocalMovePredictor.Reset"/>;
    /// <see cref="LocalMovePredictor.UseServerProtocol"/> with the session's
    /// <see cref="IPresentationSession.ServerProtocolVersion"/>;
    /// <see cref="LocalMovePredictor.UseServerTickRate"/> with its
    /// <see cref="IPresentationSession.TickRate"/>; then <see cref="SessionBegan"/>.
    /// </description></item>
    /// <item><description>
    /// <b>Feed.</b> <see cref="InputEgress.Step"/> (sample, send, <c>RecordInput</c>,
    /// <c>NoteInputSent</c>), then <see cref="WorldViewBinder.RoundTripMs"/> from the session, then
    /// <see cref="WorldViewBinder.Tick"/> with the session's world and user id, then
    /// <see cref="WorldViewBinder.AdvanceFrame"/> with the frame's delta.
    /// </description></item>
    /// <item><description>
    /// <b>Reconnected.</b> The session's <see cref="IPresentationSession.Reconnected"/> event runs
    /// <c>gate.OnReconnected(session.Session, BeginSession)</c>. It shares the gate's
    /// once-per-object boundary with step 1, so a session is begun exactly once whichever of the
    /// two sees the new object first.
    /// </description></item>
    /// </list>
    /// <para>
    /// <b>Why this order.</b> It is the order of the client's DOTS path
    /// (<c>EcsSessionInstallation.Tick</c>, <c>OnSessionBegan</c>, <c>ApplyServerProtocol</c> and
    /// <c>TickIngress</c> in IndieRPGMMOAdventure) for in-world frames. Outside the world the DOTS
    /// ingress keeps feeding the binder, so absent entities despawn there; this presenter holds
    /// the last views instead. The shared in-world order matters because:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// The reset precedes the feed because a new server counts ticks from elsewhere: a binder that
    /// keeps the old session's last world tick buffers no sample of the new one until its ticks
    /// pass the old, and the render tick stamped on every input stays in the old tick space.
    /// </description></item>
    /// <item><description>
    /// The movement model and tick rate are selected per join, after the reset and before the
    /// session's first reconcile: the new session may be a different server, and a model or rate
    /// change resets the predictor itself, so selecting them later would discard the first
    /// reconcile's seed. <see cref="SessionBegan"/> runs last, after both, so a handler that sets
    /// the map geometry (<see cref="LocalMovePredictor.SetMapGeometry"/>) is not undone by them.
    /// </description></item>
    /// <item><description>
    /// The input is sent before <see cref="WorldViewBinder.Tick"/>, as the DOTS bridge sends it
    /// before the ingress tick: the input is stamped with the render tick the player was looking
    /// at, and the predictor records it before the frame's reconcile replays the pending inputs.
    /// </description></item>
    /// <item><description>
    /// <see cref="WorldViewBinder.AdvanceFrame"/> runs last: it advances the predictor by the frame
    /// time and writes the local player's predicted position after the frame's reconcile, so the
    /// position drawn is this frame's prediction, not the snapshot's.
    /// </description></item>
    /// </list>
    /// <para>
    /// <b>The predictor</b> passed to the constructor must be the one the binder was built with,
    /// or null. Two predictors means one records inputs and is never reconciled while the other
    /// reconciles an empty history (see <see cref="LocalMovePredictor"/>'s constructor remarks).
    /// </para>
    /// <para>
    /// <b>Allocation.</b> The delegates the gate calls are cached at construction; a frame
    /// allocates nothing except the <see cref="InputMessage"/> of a due send. No state is static.
    /// </para>
    /// </remarks>
    public sealed class WorldPresenter : IInputEgressPort, IDisposable
    {
        private readonly IPresentationSession _session;
        private readonly WorldViewBinder _binder;
        private readonly LocalMovePredictor _predictor;
        private readonly SessionResetGate<object> _gate = new SessionResetGate<object>();

        // Cached once so the per-frame gate call allocates no delegate.
        private readonly Action<object> _beginSession;
        private readonly Action _feed;
        private readonly Action _onReconnected;

        private float _frameDelta;
        private bool _disposed;

        /// <summary>Creates the presenter and subscribes to the session's <c>Reconnected</c> event.</summary>
        /// <param name="session">The session seam read every frame; required.</param>
        /// <param name="binder">The binder fed every in-world frame; required.</param>
        /// <param name="predictor">
        /// The predictor <paramref name="binder"/> was built with, or null for no prediction. Reset
        /// and given the server's model and tick rate at every session start, and handed to the
        /// input egress so every sent input is recorded on it.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="binder"/> is null.</exception>
        public WorldPresenter(IPresentationSession session, WorldViewBinder binder, LocalMovePredictor predictor = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _binder = binder ?? throw new ArgumentNullException(nameof(binder));
            _predictor = predictor;

            _beginSession = BeginSession;
            _feed = Feed;
            _onReconnected = OnReconnected;
            _session.Reconnected += _onReconnected;
        }

        /// <summary>The binder fed every in-world frame.</summary>
        public WorldViewBinder Binder => _binder;

        /// <summary>The predictor reset at every session start, or null.</summary>
        public LocalMovePredictor Predictor => _predictor;

        /// <summary>The input egress stepped first in every feed; null until <see cref="EnableInput"/>.</summary>
        public InputEgress Input { get; private set; }

        /// <summary>Sessions begun so far, by the frame check or by <c>Reconnected</c>.</summary>
        public int SessionsBegun => _gate.Count;

        /// <summary>
        /// <c>Reconnected</c> events handled: those whose outcome was
        /// <see cref="ReconnectOutcome.Began"/> or <see cref="ReconnectOutcome.AlreadyBegun"/>.
        /// </summary>
        public int ReconnectsHandled { get; private set; }

        /// <summary>
        /// What the last <c>Reconnected</c> event did; <see cref="ReconnectOutcome.Began"/> (the
        /// enum's default) until one is raised.
        /// </summary>
        public ReconnectOutcome LastReconnectOutcome { get; private set; }

        /// <summary>
        /// Raised at every session start, after the binder and predictor reset and the server's
        /// movement model and tick rate were applied, and before the session's first feed. Set the
        /// map geometry here.
        /// </summary>
        public event Action SessionBegan;

        /// <summary>True once <see cref="Dispose"/> ran; <see cref="Frame"/> is then a no-op.</summary>
        public bool IsDisposed => _disposed;

        /// <summary>
        /// Creates the input egress stepped first in every feed, replacing any previous one. The
        /// egress sends through this presenter (<see cref="IInputEgressPort"/>) and records on
        /// <see cref="Predictor"/>.
        /// </summary>
        /// <param name="input">The input source; required.</param>
        /// <param name="clock">Seconds, monotonic; required.</param>
        /// <param name="composer">Optional hook that adds fields to an input before it is sent.</param>
        /// <param name="sendHz">Sends per second; zero or less uses the recommended cadence.</param>
        /// <returns>The new egress, also exposed as <see cref="Input"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="clock"/> is null.</exception>
        public InputEgress EnableInput(IGameplayInput input, Func<double> clock, IInputComposer composer = null, int sendHz = 0)
        {
            Input = new InputEgress(this, _predictor, input, clock, composer, sendHz);
            return Input;
        }

        /// <summary>
        /// One in-world frame: session gate, then the feed. Outside the world, only restart the
        /// input schedule without polling or sending; the binder and predictor remain idle.
        /// </summary>
        /// <param name="deltaSeconds">Seconds since the previous frame, on the clock the binder advances by.</param>
        public void Frame(float deltaSeconds)
        {
            if (_disposed)
            {
                return;
            }

            if (!_session.InWorld)
            {
                Input?.Step();
                return;
            }

            _frameDelta = deltaSeconds;
            _gate.Tick(true, _session.Session, _beginSession, _feed);
        }

        /// <summary>Unsubscribes from <c>Reconnected</c>. Idempotent; <see cref="Frame"/> is a no-op afterwards.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _session.Reconnected -= _onReconnected;
        }

        /// <inheritdoc />
        bool IInputEgressPort.InWorld => _session.InWorld;

        /// <inheritdoc />
        double IInputEgressPort.RenderTick => _binder.RenderTick;

        /// <inheritdoc />
        void IInputEgressPort.SendInput(InputMessage input) => _session.SendInput(input);

        /// <inheritdoc />
        void IInputEgressPort.NoteInputSent(long tick) => _binder.NoteInputSent(tick);

        /// <summary>The one session-start reset (frame order step 2).</summary>
        private void BeginSession(object session)
        {
            // The binder first: it despawns the old session's entities and drops its tick line,
            // interpolation and clock steering; it also resets the predictor it was built with.
            _binder.Reset();
            _predictor?.Reset();

            // The new session may be a different server: its movement model and tick rate,
            // before its first reconcile. Either call resets the predictor again when it changes
            // the model or rate, and changes nothing when it keeps it.
            if (_predictor != null)
            {
                _predictor.UseServerProtocol(_session.ServerProtocolVersion);
                _predictor.UseServerTickRate(_session.TickRate);
            }

            SessionBegan?.Invoke();
        }

        /// <summary>The frame's feed (frame order step 3), always after any reset of the same frame.</summary>
        private void Feed()
        {
            Input?.Step();
            _binder.RoundTripMs = _session.RoundTripMs;
            _binder.Tick(_session.World, _session.UserId);
            _binder.AdvanceFrame(_frameDelta);
        }

        /// <summary>The <c>Reconnected</c> event (frame order step 4).</summary>
        private void OnReconnected()
        {
            if (_disposed)
            {
                return;
            }

            var outcome = _gate.OnReconnected(_session.Session, _beginSession);
            LastReconnectOutcome = outcome;
            if (outcome != ReconnectOutcome.NoSession)
            {
                ReconnectsHandled++;
            }
        }
    }
}
