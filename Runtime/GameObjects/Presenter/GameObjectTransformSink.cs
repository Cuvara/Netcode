using System.Collections.Generic;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.View;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects
{
    /// <summary>
    /// The GameObject <see cref="ITransformSink"/>: the one place a networked GameObject's
    /// transform is written. Wire space comes in, Unity space is written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server's frame is Z-up: X and Y are horizontal and Z is the height of the feet. They
    /// map to Unity as <c>(x, z + <see cref="PivotHeight"/>, y)</c>, the same mapping as
    /// <see cref="GameObjectEntityView"/>.
    /// </para>
    /// <para>
    /// Transforms are keyed by the server entity id and by nothing else. An id that was never
    /// registered, or was removed, is ignored: a late write for a despawned entity is not an
    /// error. The sink never destroys a transform; whoever registered it owns its lifetime.
    /// </para>
    /// </remarks>
    public sealed class GameObjectTransformSink : ITransformSink
    {
        private readonly Dictionary<string, Transform> _transforms = new Dictionary<string, Transform>();

        /// <summary>
        /// Height from a pivot to the feet, in world units. Defaults to
        /// <see cref="GameObjectEntityView.PivotHeight"/>. Set it to 0 for a prefab whose
        /// pivot is at its feet.
        /// </summary>
        public float PivotHeight { get; set; } = GameObjectEntityView.PivotHeight;

        /// <summary>Number of registered transforms.</summary>
        public int Count => _transforms.Count;

        /// <summary>
        /// Starts routing writes for <paramref name="id"/> to <paramref name="transform"/>. A
        /// second registration of the same id replaces the first. A null or empty id, or a
        /// null transform, is ignored.
        /// </summary>
        public void Register(string id, Transform transform)
        {
            if (string.IsNullOrEmpty(id) || transform == null)
            {
                return;
            }

            _transforms[id] = transform;
        }

        /// <summary>Stops routing writes for <paramref name="id"/>. Unknown ids are ignored.</summary>
        public void Unregister(string id)
        {
            if (id != null)
            {
                _transforms.Remove(id);
            }
        }

        /// <inheritdoc />
        public void SetPosition(string id, float x, float y, float z)
        {
            if (TryGet(id, out var transform))
            {
                transform.position = new Vector3(x, z + PivotHeight, y);
            }
        }

        /// <inheritdoc />
        /// <remarks>A zero facing is the wire's "not sent": nothing is written.</remarks>
        public void SetFacing(string id, uint facingBrad)
        {
            if (TryGet(id, out var transform) && FacingCodec.TryToUnityYaw(facingBrad, out float yaw))
            {
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        /// <inheritdoc />
        public void Remove(string id) => Unregister(id);

        private bool TryGet(string id, out Transform transform)
        {
            transform = null;
            return id != null && _transforms.TryGetValue(id, out transform) && transform != null;
        }
    }
}
