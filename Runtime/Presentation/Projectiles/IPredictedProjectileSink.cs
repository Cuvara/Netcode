namespace Cuvara.Netcode.Presentation.Projectiles
{
    /// <summary>
    /// Receiver of the lifecycle <see cref="PredictedProjectileTracker"/> derives from the set
    /// of held predictions. The sink looks up the prediction's data (position, velocity) by
    /// spawn sequence itself; the tracker only reports identity and lifecycle.
    /// </summary>
    /// <remarks>A sink must not call back into the tracker from inside a callback.</remarks>
    public interface IPredictedProjectileSink
    {
        /// <summary>A prediction is held for the first time (or again after it ended).</summary>
        void OnBegin(uint spawnSeq);

        /// <summary>A prediction that already began is still held this frame.</summary>
        void OnUpdate(uint spawnSeq);

        /// <summary>
        /// A prediction ended. <paramref name="entityId"/> is the replacing server entity for
        /// <see cref="PredictedProjectileEndReason.HandedOver"/> and null for every other reason.
        /// </summary>
        void OnEnd(uint spawnSeq, PredictedProjectileEndReason reason, string entityId);
    }
}
