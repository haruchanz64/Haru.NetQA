using System;
using System.Collections.Generic;
using NetQAToolkit.Simulation.Core;

namespace NetQAToolkit.Simulation.Telemetry
{
    /// <summary>
    /// Thread-safe network traffic and impairment telemetry aggregator with rolling sample history
    /// and configurable bandwidth budget monitoring.
    /// </summary>
    public sealed class NetTelemetryCollector
    {
        private readonly object _sync = new object();
        private readonly NetSimRingBuffer<TelemetrySample> _history;
        private readonly Dictionary<string, ChannelTrafficStat> _channels = new Dictionary<string, ChannelTrafficStat>(StringComparer.Ordinal);

        private long _winOutBytes;
        private long _winInBytes;
        private int _winOutPackets;
        private int _winInPackets;
        private int _winDropped;
        private int _winDuplicated;
        private int _winReordered;
        private int _winMtuWarnings;
        private double _winLatencySumMs;
        private int _winLatencyCount;
        private int _winMaxPacketBytes;
        private bool _winBadBurstSeen;

        private long _totalOutBytes;
        private long _totalInBytes;
        private long _totalOutPackets;
        private long _totalInPackets;
        private long _totalDropped;
        private long _totalDuplicated;
        private long _totalReordered;
        private long _totalMtuWarnings;
        private double _totalLatencySumMs;
        private long _totalLatencyCount;
        private int _maxPacketBytes;
        private float _peakOutKBps;
        private float _peakInKBps;
        private int _budgetViolationWindows;
        private double _elapsedSeconds;

        /// <summary>Gets or sets the per-direction bandwidth alert threshold in KB/s (0 disables alerts).</summary>
        public float BandwidthBudgetKBps { get; set; } = 64f;

        /// <summary>Raised after each <see cref="CommitWindow"/> call with the newly committed <see cref="TelemetrySample"/>.</summary>
        public event Action<TelemetrySample> OnSampleCommitted;
        /// <summary>Raised after <see cref="CommitWindow"/> when outbound or inbound throughput exceeds <see cref="BandwidthBudgetKBps"/>.</summary>
        public event Action<TelemetrySample> OnBandwidthBudgetExceeded;

        /// <summary>
        /// Initializes a new telemetry collector with a fixed-capacity rolling sample history.
        /// </summary>
        public NetTelemetryCollector(int historyCapacity = 300)
        {
            _history = new NetSimRingBuffer<TelemetrySample>(Math.Max(16, historyCapacity));
        }

        /// <summary>
        /// Records a single relayed packet and its <see cref="PacketDecision"/> into both the active window
        /// and lifetime counters. Thread-safe for calls from background proxy socket threads.
        /// </summary>
        public void RecordPacket(
            PacketDirection direction,
            int byteLength,
            in PacketDecision decision,
            string channelName = null)
        {
            int bytes = Math.Max(0, byteLength);
            lock (_sync)
            {
                if (direction == PacketDirection.Outbound)
                {
                    _winOutBytes += bytes;
                    _winOutPackets++;
                    _totalOutBytes += bytes;
                    _totalOutPackets++;
                }
                else
                {
                    _winInBytes += bytes;
                    _winInPackets++;
                    _totalInBytes += bytes;
                    _totalInPackets++;
                }

                if (bytes > _winMaxPacketBytes) _winMaxPacketBytes = bytes;
                if (bytes > _maxPacketBytes) _maxPacketBytes = bytes;

                if (decision.Dropped)
                {
                    _winDropped++;
                    _totalDropped++;
                }
                else
                {
                    _winLatencySumMs += decision.DelayMs;
                    _winLatencyCount++;
                    _totalLatencySumMs += decision.DelayMs;
                    _totalLatencyCount++;
                }

                if (decision.Duplicated)
                {
                    _winDuplicated++;
                    _totalDuplicated++;
                }

                if (decision.Reordered)
                {
                    _winReordered++;
                    _totalReordered++;
                }

                if (decision.ExceedsMtu)
                {
                    _winMtuWarnings++;
                    _totalMtuWarnings++;
                }

                if (decision.InBadBurstState)
                {
                    _winBadBurstSeen = true;
                }

                if (!string.IsNullOrEmpty(channelName))
                {
                    RecordChannelInternal(channelName, direction, bytes);
                }
            }
        }

        /// <summary>
        /// Records custom logical channel, RPC, or SyncVar traffic from a netcode adapter or user script
        /// without altering raw proxy packet totals.
        /// </summary>
        public void RecordChannelTraffic(string channelName, PacketDirection direction, int byteLength)
        {
            if (string.IsNullOrEmpty(channelName))
            {
                return;
            }

            lock (_sync)
            {
                RecordChannelInternal(channelName, direction, Math.Max(0, byteLength));
            }
        }

        private void RecordChannelInternal(string channelName, PacketDirection direction, int bytes)
        {
            if (!_channels.TryGetValue(channelName, out ChannelTrafficStat stat))
            {
                stat = new ChannelTrafficStat { channelName = channelName };
            }

            if (direction == PacketDirection.Outbound)
            {
                stat.outboundBytes += bytes;
                stat.outboundPackets++;
            }
            else
            {
                stat.inboundBytes += bytes;
                stat.inboundPackets++;
            }

            if (bytes > stat.maxPacketBytes)
            {
                stat.maxPacketBytes = bytes;
            }

            _channels[channelName] = stat;
        }

        /// <summary>
        /// Flushes the current accumulation window into the rolling sample buffer, resets window counters,
        /// and invokes <see cref="OnSampleCommitted"/> (and <see cref="OnBandwidthBudgetExceeded"/> if over budget).
        /// </summary>
        public TelemetrySample CommitWindow(double windowDurationSeconds)
        {
            double dt = Math.Max(0.05d, windowDurationSeconds);
            TelemetrySample sample;
            bool exceeded;

            lock (_sync)
            {
                _elapsedSeconds += dt;
                float outKBps = (float)((_winOutBytes / 1024d) / dt);
                float inKBps = (float)((_winInBytes / 1024d) / dt);

                if (outKBps > _peakOutKBps) _peakOutKBps = outKBps;
                if (inKBps > _peakInKBps) _peakInKBps = inKBps;

                exceeded = BandwidthBudgetKBps > 0f &&
                           (outKBps > BandwidthBudgetKBps || inKBps > BandwidthBudgetKBps);
                if (exceeded)
                {
                    _budgetViolationWindows++;
                }

                sample = new TelemetrySample
                {
                    elapsedSeconds = _elapsedSeconds,
                    outboundKBps = outKBps,
                    inboundKBps = inKBps,
                    outboundPacketsPerSec = (float)(_winOutPackets / dt),
                    inboundPacketsPerSec = (float)(_winInPackets / dt),
                    droppedPackets = _winDropped,
                    duplicatedPackets = _winDuplicated,
                    reorderedPackets = _winReordered,
                    mtuWarnings = _winMtuWarnings,
                    avgAppliedLatencyMs = _winLatencyCount > 0
                        ? (float)(_winLatencySumMs / _winLatencyCount)
                        : 0f,
                    maxPacketBytes = _winMaxPacketBytes,
                    inBadBurstState = _winBadBurstSeen,
                    budgetExceeded = exceeded
                };

                _winOutBytes = 0;
                _winInBytes = 0;
                _winOutPackets = 0;
                _winInPackets = 0;
                _winDropped = 0;
                _winDuplicated = 0;
                _winReordered = 0;
                _winMtuWarnings = 0;
                _winLatencySumMs = 0;
                _winLatencyCount = 0;
                _winMaxPacketBytes = 0;
                _winBadBurstSeen = false;

                _history.Push(sample);
            }

            OnSampleCommitted?.Invoke(sample);
            if (exceeded)
            {
                OnBandwidthBudgetExceeded?.Invoke(sample);
            }

            return sample;
        }

        /// <summary>
        /// Attempts to retrieve the most recently committed <see cref="TelemetrySample"/>.
        /// </summary>
        public bool TryGetLatestSample(out TelemetrySample sample) => _history.TryGetLatest(out sample);

        /// <summary>
        /// Copies all retained telemetry samples into <paramref name="destination"/> in chronological order.
        /// </summary>
        public void CopyHistory(List<TelemetrySample> destination) => _history.CopyTo(destination);

        /// <summary>
        /// Copies all recorded channel stats into <paramref name="destination"/> sorted descending by combined byte volume.
        /// </summary>
        public void CopyChannelsSortedByBytes(List<ChannelTrafficStat> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            lock (_sync)
            {
                foreach (var kvp in _channels)
                {
                    destination.Add(kvp.Value);
                }
            }

            destination.Sort((a, b) =>
                (b.outboundBytes + b.inboundBytes).CompareTo(a.outboundBytes + a.inboundBytes));
        }

        /// <summary>
        /// Creates a complete <see cref="NetSimSessionSummary"/> snapshot combining lifetime counters,
        /// sorted channel statistics, and rolling sample history for export.
        /// </summary>
        public NetSimSessionSummary BuildSummary(
            string protocol,
            int listenPort,
            string targetEndpoint,
            NetworkImpairmentSettings activeSettings)
        {
            var summary = new NetSimSessionSummary
            {
                exportedUtc = DateTime.UtcNow.ToString("O"),
                protocol = protocol,
                listenPort = listenPort,
                targetEndpoint = targetEndpoint,
                configuredBudgetKBps = BandwidthBudgetKBps,
                activeSettings = activeSettings
            };

            lock (_sync)
            {
                summary.durationSeconds = _elapsedSeconds;
                summary.totalOutboundBytes = _totalOutBytes;
                summary.totalInboundBytes = _totalInBytes;
                summary.totalOutboundPackets = _totalOutPackets;
                summary.totalInboundPackets = _totalInPackets;
                summary.totalDroppedPackets = _totalDropped;
                summary.totalDuplicatedPackets = _totalDuplicated;
                summary.totalReorderedPackets = _totalReordered;
                summary.totalMtuWarnings = _totalMtuWarnings;
                summary.peakOutboundKBps = _peakOutKBps;
                summary.peakInboundKBps = _peakInKBps;
                summary.avgAppliedLatencyMs = _totalLatencyCount > 0
                    ? (float)(_totalLatencySumMs / _totalLatencyCount)
                    : 0f;
                summary.maxPacketBytes = _maxPacketBytes;
                summary.budgetViolationSeconds = _budgetViolationWindows;
            }

            CopyChannelsSortedByBytes(summary.channels);
            _history.CopyTo(summary.samples);
            return summary;
        }

        /// <summary>
        /// Clears all window accumulators, lifetime totals, channel breakdowns, and rolling sample history.
        /// </summary>
        public void Reset()
        {
            lock (_sync)
            {
                _winOutBytes = 0;
                _winInBytes = 0;
                _winOutPackets = 0;
                _winInPackets = 0;
                _winDropped = 0;
                _winDuplicated = 0;
                _winReordered = 0;
                _winMtuWarnings = 0;
                _winLatencySumMs = 0;
                _winLatencyCount = 0;
                _winMaxPacketBytes = 0;
                _winBadBurstSeen = false;

                _totalOutBytes = 0;
                _totalInBytes = 0;
                _totalOutPackets = 0;
                _totalInPackets = 0;
                _totalDropped = 0;
                _totalDuplicated = 0;
                _totalReordered = 0;
                _totalMtuWarnings = 0;
                _totalLatencySumMs = 0;
                _totalLatencyCount = 0;
                _maxPacketBytes = 0;
                _peakOutKBps = 0f;
                _peakInKBps = 0f;
                _budgetViolationWindows = 0;
                _elapsedSeconds = 0d;

                _channels.Clear();
                _history.Clear();
            }
        }
    }
}
