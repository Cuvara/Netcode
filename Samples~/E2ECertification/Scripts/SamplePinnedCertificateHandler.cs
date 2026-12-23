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
        private volatile string _outcome = "not invoked";

        public SamplePinnedCertificateHandler(byte[] pinnedDer)
        {
            _pinnedDer = pinnedDer;
        }

        /// <summary>
        /// Why the last <c>ValidateCertificate</c> call answered as it did, or
        /// <c>not invoked</c> when Unity never asked (the handshake failed before the
        /// certificate was presented). Lengths and a position only; never certificate bytes.
        /// Unity may call the handler off the main thread, hence the volatile field.
        /// </summary>
        public string Outcome => _outcome;

        protected override bool ValidateCertificate(byte[] certificateData)
        {
            if (_pinnedDer == null)
            {
                _outcome = "rejected: no pin";
                return false;
            }

            if (certificateData == null)
            {
                _outcome = "rejected: presented certificate is null";
                return false;
            }

            if (certificateData.Length != _pinnedDer.Length)
            {
                _outcome = $"rejected: length mismatch (presented {certificateData.Length} bytes, " +
                           $"pinned {_pinnedDer.Length} bytes)";
                return false;
            }

            for (var i = 0; i < _pinnedDer.Length; i++)
            {
                if (certificateData[i] != _pinnedDer[i])
                {
                    _outcome = $"rejected: byte mismatch at offset {i} of {_pinnedDer.Length}";
                    return false;
                }
            }

            _outcome = "accepted: exact match";
            return true;
        }
    }
}
