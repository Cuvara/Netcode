namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// The engine-neutral input source <see cref="InputEgress"/> samples: the move vector and the
    /// edge-triggered presses a send carries. Engine code (a keyboard, a gamepad, a script)
    /// implements it; the egress never sees a camera, a pointer or an aim point.
    /// </summary>
    public interface IGameplayInput
    {
        /// <summary>
        /// The move vector in wire space, sampled at the instant of a send, so the vector sent is
        /// the stick right now. A zero vector is valid and is sent: it is how a release reaches
        /// the server.
        /// </summary>
        /// <param name="moveX">Movement direction on wire X, not a displacement.</param>
        /// <param name="moveY">Movement direction on wire Y (the ground plane), not a displacement.</param>
        void ReadMove(out float moveX, out float moveY);

        /// <summary>
        /// True for the frame the jump button went down (an edge, not a level). Polled every
        /// frame; <see cref="InputEgress"/> latches it until the next send, so no press is lost
        /// between sends.
        /// </summary>
        bool JumpPressed();

        /// <summary>
        /// True for the frame the cast button went down (an edge, not a level). Polled every
        /// frame and latched until the next send, which hands it to the
        /// <see cref="IInputComposer"/>.
        /// </summary>
        bool CastPressed();
    }
}
