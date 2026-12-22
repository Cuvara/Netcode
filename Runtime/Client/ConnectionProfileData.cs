using System;
using System.Text.RegularExpressions;
using Cuvara.Netcode.Transport;

namespace Cuvara.Netcode.Client
{
    /// <summary>Serializable connection configuration; every field is public configuration or a reference and no field holds a secret.</summary>
    [Serializable]
    public sealed class ConnectionProfileData
    {
        /// <summary>Current profile schema; no field holds a secret.</summary>
        public const int CurrentSchemaVersion = 1;
        /// <summary>Schema version of this data; no field holds a secret.</summary>
        public int schemaVersion = CurrentSchemaVersion;
        /// <summary>Gateway host; no field holds a secret.</summary>
        public string gatewayHost = "127.0.0.1";
        /// <summary>Gateway port; no field holds a secret.</summary>
        public int gatewayPort = 8000;
        /// <summary>Whether gateway TLS is enabled; no field holds a secret.</summary>
        public bool gatewayUseTls;
        /// <summary>Public PEM certificate pin; no field holds a secret.</summary>
        public string gatewayTlsPinnedCertificatePem = string.Empty;
        /// <summary>Gateway TLS target host; no field holds a secret.</summary>
        public string gatewayTlsTargetHost = string.Empty;
        /// <summary>Whether sealed sessions are required; no field holds a secret.</summary>
        public bool requireSealedSession;
        /// <summary>Whether server identity is required; no field holds a secret.</summary>
        public bool requireServerIdentity;
        /// <summary>Nakama URL scheme; no field holds a secret.</summary>
        public string nakamaScheme = "http";
        /// <summary>Nakama host; no field holds a secret.</summary>
        public string nakamaHost = "127.0.0.1";
        /// <summary>Nakama port; no field holds a secret.</summary>
        public int nakamaPort = 7350;
        /// <summary>Name resolved at runtime by an <see cref="IServerKeySource"/>; this is never a server key value.</summary>
        public string nakamaServerKeyRef = string.Empty;
        /// <summary>Display-only tenant id; no field holds a secret.</summary>
        public string tenantId = string.Empty;
        /// <summary>Display-only stack id; no field holds a secret.</summary>
        public string stackId = string.Empty;

        /// <summary>Gets whether this schema version is supported; no field holds a secret.</summary>
        public bool IsSchemaSupported => schemaVersion >= 1 && schemaVersion <= CurrentSchemaVersion;

        /// <summary>Validates a reference name, never a key value.</summary>
        public static bool IsValidKeyReferenceName(string name)
        {
            return string.IsNullOrEmpty(name) || Regex.IsMatch(
                name, "\\A[A-Za-z_][A-Za-z0-9_.-]{0,127}\\z", RegexOptions.CultureInvariant);
        }

        /// <summary>Builds public gateway TLS options, or null when TLS is disabled.</summary>
        public TlsOptions BuildGatewayTlsOptions()
        {
            if (!gatewayUseTls)
            {
                return null;
            }
            return new TlsOptions
            {
                TargetHost = gatewayTlsTargetHost,
                PinnedCertificate = string.IsNullOrEmpty(gatewayTlsPinnedCertificatePem) ? null : TlsOptions.FromPem(gatewayTlsPinnedCertificatePem)
            };
        }

        /// <summary>Resolves the referenced key at runtime; this method never stores or logs it.</summary>
        public string ResolveNakamaServerKey(IServerKeySource source)
        {
            if (string.IsNullOrEmpty(nakamaServerKeyRef))
            {
                return null;
            }
            if (!IsValidKeyReferenceName(nakamaServerKeyRef))
            {
                throw new ArgumentException("Invalid server key reference name.", nameof(nakamaServerKeyRef));
            }
            string value;
            return source != null && source.TryResolve(nakamaServerKeyRef, out value) && !string.IsNullOrEmpty(value) ? value : null;
        }
    }
}
