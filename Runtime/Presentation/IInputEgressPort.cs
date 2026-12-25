using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// What <see cref="InputEgress"/> needs from the live session: the connection state, the
    /// render tick an input is stamped with, and the sink an input leaves through. One seam, so
    /// headless tests drive the real egress with a scripted port and a real predictor, without a
    /// network client.
    /// </summary>
    public interface IInputEgressPort
    {
        /// <summary>True while the client is in the world; input is sampled and sent only then.</summary>
        bool InWorld { get; }

        /// <summary>
        /// The binder's render tick, stamped on every input with
        /// <see cref="InputMessage.SetRenderTime"/>. Zero before the first snapshot.
        /// </summary>
        double RenderTick { get; }

        /// <summary>Hands <paramref name="input"/> to the session; a no-op when there is no session.</summary>
        void SendInput(InputMessage input);

        /// <summary>
        /// Tells the prediction system input <paramref name="tick"/> just left, and refreshes the
        /// round trip its clock steering aims its lead from. The binder times the acknowledgement.
        /// </summary>
        /// <param name="tick">The tick of the input that was just sent.</param>
        void NoteInputSent(long tick);
    }
}
