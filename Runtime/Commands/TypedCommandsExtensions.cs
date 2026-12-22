using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// Typed send and typed push subscription for customer commands (ADR-36) on top of
    /// <see cref="GameSessionClient"/> and <see cref="NetworkClient"/>.
    /// </summary>
    /// <remarks>
    /// The only UniTask-bound file of this folder: the rest compiles in the headless test
    /// project. Nothing here changes the wire; a typed send is the existing
    /// <c>SendCommandAsync(uint, byte[], CancellationToken)</c> plus an encode before and a decode
    /// after.
    /// </remarks>
    public static class TypedCommandsExtensions
    {
        /// <summary>
        /// Sends a customer command on <paramref name="client"/> and completes with the typed
        /// outcome.
        /// </summary>
        /// <remarks>
        /// Like the underlying call, a channel failure does not throw: the outcome is not Ok and
        /// <see cref="CommandOutcome{T}.Error"/> is a <see cref="CommandChannelErrors"/> name.
        /// Cancelling <paramref name="cancellationToken"/> stops waiting and throws
        /// <see cref="OperationCanceledException"/>; the command may still execute. A request the
        /// codec cannot encode throws from the call itself, before anything is sent.
        /// </remarks>
        public static UniTask<CommandOutcome<TRes>> SendCommandAsync<TReq, TRes>(
            this GameSessionClient client,
            CustomCommand<TReq, TRes> command,
            TReq request,
            CancellationToken cancellationToken = default)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));

            byte[] payload = TypedCommandCore.EncodeRequest(command, request);
            return MapAsync(client.SendCommandAsync(command.Opcode, payload, cancellationToken), command.ResponseCodec);
        }

        /// <inheritdoc cref="SendCommandAsync{TReq,TRes}(GameSessionClient,CustomCommand{TReq,TRes},TReq,CancellationToken)"/>
        /// <remarks>
        /// Without a session the outcome carries <see cref="CommandChannelErrors.NotConnected"/>.
        /// </remarks>
        public static UniTask<CommandOutcome<TRes>> SendCommandAsync<TReq, TRes>(
            this NetworkClient client,
            CustomCommand<TReq, TRes> command,
            TReq request,
            CancellationToken cancellationToken = default)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));

            byte[] payload = TypedCommandCore.EncodeRequest(command, request);
            return MapAsync(client.SendCommandAsync(command.Opcode, payload, cancellationToken), command.ResponseCodec);
        }

        /// <summary>
        /// Feeds every <c>ServerPushReceived</c> of <paramref name="client"/> to
        /// <paramref name="router"/>. Dispose the result to stop.
        /// </summary>
        public static IDisposable AttachPushes(this GameSessionClient client, CustomPushRouter router)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            if (router == null) throw new ArgumentNullException(nameof(router));

            Action<ServerPush> handler = push => router.Dispatch(push);
            client.ServerPushReceived += handler;
            return new Detach(() => client.ServerPushReceived -= handler);
        }

        /// <summary>
        /// Feeds every <c>ServerPushReceived</c> of <paramref name="client"/> to
        /// <paramref name="router"/>. Dispose the result to stop.
        /// </summary>
        /// <remarks>
        /// <see cref="NetworkClient"/> re-raises its sessions' pushes, so one attachment stays valid
        /// across reconnects and transfers.
        /// </remarks>
        public static IDisposable AttachPushes(this NetworkClient client, CustomPushRouter router)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            if (router == null) throw new ArgumentNullException(nameof(router));

            Action<ServerPush> handler = push => router.Dispatch(push);
            client.ServerPushReceived += handler;
            return new Detach(() => client.ServerPushReceived -= handler);
        }

        private static async UniTask<CommandOutcome<TRes>> MapAsync<TRes>(
            UniTask<CommandResult> pending, ICustomPayloadCodec<TRes> responseCodec)
        {
            CommandResult result = await pending;
            return TypedCommandCore.Map(result, responseCodec);
        }

        private sealed class Detach : IDisposable
        {
            private Action _detach;

            public Detach(Action detach)
            {
                _detach = detach;
            }

            public void Dispose()
            {
                var detach = _detach;
                _detach = null;
                detach?.Invoke();
            }
        }
    }
}
