using System;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Presentation.Overlay;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Overlay
{
    /// <summary>
    /// Thin shell that owns the engine-free <see cref="HudViewModel"/> and refreshes it once per
    /// frame. A view binds to <see cref="Model"/>; the projection from the world lives in the
    /// model, not here.
    /// </summary>
    /// <remarks>
    /// <see cref="Model"/> exists from construction, so a view can bind before
    /// <c>Initialize</c> runs. Before then, and after destroy, <c>Update</c> refreshes nothing.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class HudViewModelDriver : MonoBehaviour
    {
        private IPresentationSession _session;
        private Func<NetworkClientState> _stateSource;
        private WorldPresenter _subscribedCore;

        /// <summary>The view model a HUD view binds to; never null.</summary>
        public HudViewModel Model { get; } = new HudViewModel();

        /// <summary>
        /// Starts refreshing <see cref="Model"/> from <paramref name="client"/>. When
        /// <paramref name="presenter"/> is given and already initialized, the model is reset on every
        /// new session.
        /// </summary>
        /// <remarks>
        /// The new-session subscription is on the presenter's core as it is at this call.
        /// <c>NetworkWorldPresenter.Initialize</c> builds a new core, so call this method again after
        /// each <c>NetworkWorldPresenter.Initialize</c>; otherwise the model stays subscribed to the
        /// old core and misses the next session's reset.
        /// </remarks>
        public void Initialize(NetworkClient client, NetworkWorldPresenter presenter = null)
        {
            if (client == null)
            {
                throw new ArgumentNullException(nameof(client));
            }

            Initialize(new NetworkClientPresentationSession(client), () => client.State, presenter);
        }

        /// <summary>
        /// Starts refreshing <see cref="Model"/> from <paramref name="session"/>, with
        /// <paramref name="stateSource"/> as the connection state. The model is reset first, so one
        /// session's values never show for the next.
        /// </summary>
        /// <param name="session">The session to read.</param>
        /// <param name="stateSource">Returns the current connection state.</param>
        /// <param name="presenter">
        /// Optional. Initialize it first: its core is what raises the new-session event; an
        /// uninitialized presenter is ignored.
        /// </param>
        public void Initialize(IPresentationSession session, Func<NetworkClientState> stateSource, NetworkWorldPresenter presenter = null)
        {
            Unsubscribe();
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _stateSource = stateSource ?? throw new ArgumentNullException(nameof(stateSource));
            Model.ResetSession();

            var core = presenter != null ? presenter.Core : null;
            if (core != null)
            {
                core.SessionBegan += Model.ResetSession;
                _subscribedCore = core;
            }
        }

        private void Update()
        {
            if (_session != null)
            {
                Model.Refresh(_session, _stateSource());
            }
        }

        private void OnDestroy()
        {
            Unsubscribe();
            _session = null;
            _stateSource = null;
        }

        private void Unsubscribe()
        {
            if (_subscribedCore != null)
            {
                _subscribedCore.SessionBegan -= Model.ResetSession;
                _subscribedCore = null;
            }
        }
    }
}
