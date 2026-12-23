using UnityEngine.Networking;

namespace Samples.NetcodeE2E
{
    /// <summary>
    /// Accepts exactly one certificate: the one whose raw DER bytes equal the pinned
    /// bytes. Lets <see cref="SampleNakamaAuth"/> reach a Nakama that serves https with a
    /// self-signed certificate, the same pin model the gateway hop uses
    /// (<c>TlsOptions.PinnedCertificate</c>).
    /// </summary>
    /// <remarks>
    /// A sample's shortcut for a dev stack. Chain, expiry and host name are not checked
    /// because an exact byte match is a stronger check than any of them. A shipping client
    /// should use a real certificate and the platform trust store instead.
    /// </remarks>
    public sealed class SamplePinnedCertificateHandler : CertificateHandler
    {
        private readonly byte[] _pinnedDer;

        public SamplePinnedCertificateHandler(byte[] pinnedDer)
        {
            _pinnedDer = pinnedDer;
        }

        protected override bool ValidateCertificate(byte[] certificateData)
        {
            if (_pinnedDer == null || certificateData == null ||
                certificateData.Length != _pinnedDer.Length)
            {
                return false;
            }

            for (var i = 0; i < _pinnedDer.Length; i++)
            {
                if (certificateData[i] != _pinnedDer[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
