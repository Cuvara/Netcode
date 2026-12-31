using System;
using Cuvara.Netcode.Presentation.Animation;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Entities
{
    /// <summary>
    /// Thin adapter from a <see cref="NetworkEntity"/>'s pose to Animator parameters. It owns no
    /// rule of its own: the once-per-occurrence decision lives in the engine-free
    /// <see cref="ActionRetriggerTracker"/>, so a headless test and this component agree on when an
    /// attack counts as a new attack.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why an int plus a trigger.</b> The int (<see cref="actionParameter"/>) carries the level
    /// state "what is the entity doing" and lets a state machine branch on it. The trigger
    /// (<see cref="retriggerParameter"/>) carries the edge "the same action started again", which
    /// an int alone cannot show: Attacking to Attacking leaves the int unchanged.
    /// </para>
    /// <para>
    /// <b>Why nothing is written for Unspecified.</b> The wire sends Unspecified for "no action in
    /// this snapshot", never for idle. Writing it would snap a swinging character back to the
    /// parameter's zero, so the bridge keeps what the Animator already shows.
    /// </para>
    /// <para>
    /// The component works without an Animator (the report still happens and is counted), which
    /// keeps a prefab without a rig, or a headless server-style view, free of null checks.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkEntity))]
    public sealed class NetworkAnimatorBridge : MonoBehaviour, IEntityAnimationReceiver
    {
        [SerializeField]
        private Animator animator;

        [SerializeField]
        private string actionParameter = "Action";

        [SerializeField]
        private string retriggerParameter = "ActionRetrigger";

        private readonly ActionRetriggerTracker _tracker = new ActionRetriggerTracker();

        private Action<NetworkEntity> _onSpawned;
        private Action<NetworkEntity> _onPose;
        private Action<NetworkEntity> _onDespawned;

        private NetworkEntity _entity;
        private bool _bound;

        // Parameter cache. It is valid only for the Animator and controller it was built from,
        // so a swapped controller (a pooled view re-skinned) rebuilds it instead of writing blind.
        private Animator _cachedAnimator;
        private RuntimeAnimatorController _cachedController;
        private int _actionHash;
        private bool _hasAction;
        private int _retriggerHash;
        private bool _hasRetrigger;

        /// <summary>
        /// The Animator that receives the parameters. Null means "report only". Setting it drops
        /// the parameter cache so the next report reads the new controller.
        /// </summary>
        public Animator Animator
        {
            get => animator;
            set
            {
                animator = value;
                InvalidateCache();
            }
        }

        /// <summary>How many times <see cref="OnAction"/> ran. A held action must not raise it.</summary>
        public int ActionReports { get; private set; }

        /// <summary>
        /// How many of those reports had <c>retriggered == true</c>, that is, how many times a
        /// running action started over (one per attack after the first).
        /// </summary>
        public int Retriggers { get; private set; }

        /// <summary>
        /// Raised on every report, before the Animator is written, so a test or a sound layer can
        /// follow the same once-per-occurrence stream the Animator sees.
        /// </summary>
        public event Action<EntityAction, bool> ActionReported;

        private void Awake()
        {
            ResolveAnimator();
        }

        private void OnEnable()
        {
            Bind();
        }

        private void OnDisable()
        {
            Unbind();
        }

        /// <summary>
        /// Finds the entity, subscribes to it and forgets the shown action. It is idempotent and
        /// internal because Unity runs <c>OnEnable</c> in Edit Mode only for ExecuteAlways
        /// components, so an EditMode test calls it directly.
        /// </summary>
        /// <remarks>
        /// The tracker is reset here because a disabled bridge misses poses: the shown state it
        /// kept would be stale, and a stale seq could swallow or invent a retrigger.
        /// </remarks>
        internal void Bind()
        {
            if (_bound)
            {
                return;
            }

            ResolveAnimator();
            _entity = GetComponent<NetworkEntity>();
            if (_entity == null)
            {
                return;
            }

            _onSpawned ??= HandleSpawnedOrDespawned;
            _onPose ??= HandlePose;
            _onDespawned ??= HandleSpawnedOrDespawned;

            _tracker.Reset();
            _entity.Spawned += _onSpawned;
            _entity.PoseChanged += _onPose;
            _entity.Despawned += _onDespawned;
            _bound = true;
        }

        /// <summary>Unsubscribes from the entity. Safe to call when not bound.</summary>
        internal void Unbind()
        {
            if (!_bound)
            {
                return;
            }

            if (_entity != null)
            {
                _entity.Spawned -= _onSpawned;
                _entity.PoseChanged -= _onPose;
                _entity.Despawned -= _onDespawned;
            }

            _bound = false;
        }

        /// <summary>
        /// Counts the report, raises <see cref="ActionReported"/> and writes the Animator.
        /// Public so a custom driver, or a test, can feed the same path without a NetworkEntity.
        /// </summary>
        /// <param name="action">The action now shown.</param>
        /// <param name="retriggered">
        /// True when the entity was already in <paramref name="action"/> and started it over.
        /// </param>
        public void OnAction(EntityAction action, bool retriggered)
        {
            ActionReports++;
            if (retriggered)
            {
                Retriggers++;
            }

            ActionReported?.Invoke(action, retriggered);

            if (!EnsureCache())
            {
                return;
            }

            // Unspecified is "the server sent no action": keep what the Animator shows.
            if (action != EntityAction.Unspecified && _hasAction)
            {
                animator.SetInteger(_actionHash, (int)action);
            }

            if (retriggered && _hasRetrigger)
            {
                animator.SetTrigger(_retriggerHash);
            }
        }

        private void HandleSpawnedOrDespawned(NetworkEntity entity)
        {
            // A recycled view starts a new entity: its first pose must not be judged against
            // the previous occupant's last action and seq.
            _tracker.Reset();
        }

        private void HandlePose(NetworkEntity entity)
        {
            if (_tracker.Observe(entity.Action, entity.ActionSeq, out bool retriggered))
            {
                OnAction(entity.Action, retriggered);
            }
        }

        private void ResolveAnimator()
        {
            if (animator == null)
            {
                animator = GetComponentInChildren<Animator>();
            }
        }

        private void InvalidateCache()
        {
            _cachedAnimator = null;
            _cachedController = null;
            _hasAction = false;
            _hasRetrigger = false;
        }

        /// <summary>
        /// True when an Animator with a controller is ready to write. Rebuilds the parameter
        /// cache only when the Animator or its controller changed, so a steady pose stream
        /// allocates nothing and logs nothing.
        /// </summary>
        private bool EnsureCache()
        {
            // A destroyed Animator compares equal to null, so this also covers "no rig".
            if (animator == null || !animator.isActiveAndEnabled)
            {
                return false;
            }

            var controller = animator.runtimeAnimatorController;
            if (controller == null)
            {
                return false;
            }

            if (ReferenceEquals(_cachedAnimator, animator) && ReferenceEquals(_cachedController, controller))
            {
                return true;
            }

            _hasAction = false;
            _hasRetrigger = false;
            _actionHash = Animator.StringToHash(actionParameter ?? string.Empty);
            _retriggerHash = Animator.StringToHash(retriggerParameter ?? string.Empty);

            // Existence is checked once here because SetInteger on a missing parameter logs a
            // warning on every call, which would flood the console at the pose rate.
            var parameters = animator.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.nameHash == _actionHash && parameter.type == AnimatorControllerParameterType.Int)
                {
                    _hasAction = true;
                }
                else if (parameter.nameHash == _retriggerHash && parameter.type == AnimatorControllerParameterType.Trigger)
                {
                    _hasRetrigger = true;
                }
            }

            _cachedAnimator = animator;
            _cachedController = controller;
            return true;
        }
    }
}
