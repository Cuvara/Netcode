using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// Optional hook that adds fields to an <see cref="InputMessage"/> after the move and jump
    /// are set and before it is stamped and sent. Casts and their aim ride through it, so
    /// <see cref="InputEgress"/> itself knows nothing about abilities, cameras or pointers.
    /// </summary>
    public interface IInputComposer
    {
        /// <summary>
        /// Adds fields to <paramref name="message"/>. Must not change <c>Tick</c>, <c>MoveX</c>,
        /// <c>MoveY</c> or <c>Jump</c>: the egress records exactly those on the predictor, and the
        /// recorded input has to be the sent input.
        /// </summary>
        /// <param name="message">The input about to be sent; its render time is stamped after this call.</param>
        /// <param name="castPressed">True when a cast press was latched since the previous send.</param>
        void Compose(InputMessage message, bool castPressed);
    }
}
