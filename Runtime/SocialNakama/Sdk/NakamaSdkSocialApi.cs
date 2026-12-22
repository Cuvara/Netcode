#if CUVARA_NETCODE_NAKAMA
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NakamaSdk = global::Nakama;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>
    /// <see cref="ISocialApi"/> over <c>Nakama.IClient</c> of the Nakama Unity SDK: client
    /// RPCs and the checked chat-history call. A thin adapter; the Core services carry the logic.
    /// </summary>
    /// <remarks>
    /// Every call asks the session provider for a valid session first, so an expired session
    /// is refreshed by the provider and never reaches the server. The SDK retry configuration
    /// is the client's global one. A cancelled token cancels the HTTP request.
    /// </remarks>
    public sealed class NakamaSdkSocialApi : ISocialApi
    {
        private readonly NakamaSdk.IClient _client;
        private readonly Func<CancellationToken, UniTask<NakamaSdk.ISession>> _sessionProvider;

        /// <summary>Creates the adapter.</summary>
        /// <param name="client">The SDK client.</param>
        /// <param name="sessionProvider">Returns a valid session, refreshing it when it has expired.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public NakamaSdkSocialApi(
            NakamaSdk.IClient client,
            Func<CancellationToken, UniTask<NakamaSdk.ISession>> sessionProvider)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _sessionProvider = sessionProvider ?? throw new ArgumentNullException(nameof(sessionProvider));
        }

        /// <summary>Calls a client-session RPC. Returns the response payload, or an empty string when the RPC returns none.</summary>
        /// <exception cref="SocialTransportException">The server refused the call or the request failed.</exception>
        /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
        public async UniTask<string> RpcAsync(string rpcId, string payloadJson, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(rpcId)) throw new ArgumentException("RPC id must not be empty.", nameof(rpcId));
            var session = await NakamaSdkErrors.GetSessionAsync(_sessionProvider, cancellationToken);
            var rpc = await NakamaSdkErrors.RunAsync(
                () => _client.RpcAsync(session, rpcId, payloadJson, null, cancellationToken),
                cancellationToken);
            return rpc?.Payload ?? string.Empty;
        }

        /// <summary>
        /// Lists the messages of a channel. <paramref name="cursor"/> is empty for the first page.
        /// The next page cursor is the SDK's <c>NextCursor</c>, which pages in the direction of
        /// the listing (older messages when <paramref name="forward"/> is false, newer when true).
        /// <c>CacheableCursor</c> is not used: it marks the last known message for a later
        /// reconnect, not the next page.
        /// </summary>
        /// <exception cref="SocialTransportException">The server refused the call or the request failed.</exception>
        /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
        public async UniTask<SocialMessagePage> ListChannelMessagesAsync(
            string channelId, int limit, bool forward, string cursor, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(channelId)) throw new ArgumentException("Channel id must not be empty.", nameof(channelId));
            var session = await NakamaSdkErrors.GetSessionAsync(_sessionProvider, cancellationToken);
            var after = string.IsNullOrEmpty(cursor) ? null : cursor;
            var list = await NakamaSdkErrors.RunAsync(
                () => _client.ListChannelMessagesAsync(session, channelId, limit, forward, after, null, cancellationToken),
                cancellationToken);

            var messages = new List<SocialChannelMessage>();
            if (list?.Messages != null)
            {
                foreach (var message in list.Messages)
                    if (message != null) messages.Add(NakamaSdkMapping.ToChannelMessage(message));
            }

            return new SocialMessagePage(messages, list?.NextCursor);
        }
    }
}
#endif
