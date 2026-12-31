namespace Cuvara.Netcode.View
{
    /// <summary>
    /// An OPTIONAL companion to <see cref="IEntityView"/> for views that render an entity's
    /// height. Implement it alongside <see cref="IEntityView"/>; <see cref="WorldViewBinder"/>
    /// detects it and calls <see cref="SetState"/> beside every
    /// <see cref="IEntityView.SetState"/>, exactly as it does for <see cref="IEntityPoseView"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why this is a separate interface and not a new argument on
    /// <see cref="IEntityView.SetState"/>.</b> The reasoning is the one written down on
    /// <see cref="IEntityPoseView"/>: widening <c>IEntityView</c> compiles the day it lands and
    /// then bills every other package that implements it, in independently versioned
    /// repositories. A view that renders on the ground plane needs no change at all, ever.
    /// </para>
    /// <para>
    /// <b>Order and duplication.</b> The two calls are adjacent and always in this order:
    /// <c>IEntityView.SetState</c> first, then this one, with the same x, y, hp and maxHp. This
    /// call is the one that carries the full state. A view that implements both can therefore
    /// treat the second call as authoritative and use the first one only for what it does not
    /// repeat. <see cref="GameObjectEntityView"/> does this: once it has received a call here,
    /// its <c>IEntityView.SetState</c> stops writing the position.
    /// </para>
    /// <para>
    /// <b>Frame of reference.</b> <c>x</c>, <c>y</c> and <c>z</c> are in the server's Z-up
    /// frame: X and Y are horizontal and Z is the height of the entity's feet. Z is 0 for a
    /// planar entity. A renderer maps them to Unity as <c>(x, z, y)</c>; see
    /// <c>Documentation~/INTERPOLATION.md</c>, "Height (Z) and the Unity axis mapping".
    /// </para>
    /// </remarks>
    public interface IEntityStateView
    {
        /// <summary>
        /// Latest position, with height, and health for an already-spawned id.
        /// </summary>
        /// <param name="id">Entity id, as given to <see cref="IEntityView.Spawn"/>.</param>
        /// <param name="x">Horizontal position on the server's X axis.</param>
        /// <param name="y">Horizontal position on the server's Y axis.</param>
        /// <param name="z">
        /// Height of the entity's feet on the server's Z axis. For the local player this is the
        /// predicted height; for a remote entity it is the interpolated height.
        /// </param>
        /// <param name="hp">Current health.</param>
        /// <param name="maxHp">Maximum health.</param>
        void SetState(string id, float x, float y, float z, int hp, int maxHp);
    }
}
