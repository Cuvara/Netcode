using System;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Auth;
using Cuvara.Netcode.Json;
using UnityEngine.Networking;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// Gets a gateway JWT from Nakama over plain HTTP (device login, then the
    /// <c>gateway_token</c> RPC), with no Nakama SDK. It is an <see cref="IAuthProvider"/>, so
    /// <c>NetworkClient</c> can call it again for a fresh token when it reconnects on its own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why an auth provider and not a token.</b> A <c>NetworkClient</c> built without an
    /// <see cref="IAuthProvider"/> never reconnects automatically, because it has no way to get a
    /// new credential. This sample shows reconnect, so it passes one.
    /// </para>
    /// <para>
    /// One device id is used for the life of this object, so every reconnect signs in as the same
    /// user and the server can give back the entity it held for that user.
    /// </para>
    /// <para>
    /// No secret is logged or stored: the server key only builds the Basic header, and the
    /// session token and gateway JWT are never written to the log. This is a copy of the Quickstart
    /// sample's helper, kept in this sample's namespace because Package Manager imports each sample
    /// on its own. A real application implements <see cref="IAuthProvider"/> over its own login.
    /// </para>
    /// </remarks>
    public sealed class StarterAuth : IAuthProvider
    {
        private readonly string _baseUrl;
        private readonly string _basicAuth;
        private readonly string _deviceId;

        /// <param name="scheme">Nakama scheme, http or https.</param>
        /// <param name="host">Nakama host.</param>
        /// <param name="port">Nakama HTTP port.</param>
        /// <param name="serverKey">Nakama server key. Used only for the Basic header.</param>
        /// <param name="deviceId">Device id to sign in with; required.</param>
        public StarterAuth(string scheme, string host, int port, string serverKey, string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId))
            {
                throw new ArgumentException("device id is required", nameof(deviceId));
            }

            _baseUrl = $"{scheme}://{host}:{port}";

            // Nakama's server key goes in HTTP Basic as "<key>:" - key as the user name and an
            // EMPTY password, so the trailing colon is required.
            _basicAuth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(serverKey + ":"));
            _deviceId = deviceId;
        }

        /// <summary>User id Nakama resolved for the device; empty until the first call.</summary>
        public string UserId { get; private set; } = string.Empty;

        /// <summary>Number of gateway tokens this provider has issued. Above 1 means a reconnect asked for one.</summary>
        public int TokensIssued { get; private set; }

        /// <inheritdoc />
        public async UniTask<string> GetJwtAsync(CancellationToken ct)
        {
            var authBody = "{\"id\":\"" + Escape(_deviceId) + "\"}";
            var authJson = await PostAsync("/v2/account/authenticate/device?create=true", _basicAuth, authBody, ct);

            var sessionToken = JsonParser.Parse(authJson).GetString("token");
            if (string.IsNullOrEmpty(sessionToken))
            {
                throw new InvalidOperationException("Nakama device authentication returned no session token.");
            }

            // The RPC body is a JSON string literal: Nakama wraps RPC payloads, so "{}" is the
            // empty-object argument encoded as a string.
            var rpcJson = await PostAsync("/v2/rpc/gateway_token", "Bearer " + sessionToken, "\"{}\"", ct);

            // Over raw HTTP the response is an envelope whose `payload` is a JSON-encoded string,
            // so it is parsed twice.
            var payload = JsonParser.Parse(rpcJson).GetString("payload");
            if (string.IsNullOrEmpty(payload))
            {
                throw new InvalidOperationException("gateway_token RPC returned no payload.");
            }

            var inner = JsonParser.Parse(payload);
            var gatewayToken = inner.GetString("token");
            if (string.IsNullOrEmpty(gatewayToken))
            {
                throw new InvalidOperationException("gateway_token RPC returned no 'token' field.");
            }

            UserId = inner.GetString("user_id") ?? string.Empty;
            TokensIssued++;
            return gatewayToken;
        }

        private async UniTask<string> PostAsync(string path, string authorization, string body, CancellationToken ct)
        {
            using (var request = new UnityWebRequest(_baseUrl + path, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", authorization);

                await request.SendWebRequest().WithCancellation(ct);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    throw new InvalidOperationException(
                        $"POST {path} failed: {request.result} {request.responseCode} {request.error}");
                }

                return request.downloadHandler.text ?? string.Empty;
            }
        }

        private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
