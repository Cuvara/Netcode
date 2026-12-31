using Cuvara.Netcode.Presentation.Projectiles;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Projectiles
{
    /// <summary>
    /// Why a predicted projectile's view ended, reported by
    /// <see cref="PredictedProjectileViews.Ended"/>. By the time a handler runs the view is
    /// already back in the pool.
    /// </summary>
    public readonly struct PredictedProjectileEnd
    {
        public PredictedProjectileEnd(
            uint spawnSeq,
            PredictedProjectileEndReason reason,
            string entityId,
            Vector3 lastPosition,
            bool hadView)
        {
            SpawnSeq = spawnSeq;
            Reason = reason;
            EntityId = entityId;
            LastPosition = lastPosition;
            HadView = hadView;
        }

        /// <summary>The <c>InputMessage.spawn_seq</c> the prediction was fired with.</summary>
        public uint SpawnSeq { get; }

        /// <summary>Why the prediction stopped being held.</summary>
        public PredictedProjectileEndReason Reason { get; }

        /// <summary>
        /// The server entity that replaces the prediction. Set only for
        /// <see cref="PredictedProjectileEndReason.HandedOver"/>: a game hands the visual to that
        /// entity's view. Null for every other reason.
        /// </summary>
        public string EntityId { get; }

        /// <summary>Where the view was last drawn, in Unity world space. Zero when <see cref="HadView"/> is false.</summary>
        public Vector3 LastPosition { get; }

        /// <summary>False when the pool gave no view for this shot (unresolved prefab or full budget).</summary>
        public bool HadView { get; }
    }
}
