using Cuvara.Netcode.Client;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.View;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects
{
    /// <summary>
    /// Lifecycle shell for the shared <see cref="WorldPresenter"/>. It builds the core, calls
    /// <see cref="WorldPresenter.Frame"/> once per Unity frame and disposes the core on destroy.
    /// The frame order itself (session gate, input, binder tick, frame advance, reset on
    /// reconnect) lives in <see cref="WorldPresenter"/>, not here.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetworkWorldPresenter : MonoBehaviour
    {
        [SerializeField]
        private NetworkInputSender inputSender;

        /// <summary>The input shell this presenter binds on <c>Initialize</c>. Optional.</summary>
        public NetworkInputSender InputSender
        {
            get => inputSender;
            set => inputSender = value;
        }

        /// <summary>The shared core; null before <c>Initialize</c> and after destroy.</summary>
        public WorldPresenter Core { get; private set; }

        /// <summary>Starts presenting <paramref name="client"/> through <paramref name="binder"/>.</summary>
        public void Initialize(NetworkClient client, WorldViewBinder binder, LocalMovePredictor predictor = null) =>
            Initialize(new NetworkClientPresentationSession(client), binder, predictor);

        /// <summary>
        /// Starts presenting <paramref name="session"/> through <paramref name="binder"/>. A
        /// previous core is disposed first. <paramref name="predictor"/> must be the one
        /// <paramref name="binder"/> was built with, or null.
        /// </summary>
        public void Initialize(IPresentationSession session, WorldViewBinder binder, LocalMovePredictor predictor = null)
        {
            Core?.Dispose();
            Core = null;
            Core = new WorldPresenter(session, binder, predictor);
            if (inputSender != null)
            {
                inputSender.Bind(Core);
            }
        }

        private void Update() => Step(Time.unscaledDeltaTime);

        // Unscaled time: the binder's clock is a stopwatch, so a paused or slowed Time.timeScale
        // must not change how fast a snapshot interval is consumed.
        internal void Step(float deltaSeconds)
        {
            if (Core == null)
            {
                return;
            }

            if (inputSender != null)
            {
                inputSender.SyncSettings();
            }

            Core.Frame(deltaSeconds);
        }

        private void OnDestroy() => Shutdown();

        // Unity calls OnDestroy in Edit Mode only for components marked ExecuteAlways, so the
        // EditMode tests call this directly and then destroy the object.
        internal void Shutdown()
        {
            Core?.Dispose();
            Core = null;
        }
    }
}
