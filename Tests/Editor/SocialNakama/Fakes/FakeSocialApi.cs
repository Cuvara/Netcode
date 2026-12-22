using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Cuvara.Netcode.Social.Nakama.Tests.Editor
{
    /// <summary>
    /// Scriptable <see cref="ISocialApi"/>. <see cref="Rpcs"/> maps an RPC id to a handler that
    /// receives the payload JSON and returns the response JSON (or throws
    /// <see cref="SocialTransportException"/>); an RPC without a handler returns "{}". Every call
    /// is recorded in <see cref="RpcCalls"/> and <see cref="HistoryCalls"/>.
    /// </summary>
    public sealed class FakeSocialApi : ISocialApi
    {
        public readonly Dictionary<string, Func<string, string>> Rpcs = new Dictionary<string, Func<string, string>>();
        public readonly List<(string RpcId, string Payload)> RpcCalls = new List<(string, string)>();
        public readonly List<(string ChannelId, int Limit, bool Forward, string Cursor)> HistoryCalls = new List<(string, int, bool, string)>();

        public Func<string, int, bool, string, SocialMessagePage> OnHistory;

        public UniTask<string> RpcAsync(string rpcId, string payloadJson, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RpcCalls.Add((rpcId, payloadJson));
            return UniTask.FromResult(Rpcs.TryGetValue(rpcId, out Func<string, string> handler) ? handler(payloadJson) : "{}");
        }

        public UniTask<SocialMessagePage> ListChannelMessagesAsync(string channelId, int limit, bool forward, string cursor, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            HistoryCalls.Add((channelId, limit, forward, cursor));
            return UniTask.FromResult(OnHistory != null
                ? OnHistory(channelId, limit, forward, cursor)
                : new SocialMessagePage(Array.Empty<SocialChannelMessage>(), string.Empty));
        }
    }
}
