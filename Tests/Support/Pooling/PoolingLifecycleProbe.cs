using System;
using System.Collections.Generic;
using Cuvara.Netcode.GameObjects.Pooling;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling.Tests.Support
{
    /// <summary>
    /// Test view component. Counts every pool hook call, records what the instance looked like
    /// when the hook ran, and can mutate or throw on demand. It lives in its own file because
    /// Unity wants a MonoBehaviour class name to match its file name. The support assembly is
    /// runtime-compatible because Unity cannot attach components from editor-only assemblies.
    /// </summary>
    public sealed class PoolingLifecycleProbe : MonoBehaviour, IPooledViewReset
    {
        /// <summary>When not null, every hook call appends a line. Set by the test fixture.</summary>
        public static List<string> Sink;

        /// <summary>Tells prefabs apart: copied from the template into every clone.</summary>
        public string Label = "probe";

        /// <summary>Stands for per-entity state a real view would carry. Reset on return.</summary>
        public int Mutable;

        /// <summary>Throw from <see cref="OnAcquiredFromPool"/> after recording the call.</summary>
        public bool ThrowOnAcquire;

        /// <summary>Throw from <see cref="OnReturnedToPool"/> after recording the call.</summary>
        public bool ThrowOnReturn;

        public int AcquiredCalls;
        public int ReturnedCalls;

        public bool ActiveAtAcquire;
        public bool ActiveAtReturn;
        public Vector3 PositionAtAcquire;

        public void OnAcquiredFromPool()
        {
            AcquiredCalls++;
            ActiveAtAcquire = gameObject.activeSelf;
            PositionAtAcquire = transform.position;
            Sink?.Add("reset.acquired:" + Label);
            if (ThrowOnAcquire) throw new InvalidOperationException("probe boom acquire");
        }

        public void OnReturnedToPool()
        {
            ReturnedCalls++;
            ActiveAtReturn = gameObject.activeSelf;
            Mutable = 0;
            Sink?.Add("reset.returned:" + Label);
            if (ThrowOnReturn) throw new InvalidOperationException("probe boom return");
        }
    }
}
