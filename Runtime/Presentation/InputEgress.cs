using System;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Protocol.Messages;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// The input half of a frame: samples the injected <see cref="IGameplayInput"/>, latches edge
    /// presses between sends, paces sends with <see cref="InputSendSchedule"/>, builds the
    /// <see cref="InputMessage"/>, sends it and records it on the predictor. Plain C# with no engine
    /// types, so headless tests run the real egress against a scripted <see cref="IInputEgressPort"/>
    /// and a real <see cref="LocalMovePredictor"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The invariant: the input the predictor records is exactly the input sent</b> - same
    /// tick, same move, same jump. Input is sampled and sent here, not inside the prediction
    /// driver, so both calls take the same locals in <see cref="Step"/>; replay diverges by
    /// construction if they ever drift apart.
    /// </para>
    /// <para>
    /// <b>Cadence.</b> A pinned schedule at <see cref="InputCadence.RecommendedSendHz"/>, the
    /// rate the netcode DOTS Sample sends at. Not once per frame: that was ~1000 inputs a second on
    /// an uncapped desktop loop, nearly all coalesced by the server, and the client's
    /// one-recorded-step-per-input history stopped describing what the server did. Idle inputs are
    /// sent too (a zero vector), because a release that never reached the server kept the player
    /// moving for its 250 ms silence timeout and then snapped it back; <c>docs/API.md</c> requires
    /// the vector on every input tick.
    /// </para>
    /// <para>
    /// <b>Step order inside a due send:</b> read the move, advance the tick, build the message
    /// (tick, move, jump), let the <see cref="IInputComposer"/> add fields, stamp the render time,
    /// send, record on the predictor, tell the port the tick left, and note the send on the
    /// schedule. Casts, aim and projectile prediction are not here: they ride through the composer.
    /// </para>
    /// </remarks>
    public sealed class InputEgress
    {
        private readonly IInputEgressPort _port;
        private readonly LocalMovePredictor _predictor;
        private readonly IGameplayInput _input;
        private readonly Func<double> _clock;
        private readonly IInputComposer _composer;
        private readonly int _sendHz;

        private InputSendSchedule _sendSchedule;
        private bool _sendScheduleStarted;
        private long _inputTick;

        // Edge-triggered presses latched until the next scheduled send, so none is lost between sends.
        private bool _pendingJump;
        private bool _pendingCast;

        /// <summary>Creates the egress.</summary>
        /// <param name="port">The session seam an input leaves through; required.</param>
        /// <param name="predictor">The predictor every sent input is recorded on; null records nothing.</param>
        /// <param name="input">The input source sampled each frame; required.</param>
        /// <param name="clock">Seconds, monotonic; required (the engine adapter supplies its real-time clock).</param>
        /// <param name="composer">Optional hook that adds fields to an input before it is sent.</param>
        /// <param name="sendHz">
        /// Sends per second; zero or less uses <see cref="InputCadence.RecommendedSendHz"/> at
        /// <see cref="GameConstants.DefaultTickRate"/>.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="port"/>, <paramref name="input"/> or <paramref name="clock"/> is null.</exception>
        public InputEgress(
            IInputEgressPort port,
            LocalMovePredictor predictor,
            IGameplayInput input,
            Func<double> clock,
            IInputComposer composer = null,
            int sendHz = 0)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            _predictor = predictor;
            _input = input ?? throw new ArgumentNullException(nameof(input));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _composer = composer;
            _sendHz = sendHz > 0 ? sendHz : InputCadence.RecommendedSendHz(GameConstants.DefaultTickRate);
        }

        /// <summary>
        /// Whether this egress owns input. Off, nothing is sampled or sent and the schedule
        /// restarts when it is on again.
        /// </summary>
        public bool DriveInput { get; set; } = true;

        /// <summary>The tick of the last input sent; the next one is this plus one.</summary>
        public long InputTick => _inputTick;

        /// <summary>The send rate in Hz the schedule is pinned to.</summary>
        public int SendHz => _sendHz;

        /// <summary>
        /// One frame of input: latch presses, and send when the schedule is due. Runs after the
        /// session reset. With <see cref="DriveInput"/> off or the port not in the world nothing is
        /// sampled or sent, and the schedule restarts when both hold again.
        /// </summary>
        public void Step()
        {
            if (!DriveInput || !_port.InWorld)
            {
                _sendScheduleStarted = false;
                return;
            }

            // Input is sampled and SENT here, not inside the prediction driver: the tick
            // recorded must be the tick that went to the server.
            _pendingJump |= _input.JumpPressed();
            _pendingCast |= _input.CastPressed();

            var now = _clock();
            if (!_sendScheduleStarted)
            {
                _sendSchedule.Start(_sendHz, now);
                _sendScheduleStarted = true;
            }

            if (_sendSchedule.SecondsUntilDue(now) > 0.0)
            {
                return;
            }

            // Sampled at the send, so the vector sent is the stick right now. Sent even when it
            // is zero: that is how a release reaches the server.
            _input.ReadMove(out var moveX, out var moveY);
            var jump = _pendingJump;
            var cast = _pendingCast;
            _pendingJump = false;
            _pendingCast = false;

            _inputTick++;
            var message = new InputMessage { Tick = _inputTick, MoveX = moveX, MoveY = moveY, Jump = jump };
            _composer?.Compose(message, cast);

            // Every input says which instant the player was looking at, so the server can rewind
            // hit targets to it (ADR-29 decision 4). Zero before the first snapshot.
            message.SetRenderTime(_port.RenderTick);
            _port.SendInput(message);
            _predictor?.RecordInput(_inputTick, moveX, moveY, jump);

            _port.NoteInputSent(_inputTick);

            _sendSchedule.NoteSent(now);
        }
    }
}
