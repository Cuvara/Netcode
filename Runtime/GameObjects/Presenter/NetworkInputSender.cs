using Cuvara.Netcode.Presentation;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects
{
    /// <summary>
    /// Lifecycle shell for the engine-free <see cref="InputEgress"/>. It has no
    /// <c>Update</c>: <see cref="NetworkWorldPresenter"/> drives the egress inside the frame
    /// order, because the input recorded must be the input sent before the binder ticks.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetworkInputSender : MonoBehaviour
    {
        [SerializeField]
        private bool driveInput = true;

        /// <summary>Where the move vector and the jump and cast presses come from.</summary>
        public IGameplayInput Source { get; set; }

        /// <summary>Optional hook that adds fields to an input before it is sent.</summary>
        public IInputComposer Composer { get; set; }

        /// <summary>The egress built by <see cref="Bind"/>; null until then.</summary>
        public InputEgress Egress { get; private set; }

        /// <summary>
        /// Builds the egress on <paramref name="presenter"/>. Does nothing when
        /// <see cref="Source"/> is null, which leaves <see cref="Egress"/> null.
        /// </summary>
        public void Bind(WorldPresenter presenter)
        {
            Egress = null;
            if (presenter == null || Source == null)
            {
                return;
            }

            Egress = presenter.EnableInput(Source, () => Time.realtimeSinceStartupAsDouble, Composer);
            SyncSettings();
        }

        /// <summary>Copies the inspector setting to the egress.</summary>
        public void SyncSettings()
        {
            if (Egress != null)
            {
                Egress.DriveInput = driveInput;
            }
        }
    }
}
