using System;
using System.Diagnostics;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// Thread-safe token bucket for chat sends. Defaults match the server limiter of
    /// ADR-37 decision 2: 1 message per second, burst 5. The bucket starts full. Calls
    /// do not allocate.
    /// </summary>
    public sealed class ChatSendRateLimiter
    {
        private readonly object _gate = new object();
        private readonly double _tokensPerSecond;
        private readonly double _burst;
        private readonly Func<double> _clockSeconds;
        private readonly long _startTimestamp;
        private double _tokens;
        private double _lastSeconds;

        /// <summary>Creates a limiter with the default rate and burst.</summary>
        public ChatSendRateLimiter()
            : this(ChatLimits.DefaultMessagesPerSecond, ChatLimits.DefaultBurst)
        {
        }

        /// <summary>Creates a limiter.</summary>
        /// <param name="tokensPerSecond">Refill rate, greater than zero.</param>
        /// <param name="burst">Bucket size, at least 1.</param>
        /// <param name="clockSeconds">Monotonic clock in seconds. Null uses a <see cref="Stopwatch"/>.</param>
        /// <exception cref="ArgumentOutOfRangeException">Rate or burst is not positive.</exception>
        public ChatSendRateLimiter(double tokensPerSecond, int burst, Func<double> clockSeconds = null)
        {
            if (!(tokensPerSecond > 0.0) || double.IsInfinity(tokensPerSecond))
                throw new ArgumentOutOfRangeException(nameof(tokensPerSecond), "Rate must be a positive finite number.");
            if (burst <= 0)
                throw new ArgumentOutOfRangeException(nameof(burst), "Burst must be positive.");

            _tokensPerSecond = tokensPerSecond;
            _burst = burst;
            _clockSeconds = clockSeconds;
            _startTimestamp = Stopwatch.GetTimestamp();
            _tokens = burst;
            _lastSeconds = Now();
        }

        /// <summary>Takes one token. Returns false, and takes nothing, when the bucket is empty.</summary>
        public bool TryAcquire()
        {
            lock (_gate)
            {
                Refill();
                if (_tokens < 1.0) return false;
                _tokens -= 1.0;
                return true;
            }
        }

        /// <summary>Seconds until <see cref="TryAcquire"/> succeeds. Zero when a token is available.</summary>
        public double SecondsUntilNextToken
        {
            get
            {
                lock (_gate)
                {
                    Refill();
                    return _tokens >= 1.0 ? 0.0 : (1.0 - _tokens) / _tokensPerSecond;
                }
            }
        }

        private double Now() =>
            _clockSeconds != null
                ? _clockSeconds()
                : (Stopwatch.GetTimestamp() - _startTimestamp) / (double)Stopwatch.Frequency;

        private void Refill()
        {
            double now = Now();
            double elapsed = now - _lastSeconds;
            if (elapsed <= 0.0) return; // a clock that stands still or steps back adds nothing
            _lastSeconds = now;
            _tokens = Math.Min(_burst, _tokens + elapsed * _tokensPerSecond);
        }
    }
}
