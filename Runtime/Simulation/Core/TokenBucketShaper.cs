using System;

namespace NetQAToolkit.Simulation.Core
{
    /// <summary>
    /// Token-bucket bandwidth shaper supporting delay-based pacing or drop-on-overflow enforcement.
    /// </summary>
    public sealed class TokenBucketShaper
    {
        private double _tokensBytes;
        private double _lastRefillTimeSeconds;
        private bool _initialized;

        /// <summary>
        /// Clears accumulated token balance and timestamp so the next evaluation initializes a fresh burst bucket.
        /// </summary>
        public void Reset()
        {
            _tokensBytes = 0d;
            _lastRefillTimeSeconds = 0d;
            _initialized = false;
        }

        /// <summary>
        /// Consumes tokens for a packet of <paramref name="packetBytes"/> at <paramref name="nowSeconds"/>.
        /// Returns extra serialization/queuing delay in milliseconds, or sets <paramref name="shouldDrop"/> when
        /// <paramref name="policy"/> is <see cref="BandwidthOverflowPolicy.Drop"/> or delay debt exceeds 5 seconds.
        /// </summary>
        /// <param name="packetBytes">Size of the packet in bytes.</param>
        /// <param name="nowSeconds">Monotonic timestamp in seconds used to refill tokens since the last call.</param>
        /// <param name="maxBandwidthKBps">Bandwidth cap in KB/s (1024 bytes/s); values &lt;= 0 disable shaping.</param>
        /// <param name="policy">Overflow strategy when tokens are insufficient.</param>
        /// <param name="shouldDrop">Set to <c>true</c> if the packet must be dropped due to overflow or max queue debt.</param>
        /// <returns>Additional pacing delay in milliseconds, or 0 when tokens were available or the packet is dropped.</returns>
        public double Evaluate(
            int packetBytes,
            double nowSeconds,
            float maxBandwidthKBps,
            BandwidthOverflowPolicy policy,
            out bool shouldDrop)
        {
            shouldDrop = false;
            if (maxBandwidthKBps <= 0f || packetBytes <= 0)
            {
                return 0d;
            }

            double rateBytesPerSec = maxBandwidthKBps * 1024d;
            double burstCapacity = Math.Max(rateBytesPerSec * 0.1d, Math.Max(1500d, packetBytes));

            if (!_initialized)
            {
                _tokensBytes = burstCapacity;
                _lastRefillTimeSeconds = nowSeconds;
                _initialized = true;
            }
            else
            {
                double elapsed = Math.Max(0d, nowSeconds - _lastRefillTimeSeconds);
                _lastRefillTimeSeconds = nowSeconds;
                _tokensBytes = Math.Min(burstCapacity, _tokensBytes + (elapsed * rateBytesPerSec));
            }

            if (_tokensBytes >= packetBytes)
            {
                _tokensBytes -= packetBytes;
                return 0d;
            }

            if (policy == BandwidthOverflowPolicy.Drop)
            {
                shouldDrop = true;
                return 0d;
            }

            double deficitBytes = packetBytes - _tokensBytes;
            _tokensBytes -= packetBytes;
            double minDebt = -(rateBytesPerSec * 5d);
            if (_tokensBytes < minDebt)
            {
                _tokensBytes = minDebt;
                shouldDrop = true;
                return 0d;
            }

            return (deficitBytes / rateBytesPerSec) * 1000d;
        }
    }
}
