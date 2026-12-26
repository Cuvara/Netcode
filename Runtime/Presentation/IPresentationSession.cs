using System;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.World;

namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// The session seam <see cref="WorldPresenter"/> reads each frame: connection state, the
    /// current game-session object, the merged world, and the join's server parameters.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Engine-free on purpose. The production implementation wraps <c>NetworkClient</c> and lives
    /// in an engine adapter assembly (the GameObjects one wraps it as
    /// <c>NetworkClientPresentationSession</c>); headless tests implement it with a real
    /// <see cref="WorldState"/> and scripted values, so the presenter's frame order is tested
    /// without a network client, a scene or UniTask.
    /// </para>
    /// <para>
    /// <b>Session identity.</b> <see cref="Session"/> is compared by reference: a new object is a
    /// new session (connect, reconnect, manual retry, dungeon join, map transfer), and the
    /// presenter resets its binder and predictor once per object.
    /// </para>
    /// </remarks>
    public interface IPresentationSession
    {
        /// <summary>True while the client is in the world; a session begins and input is sent only then.</summary>
        bool InWorld { get; }

        /// <summary>
        /// The current game-session object; a new object is a new session, null is none.
        /// Compared by reference only.
        /// </summary>
        object Session { get; }

        /// <summary>The merged world the binder reconciles every frame; may be null before the first join.</summary>
        WorldState World { get; }

        /// <summary>The local player's id (the server entity id of the avatar this client controls).</summary>
        string UserId { get; }

        /// <summary>
        /// The protocol version the server echoed on join; selects the predictor's movement model
        /// (<see cref="Cuvara.Netcode.Prediction.LocalMovePredictor.UseServerProtocol"/>).
        /// </summary>
        uint ServerProtocolVersion { get; }

        /// <summary>
        /// The server's advertised base-tick rate from the join reply; zero means not sent
        /// (<see cref="Cuvara.Netcode.Prediction.LocalMovePredictor.UseServerTickRate"/>).
        /// </summary>
        uint TickRate { get; }

        /// <summary>The session's measured round trip in milliseconds; zero without a session.</summary>
        long RoundTripMs { get; }

        /// <summary>Hands <paramref name="input"/> to the current session; a no-op when there is none.</summary>
        /// <param name="input">The input to send.</param>
        void SendInput(InputMessage input);

        /// <summary>
        /// Raised after a reconnect committed a new session object, so <see cref="Session"/> is
        /// already the new object when it fires.
        /// </summary>
        event Action Reconnected;
    }
}
