#if CUVARA_NETCODE_NAKAMA
using System;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NakamaSdk = global::Nakama;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// Runs Nakama SDK calls for the adapters: honours cancellation and maps every SDK
    /// failure to <see cref="SocialTransportException"/> so the Core services see one error type.
    /// </summary>
    /// <remarks>
    /// The SDK takes no cancellation token on socket calls. Cancelling the token stops the
    /// wait and throws <see cref="OperationCanceledException"/>; the call itself still reaches
    /// the server and its result is dropped.
    /// </remarks>
    internal static class NakamaSdkErrors
    {
        // The SDK (3.9.0, Socket.ProcessMessage) wraps a realtime error envelope in
        // System.Net.WebSockets.WebSocketException(WebSocketError.InvalidState, envelope.Message)
        // and drops envelope.Code. The BCL raises InvalidState itself for a socket in a
        // wrong state, with this message prefix.
        private const string BclInvalidStatePrefix = "The WebSocket is in an invalid state";

        /// <summary>Awaits a Nakama task with an external cancellation token and maps failures.</summary>
        public static async UniTask RunAsync(Func<Task> call, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await Wrap(call()).AttachExternalCancellation(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw Map(exception);
            }
        }

        /// <summary>Awaits a Nakama task with a result, with an external cancellation token, and maps failures.</summary>
        public static async UniTask<T> RunAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await Wrap(call()).AttachExternalCancellation(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw Map(exception);
            }
        }

        // AsUniTask(true) needs a SynchronizationContext on the calling thread and throws without one.
        // On the Unity main thread the context returns the caller to the main thread after the await;
        // on any other thread the continuation runs where the SDK completes the task.
        private static UniTask Wrap(Task task) =>
            task.AsUniTask(SynchronizationContext.Current != null);

        private static UniTask<T> Wrap<T>(Task<T> task) =>
            task.AsUniTask(SynchronizationContext.Current != null);

        /// <summary>Gets a session from the provider and maps provider failures; a null session is code 16 (unauthenticated).</summary>
        public static async UniTask<NakamaSdk.ISession> GetSessionAsync(
            Func<CancellationToken, UniTask<NakamaSdk.ISession>> sessionProvider, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            NakamaSdk.ISession session;
            try
            {
                session = await sessionProvider(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw Map(exception);
            }

            if (session == null)
                throw new SocialTransportException(16, "The session provider returned no session.");
            return session;
        }

        /// <summary>
        /// Maps an SDK failure: <see cref="NakamaSdk.ApiResponseException"/> keeps its gRPC code;
        /// a realtime error envelope (<see cref="WebSocketException"/> with
        /// <see cref="WebSocketError.InvalidState"/>) gets a code inferred from its message;
        /// a socket that is not connected gives <see cref="SocialTransportException.NotConnectedCode"/>;
        /// a timeout gives code 4; anything else gives <see cref="SocialTransportException.UnknownCode"/>.
        /// </summary>
        public static SocialTransportException Map(Exception exception)
        {
            switch (exception)
            {
                case SocialTransportException transport:
                    return transport;
                case AggregateException aggregate when aggregate.InnerExceptions.Count == 1:
                    return Map(aggregate.InnerException);
                case NakamaSdk.ApiResponseException api:
                    return new SocialTransportException(ApiCode(api), api.Message, exception);
                case WebSocketException socket:
                    return MapWebSocket(socket);
                case SocketException _:
                case InvalidOperationException _:
                    return new SocialTransportException(SocialTransportException.NotConnectedCode, exception.Message, exception);
                case TimeoutException _:
                case OperationCanceledException _:
                    // The SDK cancels its own connect and request timeouts; the caller's token is handled before this.
                    return new SocialTransportException(4, exception.Message, exception);
                default:
                    return new SocialTransportException(SocialTransportException.UnknownCode, exception.Message, exception);
            }
        }

        private static int ApiCode(NakamaSdk.ApiResponseException api)
        {
            if (api.GrpcStatusCode > 0) return api.GrpcStatusCode;
            switch (api.StatusCode)
            {
                case 400: return 3;
                case 401: return 16;
                case 403: return 7;
                case 404: return 5;
                case 409: return 6;
                case 429: return 8;
                default: return SocialTransportException.UnknownCode;
            }
        }

        private static SocialTransportException MapWebSocket(WebSocketException socket)
        {
            var message = socket.Message ?? string.Empty;
            if (socket.WebSocketErrorCode != WebSocketError.InvalidState
                || message.StartsWith(BclInvalidStatePrefix, StringComparison.Ordinal))
            {
                return new SocialTransportException(SocialTransportException.NotConnectedCode, message, socket);
            }

            return new SocialTransportException(InferEnvelopeCode(message), message, socket);
        }

        // The plugin's runtime errors carry fixed messages (nakama docs/API.md, Conventions).
        // The SDK drops the envelope code, so the classes the services act on are recovered
        // from those messages. An unknown message stays UnknownCode. A WebSocket handshake refused
        // with HTTP 401 or 403 (for example a ban during a live token) raises a WebSocketException
        // that is not InvalidState and carries no typed status, so it maps to NotConnected.
        private static int InferEnvelopeCode(string message)
        {
            if (Has(message, "banned") || Has(message, "muted") || Has(message, "not permitted")) return 7;
            // Matchmaker ticket refusals (backend/nakama/matchmaking/errors.go): leader only and
            // party too large are code 9 (Refused); unknown content is code 3 (InvalidArgument).
            if (Has(message, "only the party leader can queue") || Has(message, "party already fills the content")) return 9;
            if (Has(message, "unknown content")) return 3;
            if (Has(message, "rate limited") || Has(message, "too fast")) return 8;
            if (Has(message, "unauthenticated")) return 16;
            return SocialTransportException.UnknownCode;
        }

        private static bool Has(string text, string word) =>
            text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
#endif
