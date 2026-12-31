using System.ComponentModel;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.World;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Presentation.Overlay
{
    /// <summary>
    /// The HUD's observable state: the local player's health, the current target and the
    /// connection state, in MVVM style (a view binds to the properties, nothing pushes into a view).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Engine-free on purpose, so it is tested headless and any UI technology (UI Toolkit, uGUI,
    /// IMGUI) can bind it. <see cref="Refresh(WorldState, string, NetworkClientState)"/> reads the
    /// merged world once per call, normally once per frame from the presentation driver. It is a
    /// pure projection: it never writes to the world and holds no reference to it.
    /// </para>
    /// <para>
    /// <b>Change notification.</b> <see cref="PropertyChanged"/> fires once for each property whose
    /// value actually changed, so a frame that sees the same world raises nothing. The event
    /// arguments are cached, so a refresh allocates nothing. Handlers run synchronously on the
    /// calling thread; drive the model from the main thread.
    /// </para>
    /// <para>
    /// <b>Target.</b> The model does not choose a target. A caller sets one with
    /// <see cref="SetTarget"/>; the model then tracks that entity's state and clears the target
    /// itself when the entity leaves the world (a lost target).
    /// </para>
    /// </remarks>
    public sealed class HudViewModel : INotifyPropertyChanged
    {
        private static readonly PropertyChangedEventArgs LocalHpArgs = new PropertyChangedEventArgs(nameof(LocalHp));
        private static readonly PropertyChangedEventArgs LocalMaxHpArgs = new PropertyChangedEventArgs(nameof(LocalMaxHp));
        private static readonly PropertyChangedEventArgs LocalHealthFractionArgs = new PropertyChangedEventArgs(nameof(LocalHealthFraction));
        private static readonly PropertyChangedEventArgs HasLocalArgs = new PropertyChangedEventArgs(nameof(HasLocal));
        private static readonly PropertyChangedEventArgs TargetIdArgs = new PropertyChangedEventArgs(nameof(TargetId));
        private static readonly PropertyChangedEventArgs HasTargetArgs = new PropertyChangedEventArgs(nameof(HasTarget));
        private static readonly PropertyChangedEventArgs TargetTypeArgs = new PropertyChangedEventArgs(nameof(TargetType));
        private static readonly PropertyChangedEventArgs TargetHpArgs = new PropertyChangedEventArgs(nameof(TargetHp));
        private static readonly PropertyChangedEventArgs TargetMaxHpArgs = new PropertyChangedEventArgs(nameof(TargetMaxHp));
        private static readonly PropertyChangedEventArgs TargetHealthFractionArgs = new PropertyChangedEventArgs(nameof(TargetHealthFraction));
        private static readonly PropertyChangedEventArgs ConnectionStateArgs = new PropertyChangedEventArgs(nameof(ConnectionState));
        private static readonly PropertyChangedEventArgs IsInWorldArgs = new PropertyChangedEventArgs(nameof(IsInWorld));
        private static readonly PropertyChangedEventArgs IsReconnectingArgs = new PropertyChangedEventArgs(nameof(IsReconnecting));

        private int _localHp;
        private int _localMaxHp;
        private float _localHealthFraction;
        private bool _hasLocal;
        private string _targetId;
        private string _targetType;
        private int _targetHp;
        private int _targetMaxHp;
        private float _targetHealthFraction;
        private NetworkClientState _connectionState;

        /// <summary>Raised after a property value changed; never raised for a no-op refresh.</summary>
        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>The local avatar's current hit points; zero while <see cref="HasLocal"/> is false.</summary>
        public int LocalHp => _localHp;

        /// <summary>The local avatar's maximum hit points; zero while <see cref="HasLocal"/> is false.</summary>
        public int LocalMaxHp => _localMaxHp;

        /// <summary>
        /// <see cref="LocalHp"/> over <see cref="LocalMaxHp"/>, clamped to 0..1; zero when
        /// <see cref="LocalMaxHp"/> is not positive.
        /// </summary>
        public float LocalHealthFraction => _localHealthFraction;

        /// <summary>True while the local avatar is in the world.</summary>
        public bool HasLocal => _hasLocal;

        /// <summary>The id of the current target; null means no target.</summary>
        public string TargetId => _targetId;

        /// <summary>True while a target is set.</summary>
        public bool HasTarget => _targetId != null;

        /// <summary>
        /// The target's entity type (for example <c>"mob"</c>); null while there is no target or its
        /// values have not been read yet.
        /// </summary>
        public string TargetType => _targetType;

        /// <summary>The target's current hit points; zero while there is no target.</summary>
        public int TargetHp => _targetHp;

        /// <summary>The target's maximum hit points; zero while there is no target.</summary>
        public int TargetMaxHp => _targetMaxHp;

        /// <summary>
        /// <see cref="TargetHp"/> over <see cref="TargetMaxHp"/>, clamped to 0..1; zero when
        /// <see cref="TargetMaxHp"/> is not positive.
        /// </summary>
        public float TargetHealthFraction => _targetHealthFraction;

        /// <summary>The connection state passed to the last refresh; <c>Disconnected</c> before any.</summary>
        public NetworkClientState ConnectionState => _connectionState;

        /// <summary>True while <see cref="ConnectionState"/> is <c>InWorld</c>.</summary>
        public bool IsInWorld => _connectionState == NetworkClientState.InWorld;

        /// <summary>
        /// True while <see cref="ConnectionState"/> is <c>Reconnecting</c>, the pause between
        /// automatic reconnect rounds. The states a round walks (<c>Authenticating</c>,
        /// <c>Assigning</c>, <c>Joining</c>) are also used by a first connect, so they are not
        /// reported as reconnecting.
        /// </summary>
        public bool IsReconnecting => _connectionState == NetworkClientState.Reconnecting;

        /// <summary>
        /// Selects the entity whose state the target properties follow. A null or empty id clears
        /// the target. Setting the id already set changes nothing.
        /// </summary>
        /// <param name="id">The target's entity id.</param>
        /// <remarks>
        /// The target's values update on the next refresh, not here, and a target that is not in the world
        /// at that refresh is cleared. Until then
        /// <see cref="TargetType"/> and the health values stay at their cleared state.
        /// </remarks>
        public void SetTarget(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                ClearTarget();
                return;
            }

            if (string.Equals(_targetId, id, System.StringComparison.Ordinal))
            {
                return;
            }

            // A different target: drop the previous entity's values so they never show under the new id.
            var hadTarget = _targetId != null;
            _targetId = id;
            Raise(TargetIdArgs);
            if (!hadTarget)
            {
                Raise(HasTargetArgs);
            }

            SetTargetValues(null, 0, 0);
        }

        /// <summary>Clears the target and its values. Does nothing when there is no target.</summary>
        public void ClearTarget()
        {
            if (_targetId == null)
            {
                return;
            }

            _targetId = null;
            Raise(TargetIdArgs);
            Raise(HasTargetArgs);
            SetTargetValues(null, 0, 0);
        }

        /// <summary>
        /// Projects the world onto the model. Reads the local entity and the target through
        /// <see cref="WorldState.TryGet"/>, clears the target when it is no longer in the world, and
        /// records <paramref name="state"/>. A null <paramref name="world"/> counts as an empty world.
        /// </summary>
        /// <param name="world">The merged world; may be null before the first join.</param>
        /// <param name="localId">The local avatar's entity id; null or empty means none.</param>
        /// <param name="state">The client's current connection state.</param>
        public void Refresh(WorldState world, string localId, NetworkClientState state)
        {
            SetConnectionState(state);

            EntitySnapshotData local = default;
            var hasLocal = world != null
                && !string.IsNullOrEmpty(localId)
                && world.TryGet(localId, out local);
            SetLocal(hasLocal, hasLocal ? local.Hp : 0, hasLocal ? local.MaxHp : 0);

            if (_targetId == null)
            {
                return;
            }

            if (world != null && world.TryGet(_targetId, out var target))
            {
                SetTargetValues(target.Type, target.Hp, target.MaxHp);
            }
            else
            {
                // The target is not in the world: lost, or never there. Either way no target remains.
                ClearTarget();
            }
        }

        /// <summary>
        /// Refreshes from a presentation session: its world and local user id, with
        /// <paramref name="state"/> as the connection state. A null session counts as an empty world.
        /// </summary>
        /// <param name="session">The session to read; may be null.</param>
        /// <param name="state">The client's current connection state.</param>
        public void Refresh(IPresentationSession session, NetworkClientState state)
        {
            if (session == null)
            {
                Refresh(null, null, state);
                return;
            }

            Refresh(session.World, session.UserId, state);
        }

        /// <summary>
        /// Clears the local and target values when a new session begins, so one session's health
        /// never shows in the next. The connection state is kept: it is not session data.
        /// Subscribe to <see cref="WorldPresenter.SessionBegan"/>.
        /// </summary>
        public void ResetSession()
        {
            ClearTarget();
            SetLocal(false, 0, 0);
        }

        private void SetLocal(bool hasLocal, int hp, int maxHp)
        {
            if (_hasLocal != hasLocal)
            {
                _hasLocal = hasLocal;
                Raise(HasLocalArgs);
            }

            if (_localHp != hp)
            {
                _localHp = hp;
                Raise(LocalHpArgs);
            }

            if (_localMaxHp != maxHp)
            {
                _localMaxHp = maxHp;
                Raise(LocalMaxHpArgs);
            }

            var fraction = Fraction(hp, maxHp);
            if (_localHealthFraction != fraction)
            {
                _localHealthFraction = fraction;
                Raise(LocalHealthFractionArgs);
            }
        }

        private void SetTargetValues(string type, int hp, int maxHp)
        {
            if (!string.Equals(_targetType, type, System.StringComparison.Ordinal))
            {
                _targetType = type;
                Raise(TargetTypeArgs);
            }

            if (_targetHp != hp)
            {
                _targetHp = hp;
                Raise(TargetHpArgs);
            }

            if (_targetMaxHp != maxHp)
            {
                _targetMaxHp = maxHp;
                Raise(TargetMaxHpArgs);
            }

            var fraction = Fraction(hp, maxHp);
            if (_targetHealthFraction != fraction)
            {
                _targetHealthFraction = fraction;
                Raise(TargetHealthFractionArgs);
            }
        }

        private void SetConnectionState(NetworkClientState state)
        {
            if (_connectionState == state)
            {
                return;
            }

            var wasInWorld = IsInWorld;
            var wasReconnecting = IsReconnecting;
            _connectionState = state;
            Raise(ConnectionStateArgs);
            if (wasInWorld != IsInWorld)
            {
                Raise(IsInWorldArgs);
            }

            if (wasReconnecting != IsReconnecting)
            {
                Raise(IsReconnectingArgs);
            }
        }

        private static float Fraction(int hp, int maxHp)
        {
            if (maxHp <= 0)
            {
                return 0f;
            }

            var fraction = (float)hp / maxHp;
            if (fraction < 0f)
            {
                return 0f;
            }

            return fraction > 1f ? 1f : fraction;
        }

        private void Raise(PropertyChangedEventArgs args) => PropertyChanged?.Invoke(this, args);
    }
}
