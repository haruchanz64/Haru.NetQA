using System;

namespace NetQAToolkit.Simulation.Core
{
    /// <summary>
    /// Immutable impairment outcome produced by <see cref="ImpairmentPipeline.Evaluate"/> for a single packet.
    /// </summary>
    public readonly struct PacketDecision
    {
        /// <summary>Whether the packet should be dropped due to blackout, loss model, or bandwidth overflow.</summary>
        public readonly bool Dropped;
        /// <summary>Whether a duplicate copy of the packet should be scheduled.</summary>
        public readonly bool Duplicated;
        /// <summary>Whether extra reorder delay was added so later packets can overtake this packet.</summary>
        public readonly bool Reordered;
        /// <summary>Whether the packet size exceeded the configured MTU warning threshold.</summary>
        public readonly bool ExceedsMtu;
        /// <summary>Whether the Gilbert-Elliott model was in the Bad burst state (or blackout was active) during evaluation.</summary>
        public readonly bool InBadBurstState;
        /// <summary>Total one-way delay in milliseconds before forwarding the packet.</summary>
        public readonly double DelayMs;
        /// <summary>Total delay in milliseconds before forwarding the duplicated copy, or 0 when not duplicated.</summary>
        public readonly double DuplicateDelayMs;

        /// <summary>
        /// Initializes a new <see cref="PacketDecision"/> with explicit impairment flags and delivery delays.
        /// </summary>
        public PacketDecision(
            bool dropped,
            bool duplicated,
            bool reordered,
            bool exceedsMtu,
            bool inBadBurstState,
            double delayMs,
            double duplicateDelayMs)
        {
            Dropped = dropped;
            Duplicated = duplicated;
            Reordered = reordered;
            ExceedsMtu = exceedsMtu;
            InBadBurstState = inBadBurstState;
            DelayMs = delayMs;
            DuplicateDelayMs = duplicateDelayMs;
        }
    }

    /// <summary>
    /// Pure, deterministic-seedable packet impairment decision engine decoupled from socket I/O.
    /// </summary>
    public sealed class ImpairmentPipeline
    {
        private readonly Random _rng;
        private readonly GilbertElliottLossModel _outboundBurst = new GilbertElliottLossModel();
        private readonly GilbertElliottLossModel _inboundBurst = new GilbertElliottLossModel();
        private readonly TokenBucketShaper _outboundShaper = new TokenBucketShaper();
        private readonly TokenBucketShaper _inboundShaper = new TokenBucketShaper();
        private readonly object _sync = new object();

        /// <summary>Gets whether the outbound Gilbert-Elliott loss model is currently in the Bad burst state.</summary>
        public bool IsOutboundInBadBurstState
        {
            get { lock (_sync) return _outboundBurst.IsInBadState; }
        }

        /// <summary>Gets whether the inbound Gilbert-Elliott loss model is currently in the Bad burst state.</summary>
        public bool IsInboundInBadBurstState
        {
            get { lock (_sync) return _inboundBurst.IsInBadState; }
        }

        /// <summary>
        /// Initializes a new impairment pipeline with an optional deterministic RNG seed.
        /// </summary>
        public ImpairmentPipeline(int? seed = null)
        {
            _rng = seed.HasValue ? new Random(seed.Value) : new Random();
        }

        /// <summary>
        /// Resets both directional Gilbert-Elliott burst models and token-bucket bandwidth shapers.
        /// </summary>
        public void ResetState()
        {
            lock (_sync)
            {
                _outboundBurst.Reset();
                _inboundBurst.Reset();
                _outboundShaper.Reset();
                _inboundShaper.Reset();
            }
        }

        /// <summary>
        /// Evaluates loss, bandwidth shaping, latency, jitter, reordering, duplication, and MTU checks for one packet.
        /// Thread-safe for concurrent outbound and inbound proxy threads.
        /// </summary>
        public PacketDecision Evaluate(
            int packetBytes,
            PacketDirection direction,
            double nowSeconds,
            in NetworkImpairmentSettings settings)
        {
            int mtuLimit = settings.mtuWarningBytes > 0 ? settings.mtuWarningBytes : 1200;
            bool exceedsMtu = packetBytes > mtuLimit;

            if (!settings.enabled)
            {
                return new PacketDecision(false, false, false, exceedsMtu, false, 0d, 0d);
            }

            bool appliesToDirection = direction == PacketDirection.Outbound
                ? settings.applyOutbound
                : settings.applyInbound;

            if (!appliesToDirection)
            {
                return new PacketDecision(false, false, false, exceedsMtu, false, 0d, 0d);
            }

            if (settings.blackoutActive)
            {
                return new PacketDecision(true, false, false, exceedsMtu, true, 0d, 0d);
            }

            lock (_sync)
            {
                GilbertElliottLossModel burstModel = direction == PacketDirection.Outbound
                    ? _outboundBurst
                    : _inboundBurst;
                TokenBucketShaper shaper = direction == PacketDirection.Outbound
                    ? _outboundShaper
                    : _inboundShaper;

                bool dropped;
                bool inBadBurst = false;
                if (settings.useBurstLoss)
                {
                    dropped = burstModel.ShouldDrop(
                        _rng,
                        settings.goodToBadProbability,
                        settings.badToGoodProbability,
                        settings.lossInGoodState,
                        settings.lossInBadState);
                    inBadBurst = burstModel.IsInBadState;
                }
                else
                {
                    dropped = settings.packetLossPercent > 0f &&
                              (_rng.NextDouble() * 100d) < settings.packetLossPercent;
                }

                if (dropped)
                {
                    return new PacketDecision(true, false, false, exceedsMtu, inBadBurst, 0d, 0d);
                }

                double bwDelayMs = shaper.Evaluate(
                    packetBytes,
                    nowSeconds,
                    settings.maxBandwidthKBps,
                    settings.overflowPolicy,
                    out bool bwDropped);

                if (bwDropped)
                {
                    return new PacketDecision(true, false, false, exceedsMtu, inBadBurst, 0d, 0d);
                }

                double latencyMult = direction == PacketDirection.Inbound
                    ? Math.Max(0d, settings.inboundLatencyMultiplier)
                    : 1d;

                double baseDelayMs = Math.Max(0d, settings.oneWayLatencyMs * latencyMult);
                double jitterOffsetMs = SampleJitterMs(settings.jitterMs, settings.jitterDistribution);
                double totalDelayMs = Math.Max(0d, baseDelayMs + jitterOffsetMs + bwDelayMs);

                bool reordered = settings.reorderPercent > 0f &&
                                 (_rng.NextDouble() * 100d) < settings.reorderPercent;
                if (reordered)
                {
                    double extra = Math.Max(1d, settings.reorderExtraDelayMs) * (0.5d + _rng.NextDouble());
                    totalDelayMs += extra;
                }

                bool duplicated = settings.duplicatePercent > 0f &&
                                  (_rng.NextDouble() * 100d) < settings.duplicatePercent;
                double duplicateDelayMs = duplicated
                    ? totalDelayMs + 2d + (_rng.NextDouble() * 15d)
                    : 0d;

                return new PacketDecision(
                    dropped: false,
                    duplicated: duplicated,
                    reordered: reordered,
                    exceedsMtu: exceedsMtu,
                    inBadBurstState: inBadBurst,
                    delayMs: totalDelayMs,
                    duplicateDelayMs: duplicateDelayMs);
            }
        }

        private double SampleJitterMs(float jitterMs, JitterDistribution distribution)
        {
            if (jitterMs <= 0f)
            {
                return 0d;
            }

            switch (distribution)
            {
                case JitterDistribution.Normal:
                {
                    double u1 = Math.Max(1e-7d, _rng.NextDouble());
                    double u2 = _rng.NextDouble();
                    double z = Math.Sqrt(-2.0d * Math.Log(u1)) * Math.Cos(2.0d * Math.PI * u2);
                    double sample = z * (jitterMs * 0.5d);
                    return Math.Clamp(sample, -jitterMs * 2d, jitterMs * 2d);
                }
                case JitterDistribution.Spiky:
                {
                    if (_rng.NextDouble() < 0.15d)
                    {
                        return jitterMs * (1.5d + (_rng.NextDouble() * 2.0d));
                    }

                    return ((_rng.NextDouble() * 2d) - 1d) * (jitterMs * 0.35d);
                }
                default:
                    return ((_rng.NextDouble() * 2d) - 1d) * jitterMs;
            }
        }
    }
}
