#if UNITY_5_3_OR_NEWER
using UnityEngine;

namespace Cuvara.Netcode.Client
{
    /// <summary>Unity asset wrapper for reference-only connection settings; no field holds a secret.</summary>
    [CreateAssetMenu(menuName = "Cuvara/Netcode/Connection Profile", fileName = "ConnectionProfile")]
    public sealed class ConnectionProfile : ScriptableObject
    {
        [SerializeField] private ConnectionProfileData data = new ConnectionProfileData();
        /// <summary>Gets the profile data. The Nakama key field is a reference name, never a key value.</summary>
        public ConnectionProfileData Data => data;
    }
}
#endif
