using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Social;

namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>Lifecycle states of a Nakama social socket.</summary>
    public enum SocialConnectionState
    {
        /// <summary>The socket is not connected and no connection attempt is running.</summary>
        Disconnected = 0,
        /// <summary>The first connection is in progress.</summary>
        Connecting = 1,
        /// <summary>The socket is connected.</summary>
        Connected = 2,
        /// <summary>The socket dropped and automatic reconnect attempts are in progress.</summary>
        Reconnecting = 3,
        /// <summary>The owner was closed or disposed and will never reconnect.</summary>
        Closed = 4,
    }

    /// <summary>
    /// Reconnect policy for <see cref="NakamaSocialConnection"/>. Defaults of 1 second
    /// initial delay, 30 seconds maximum delay, multiplier 2, jitter 0.2 and 10 attempts
    /// are placeholders for integration, not design values. The owner copies the options.
    /// </summary>
    public sealed class SocialReconnectOptions
    {
        private TimeSpan _initialDelay = TimeSpan.FromSeconds(1);
        private TimeSpan _maxDelay = TimeSpan.FromSeconds(30);
        private double _multiplier = 2.0;
        private double _jitterFraction = 0.2;
        private int _maxAttempts = 10;

        /// <summary>Creates options with the placeholder defaults.</summary>
        public SocialReconnectOptions()
        {
        }

        /// <summary>Delay before the first reconnect attempt. Must be positive and no greater than <see cref="MaxDelay"/>.</summary>
        public TimeSpan InitialDelay
        {
            get => _initialDelay;
            set
            {
                if (value <= TimeSpan.Zero || value > _maxDelay)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Initial delay must be positive and no greater than max delay.");
                _initialDelay = value;
            }
        }

        /// <summary>Upper bound for delay including jitter. Must be positive and no less than <see cref="InitialDelay"/>.</summary>
        public TimeSpan MaxDelay
        {
            get => _maxDelay;
            set
            {
                if (value <= TimeSpan.Zero || value < _initialDelay)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Max delay must be positive and no less than initial delay.");
                _maxDelay = value;
            }
        }

        /// <summary>Exponential multiplier for each failed attempt. Must be finite and at least one.</summary>
        public double Multiplier
        {
            get => _multiplier;
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 1.0)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Multiplier must be finite and at least one.");
                _multiplier = value;
            }
        }

        /// <summary>Fraction of symmetric random jitter, from zero through one.</summary>
        public double JitterFraction
        {
            get => _jitterFraction;
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0 || value > 1.0)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Jitter fraction must be between zero and one.");
                _jitterFraction = value;
            }
        }

        /// <summary>Maximum number of reconnect attempts. Must be positive.</summary>
        public int MaxAttempts
        {
            get => _maxAttempts;
            set
            {
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Max attempts must be positive.");
                _maxAttempts = value;
            }
        }

        internal SocialReconnectOptions Clone()
        {
            return new SocialReconnectOptions
            {
                _initialDelay = _initialDelay,
                _maxDelay = _maxDelay,
                _multiplier = _multiplier,
                _jitterFraction = _jitterFraction,
                _maxAttempts = _maxAttempts,
            };
        }
    }

    /// <summary>
    /// Owns connection attempts for one social socket. Concurrent connect calls are rejected
    /// with InvalidOperationException. A failed initial connect may be retried explicitly.
    /// </summary>
    /// <remarks>
    /// The binding refreshes an expired session inside ISocialSocket.ConnectAsync, so gRPC
    /// unauthenticated (16) after that refresh, and a ban, stop reconnecting immediately.
    /// Services subscribe to ISocialSocket.Connected for resynchronization; this owner does
    /// not rejoin channels. The supplied socket must start disconnected and be opened only here.
    /// </remarks>
    public sealed class NakamaSocialConnection : IDisposable
    {
        private readonly ISocialSocket _socket;
        private readonly SocialReconnectOptions _options;
        private readonly Func<TimeSpan, CancellationToken, UniTask> _delay;
        private readonly Func<double> _random;
        private readonly object _gate = new object();
        private readonly Queue<Action> _pendingEvents = new Queue<Action>();

        private SocialConnectionState _state;
        private CancellationTokenSource _operation;
        private long _closeVersion;
        private bool _disposed;
        private bool _raisingEvents;

        /// <summary>Creates the owner of one initially disconnected socket.</summary>
        /// <param name="socket">Socket whose connection lifecycle this instance owns.</param>
        /// <param name="options">Reconnect options to copy, or the placeholder defaults.</param>
        /// <param name="delay">Injectable delay; defaults to a realtime UniTask delay with immediate cancellation.</param>
        /// <param name="random">Jitter source returning zero through one; defaults to an instance of Random.</param>
        public NakamaSocialConnection(ISocialSocket socket, SocialReconnectOptions options = null,
            Func<TimeSpan, CancellationToken, UniTask> delay = null, Func<double> random = null)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _options = (options ?? new SocialReconnectOptions()).Clone();
            _delay = delay ?? DefaultDelay;
            _random = random ?? new Random().NextDouble;
            _socket.Closed += OnSocketClosed;
        }

        /// <summary>Current lifecycle state; may be read from any thread.</summary>
        public SocialConnectionState State
        {
            get { lock (_gate) return _state; }
        }

        /// <summary>Raised through SocialMainThread on each state change, in transition order.</summary>
        public event Action<SocialConnectionState> StateChanged;

        /// <summary>Raised through SocialMainThread after successful recovery, never the initial connect.</summary>
        public event Action Reconnected;

        /// <summary>Raised through SocialMainThread once when the attempt budget or a permanent refusal stops recovery.</summary>
        public event Action<SocialException> ReconnectFailed;

        /// <summary>
        /// Opens the socket, mapping transport failures to SocialException. Concurrent connect
        /// or reconnect calls throw InvalidOperationException; a call while already connected
        /// completes immediately. Closed instances cannot reopen.
        /// </summary>
        public async UniTask ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CancellationTokenSource operation;
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(NakamaSocialConnection));
                if (_state == SocialConnectionState.Closed)
                    throw new InvalidOperationException("The social connection is closed.");
                if (_operation != null)
                    throw new InvalidOperationException("A social connection attempt is already in progress.");
                if (_state == SocialConnectionState.Connected) return;

                operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _operation = operation;
                SetStateLocked(SocialConnectionState.Connecting);
            }

            DrainEvents();
            try
            {
                await OpenSocketAsync(operation, false);
            }
            catch (SocialTransportException exception)
            {
                InitialConnectFailed(operation);
                throw SocialErrors.ToSocialException(exception);
            }
            catch
            {
                InitialConnectFailed(operation);
                throw;
            }
            finally
            {
                ReleaseOperation(operation);
            }
        }

        /// <summary>
        /// Permanently enters Closed, cancels the active attempt or retry delay, then closes
        /// the transport. Repeated calls are harmless.
        /// </summary>
        public async UniTask CloseAsync()
        {
            CancellationTokenSource operation;
            lock (_gate)
            {
                if (_disposed || _state == SocialConnectionState.Closed) return;
                SetStateLocked(SocialConnectionState.Closed);
                operation = _operation;
            }

            CancelOperation(operation);
            DrainEvents();
            try { await _socket.CloseAsync(); }
            catch (SocialTransportException exception) { throw SocialErrors.ToSocialException(exception); }
        }

        /// <summary>
        /// Unsubscribes and cancels active work, permanently entering Closed.
        /// Call CloseAsync first when the transport also needs an awaited close.
        /// </summary>
        public void Dispose()
        {
            CancellationTokenSource operation;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                SetStateLocked(SocialConnectionState.Closed);
                operation = _operation;
            }

            _socket.Closed -= OnSocketClosed;
            CancelOperation(operation);
            DrainEvents();
        }

        private void OnSocketClosed()
        {
            CancellationTokenSource operation;
            lock (_gate)
            {
                _closeVersion++;
                if (_disposed || _state != SocialConnectionState.Connected) return;
                operation = new CancellationTokenSource();
                _operation = operation;
                SetStateLocked(SocialConnectionState.Reconnecting);
            }

            DrainEvents();
            ReconnectLoopAsync(operation).Forget();
        }

        private async UniTaskVoid ReconnectLoopAsync(CancellationTokenSource operation)
        {
            CancellationToken token = operation.Token;
            try
            {
                for (int attempt = 0; attempt < _options.MaxAttempts; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    await _delay(ComputeBackoff(attempt), token);
                    token.ThrowIfCancellationRequested();

                    SocialException failure;
                    try
                    {
                        await OpenSocketAsync(operation, true);
                        return;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        failure = ToSocialException(exception);
                    }

                    if (IsPermanent(failure) || attempt == _options.MaxAttempts - 1)
                    {
                        ReconnectStopped(operation, failure);
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // User cancellation is terminal and does not report a reconnect failure.
            }
            catch (Exception exception)
            {
                ReconnectStopped(operation, ToSocialException(exception));
            }
            finally
            {
                ReleaseOperation(operation);
            }
        }

        private async UniTask OpenSocketAsync(CancellationTokenSource operation, bool reconnecting)
        {
            CancellationToken token = operation.Token;
            token.ThrowIfCancellationRequested();
            long closeVersion;
            lock (_gate)
            {
                if (_disposed || _state == SocialConnectionState.Closed)
                    throw new OperationCanceledException(token);
                closeVersion = _closeVersion;
            }

            await _socket.ConnectAsync(token);

            bool stopped;
            lock (_gate)
            {
                stopped = token.IsCancellationRequested || _disposed || _state == SocialConnectionState.Closed;
                if (!stopped)
                {
                    if (_closeVersion != closeVersion)
                        throw new SocialTransportException(SocialTransportException.NotConnectedCode,
                            "The social socket closed during its connection attempt.");

                    _operation = null;
                    SetStateLocked(SocialConnectionState.Connected);
                    if (reconnecting)
                    {
                        Action handlers = Reconnected;
                        _pendingEvents.Enqueue(() => SocialMainThread.Raise(handlers));
                    }
                }
            }

            if (stopped)
            {
                // Bindings may complete despite cancellation. Do not leave a late socket open;
                // cleanup errors must not replace the canceled operation's result.
                try { await _socket.CloseAsync(); }
                catch { }
                throw new OperationCanceledException(token);
            }
            DrainEvents();
        }

        private void InitialConnectFailed(CancellationTokenSource operation)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_operation, operation)) return;
                _operation = null;
                if (_state != SocialConnectionState.Closed) SetStateLocked(SocialConnectionState.Disconnected);
            }
            DrainEvents();
        }

        private void ReconnectStopped(CancellationTokenSource operation, SocialException failure)
        {
            lock (_gate)
            {
                if (_disposed || _state == SocialConnectionState.Closed || !ReferenceEquals(_operation, operation)) return;
                _operation = null;
                SetStateLocked(SocialConnectionState.Disconnected);
                Action<SocialException> handlers = ReconnectFailed;
                _pendingEvents.Enqueue(() => SocialMainThread.Raise(handlers, failure));
            }
            DrainEvents();
        }

        private void ReleaseOperation(CancellationTokenSource operation)
        {
            lock (_gate)
            {
                if (ReferenceEquals(_operation, operation)) _operation = null;
            }
            operation.Dispose();
        }

        private void SetStateLocked(SocialConnectionState state)
        {
            if (_state == state) return;
            _state = state;
            Action<SocialConnectionState> handlers = StateChanged;
            _pendingEvents.Enqueue(() => SocialMainThread.Raise(handlers, state));
        }

        private void DrainEvents()
        {
            lock (_gate)
            {
                if (_raisingEvents) return;
                _raisingEvents = true;
            }

            // Invoke outside the state lock so handlers may close/dispose or start an
            // operation. One drainer preserves the order of transitions from any thread.
            while (true)
            {
                Action raise;
                lock (_gate)
                {
                    if (_pendingEvents.Count == 0)
                    {
                        _raisingEvents = false;
                        return;
                    }
                    raise = _pendingEvents.Dequeue();
                }
                raise();
            }
        }

        private TimeSpan ComputeBackoff(int attempt)
        {
            double baseTicks = Math.Min(_options.MaxDelay.Ticks,
                _options.InitialDelay.Ticks * Math.Pow(_options.Multiplier, attempt));
            double random = _random();
            if (double.IsNaN(random) || double.IsInfinity(random)) random = 0.5;
            random = Math.Max(0.0, Math.Min(1.0, random));
            double ticks = Math.Max(0.0, baseTicks * (1.0 + (random * 2.0 - 1.0) * _options.JitterFraction));
            // Comparing before casting prevents overflow at TimeSpan.MaxValue.
            return ticks >= _options.MaxDelay.Ticks ? _options.MaxDelay : TimeSpan.FromTicks((long)ticks);
        }

        private static bool IsPermanent(SocialException failure)
        {
            if (failure.Code == SocialErrorCode.Banned) return true;
            for (Exception current = failure; current != null; current = current.InnerException)
            {
                if (current is SocialTransportException transport && transport.GrpcCode == 16) return true;
            }
            return false;
        }

        private static SocialException ToSocialException(Exception exception)
        {
            if (exception is SocialException social) return social;
            if (exception is SocialTransportException transport) return SocialErrors.ToSocialException(transport);
            return new SocialException(SocialErrorCode.Unknown, exception.Message, exception);
        }

        private static UniTask DefaultDelay(TimeSpan delay, CancellationToken cancellationToken)
        {
#if UNITY_5_3_OR_NEWER
            return UniTask.Delay(delay, DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken, cancelImmediately: true);
#else
            // UniTask's standalone .NET build omits its Unity player-loop helpers.
            return System.Threading.Tasks.Task.Delay(delay, cancellationToken).AsUniTask();
#endif
        }

        private static void CancelOperation(CancellationTokenSource operation)
        {
            // Completion may dispose the source between capturing and canceling it.
            try { operation?.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }
}
