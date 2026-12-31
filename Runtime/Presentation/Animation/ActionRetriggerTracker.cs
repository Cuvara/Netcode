using SimAction = Shared.GameLogic.Components.EntityAction;

namespace Cuvara.Netcode.Presentation.Animation
{
    /// <summary>
    /// The once-per-occurrence rule for entity actions, free of any engine type. One instance
    /// per bound entity; it decides when <see cref="IEntityAnimationReceiver.OnAction"/> must
    /// be called and with which <c>retriggered</c> value.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the rule of UnityDots <c>EntityPoseViewSystem</c>, moved out of ECS so a
    /// GameObject view can use it. It must live per ENTITY, not on the pooled view: a recycled
    /// view would otherwise compare a new entity against the previous one's counter. Call
    /// <see cref="Reset"/> when the entity despawns or the view returns to its pool.
    /// </para>
    /// <para>
    /// The sequence counter is compared with INEQUALITY, never greater-than: it wraps at 2^32
    /// and resets on respawn or server restart, so <c>seq &gt; shown</c> would stop retriggering
    /// for four billion actions after one wrap.
    /// </para>
    /// </remarks>
    public sealed class ActionRetriggerTracker
    {
        /// <summary>True once <see cref="Observe"/> has recorded a state since the last <see cref="Reset"/>.</summary>
        public bool IsInitialised { get; private set; }

        /// <summary>The action reported last. Meaningful only while <see cref="IsInitialised"/>.</summary>
        public SimAction ShownAction { get; private set; }

        /// <summary>The action counter reported last. Meaningful only while <see cref="IsInitialised"/>.</summary>
        public uint ShownActionSeq { get; private set; }

        /// <summary>
        /// Feeds one frame's action and counter. Returns true when the caller must report: the
        /// action changed, or the entity re-entered the same action. Records the shown state
        /// either way.
        /// </summary>
        /// <param name="action">The entity's current action.</param>
        /// <param name="actionSeq">
        /// The entity's action counter. Zero means the server does not send one, so zero never
        /// retriggers: treating it as an edge would replay on every frame of such a server.
        /// </param>
        /// <param name="retriggered">
        /// True only for a re-entry of the SAME action with a different counter. False on the
        /// first report and on a transition to a new action: the receiver plays that one anyway,
        /// and true there would double-trigger.
        /// </param>
        public bool Observe(SimAction action, uint actionSeq, out bool retriggered)
        {
            bool actionChanged = !IsInitialised || ShownAction != action;
            retriggered = actionSeq != 0 && IsInitialised && ShownActionSeq != actionSeq && ShownAction == action;

            if (!actionChanged && !retriggered) return false;

            IsInitialised = true;
            ShownAction = action;
            ShownActionSeq = actionSeq;
            return true;
        }

        /// <summary>
        /// Forgets the shown state. The next <see cref="Observe"/> reports a change and never a
        /// retrigger.
        /// </summary>
        public void Reset()
        {
            IsInitialised = false;
            ShownAction = default;
            ShownActionSeq = 0;
        }
    }
}
