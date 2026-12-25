using System;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.World;

namespace Cuvara.Netcode.GameObjects
{
    /// <summary>
    /// Presents a <see cref="NetworkClient"/> to the engine-free presentation core as an
    /// <see cref="IPresentationSession"/>. Forwarding only: it holds no state of its own.
    /// </summary>
    public sealed class NetworkClientPresentationSession : IPresentationSession
    {
        private readonly NetworkClient _client;

        /// <summary>Wraps <paramref name="client"/>.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="client"/> is null.</exception>
        public NetworkClientPresentationSession(NetworkClient client)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
        }

        /// <inheritdoc />
        public bool InWorld => _client.State == NetworkClientState.InWorld;

        /// <inheritdoc />
        public object Session => _client.Session;

        /// <inheritdoc />
        public WorldState World => _client.World;

        /// <inheritdoc />
        public string UserId => _client.UserId;

        /// <inheritdoc />
        public uint ServerProtocolVersion => _client.ServerProtocolVersion;

        /// <inheritdoc />
        public uint TickRate => _client.TickRate;

        /// <inheritdoc />
        public long RoundTripMs => _client.Session?.RoundTripMs ?? 0L;

        /// <inheritdoc />
        public void SendInput(InputMessage input) => _client.Session?.SendInput(input);

        /// <inheritdoc />
        public event Action Reconnected
        {
            add => _client.Reconnected += value;
            remove => _client.Reconnected -= value;
        }
    }
}
