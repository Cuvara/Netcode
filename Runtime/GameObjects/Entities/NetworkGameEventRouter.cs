using System;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Snapshot;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities
{
    /// <summary>
    /// Lifecycle shell for the <see cref="GameEventRouter"/>. It feeds each received snapshot to
    /// the router and flushes it once per Unity frame, after the world has been presented.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Thin by design (decision record 0001, rule 5): it subscribes, forwards and unsubscribes.
    /// Which entity an event reaches, and when it is dropped, is decided by
    /// <see cref="GameEventRouter"/>.
    /// </para>
    /// <para>
    /// <b>Why <c>LateUpdate</c>.</b> <see cref="NetworkWorldPresenter"/> ticks the binder in
    /// <c>Update</c>, and that tick is what spawns an entity's view. Flushing in <c>LateUpdate</c>
    /// runs after every <c>Update</c> of the frame, so an event that arrived in the same snapshot
    /// as the spawn finds its entity. It does not depend on script execution order.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class NetworkGameEventRouter : MonoBehaviour
    {
        private Action<Action<ResolvedSnapshot>> _unsubscribeSnapshots;
        private WorldPresenter _presenter;
        private Action<ResolvedSnapshot> _onSnapshot;
        private Action _onSessionBegan;

        /// <summary>The router this component drives; null before <c>Initialize</c> and after destroy.</summary>
        public GameEventRouter Router { get; private set; }

        /// <summary>
        /// Starts feeding <paramref name="router"/> from <paramref name="client"/>. A previous
        /// binding is released first. When <paramref name="presenter"/> is given, the router's queue
        /// is cleared whenever a new session begins, so events of a dead session are not delivered
        /// into the next one.
        /// </summary>
        /// <param name="client">The snapshot source. May be null when something else calls <c>Enqueue</c>.</param>
        /// <param name="router">The router to feed; required.</param>
        /// <param name="presenter">Optional session boundary source.</param>
        /// <exception cref="ArgumentNullException"><paramref name="router"/> is null.</exception>
        public void Initialize(NetworkClient client, GameEventRouter router, WorldPresenter presenter = null)
        {
            if (client == null)
            {
                Initialize(null, null, router, presenter);
                return;
            }

            Initialize(
                handler => client.SnapshotReceived += handler,
                handler => client.SnapshotReceived -= handler,
                router,
                presenter);
        }

        // The seam the EditMode tests use: a NetworkClient needs a transport stack to build, a pair
        // of delegates does not. The public overload above is a one-line adapter over it.
        internal void Initialize(
            Action<Action<ResolvedSnapshot>> subscribe,
            Action<Action<ResolvedSnapshot>> unsubscribe,
            GameEventRouter router,
            WorldPresenter presenter)
        {
            if (router == null)
            {
                throw new ArgumentNullException(nameof(router));
            }

            Unsubscribe();

            Router = router;
            _presenter = presenter;
            _onSnapshot = router.Enqueue;
            _onSessionBegan = router.Clear;

            if (subscribe != null)
            {
                subscribe(_onSnapshot);
                _unsubscribeSnapshots = unsubscribe;
            }

            if (_presenter != null)
            {
                _presenter.SessionBegan += _onSessionBegan;
            }
        }

        private void LateUpdate() => Step();

        internal void Step() => Router?.Flush();

        private void OnDestroy() => Shutdown();

        // Unity calls OnDestroy in Edit Mode only for components marked ExecuteAlways, so the
        // EditMode tests call this directly and then destroy the object.
        internal void Shutdown()
        {
            Unsubscribe();
            Router = null;
        }

        private void Unsubscribe()
        {
            if (_unsubscribeSnapshots != null && _onSnapshot != null)
            {
                _unsubscribeSnapshots(_onSnapshot);
            }

            if (_presenter != null && _onSessionBegan != null)
            {
                _presenter.SessionBegan -= _onSessionBegan;
            }

            _unsubscribeSnapshots = null;
            _presenter = null;
            _onSnapshot = null;
            _onSessionBegan = null;
        }
    }
}
