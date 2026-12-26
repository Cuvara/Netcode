using Cuvara.Netcode.GameObjects.Pooling;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Tests.PlayMode
{
    /// <summary>
    /// Test view component. Counts every pool hook call and stands in for the per-entity state a
    /// real view carries. It lives in its own file because Unity wants a MonoBehaviour class
    /// name to match its file name.
    /// </summary>
    public sealed class PooledViewProbe : MonoBehaviour, IPooledViewReset
    {
        /// <summary>Stands for per-entity state. The probe clears it when the view returns to the pool.</summary>
        public int Mutable;

        public int AcquiredCalls;
        public int ReturnedCalls;

        public void OnAcquiredFromPool() => AcquiredCalls++;

        public void OnReturnedToPool()
        {
            ReturnedCalls++;
            Mutable = 0;
        }
    }
}
