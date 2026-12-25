namespace Cuvara.Netcode.Presentation
{
    /// <summary>
    /// The one write path for an entity's transform. Every position and facing the presentation
    /// core produces goes through here, keyed by the server entity id; nothing else in a
    /// presentation stack writes a transform.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Wire space in, engine space inside.</b> Arguments are in the server's Z-up frame: X and
    /// Y are the ground plane, Z is the height of the entity's feet. Facing is the wire's biased
    /// 16-bit binary radians. Each engine adapter maps both to its own space (the GameObjects
    /// adapter maps a position to Unity as <c>(x, z, y)</c> and decodes facing with
    /// <see cref="Cuvara.Netcode.Protocol.FacingCodec"/>), so the core never names an engine type.
    /// </para>
    /// <para>
    /// <b>One path, so one owner.</b> Two writers of the same transform fight each other one frame
    /// in two, which reads as jitter and gets debugged as a network problem. Routing every write
    /// through one sink makes the owner of a transform a fact of the wiring, not a convention.
    /// </para>
    /// <para>
    /// An id the sink does not know is a no-op in every method, never an error: views are spawned
    /// by the binder, transforms are registered by the adapter, and the two can briefly disagree.
    /// </para>
    /// </remarks>
    public interface ITransformSink
    {
        /// <summary>Sets an entity's position.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="x">Wire X (ground plane).</param>
        /// <param name="y">Wire Y (ground plane).</param>
        /// <param name="z">Wire Z: the height of the entity's feet; 0 for a planar entity.</param>
        void SetPosition(string id, float x, float y, float z);

        /// <summary>Sets an entity's facing.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="facingBrad">
        /// Wire facing in biased binary radians. Zero means not sent: the sink writes nothing and
        /// the entity keeps the facing it was showing.
        /// </param>
        void SetFacing(string id, uint facingBrad);

        /// <summary>The entity left the view; the sink forgets <paramref name="id"/>.</summary>
        /// <param name="id">The server entity id.</param>
        void Remove(string id);
    }
}
