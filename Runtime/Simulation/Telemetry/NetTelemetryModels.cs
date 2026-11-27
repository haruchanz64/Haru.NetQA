using System;
using System.Collections.Generic;
using NetQAToolkit.Simulation.Core;

namespace NetQAToolkit.Simulation.Telemetry
{
    /// <summary>
    /// Aggregated network telemetry metrics committed for a single sampling window.
    /// </summary>
    [Serializable]
    public struct TelemetrySample
    {
        /// <summary>Cumulative session duration in seconds at the end of this window.</summary>
        public double elapsedSeconds;
        /// <summary>Outbound throughput in KB/s (1024 bytes/s) over this window.</summary>
        public float outboundKBps;
        /// <summary>Inbound throughput in KB/s (1024 bytes/s) over this window.</summary>
        public float inboundKBps;
        /// <summary>Outbound packet rate in packets per second over this window.</summary>
        public float outboundPacketsPerSec;
        /// <summary>Inbound packet rate in packets per second over this window.</summary>
        public float inboundPacketsPerSec;
        /// <summary>Number of packets dropped during this window.</summary>
        public int droppedPackets;
        /// <summary>Number of packets duplicated during this window.</summary>
        public int duplicatedPackets;
        /// <summary>Number of packets delayed for reordering during this window.</summary>
        public int reorderedPackets;
        /// <summary>Number of packets exceeding the MTU warning threshold during this window.</summary>
        public int mtuWarnings;
        /// <summary>Mean applied one-way delay in milliseconds across non-dropped packets in this window.</summary>
        public float avgAppliedLatencyMs;
        /// <summary>Largest single packet payload observed in bytes during this window.</summary>
        public int maxPacketBytes;
        /// <summary>Whether any packet in this window was evaluated during a Bad burst state or blackout.</summary>
        public bool inBadBurstState;
        /// <summary>Whether outbound or inbound throughput exceeded the configured bandwidth budget.</summary>
        public bool budgetExceeded;
    }

    /// <summary>
    /// Cumulative traffic counters grouped under a logical channel, RPC, or protocol label.
    /// </summary>
    [Serializable]
    public struct ChannelTrafficStat
    {
        /// <summary>Logical channel, RPC, or protocol name.</summary>
        public string channelName;
        /// <summary>Total outbound bytes recorded on this channel.</summary>
        public long outboundBytes;
        /// <summary>Total inbound bytes recorded on this channel.</summary>
        public long inboundBytes;
        /// <summary>Total outbound packet count recorded on this channel.</summary>
        public long outboundPackets;
        /// <summary>Total inbound packet count recorded on this channel.</summary>
        public long inboundPackets;
        /// <summary>Largest single packet payload observed in bytes on this channel.</summary>
        public int maxPacketBytes;
    }

    /// <summary>
    /// Serializable session report capturing route metadata, lifetime counters, active settings,
    /// per-channel stats, and rolling telemetry samples for JSON, CSV, Markdown, and ZIP export.
    /// </summary>
    [Serializable]
    public class NetSimSessionSummary
    {
        /// <summary>ISO-8601 UTC timestamp when this summary was generated.</summary>
        public string exportedUtc;
        /// <summary>Active proxy protocol label (for example, <c>"UDP"</c> or <c>"TCP"</c>).</summary>
        public string protocol;
        /// <summary>Localhost port bound by the proxy.</summary>
        public int listenPort;
        /// <summary>Target server endpoint formatted as <c>host:port</c>.</summary>
        public string targetEndpoint;
        /// <summary>Total elapsed telemetry time in seconds across committed windows.</summary>
        public double durationSeconds;
        /// <summary>Lifetime outbound payload bytes recorded.</summary>
        public long totalOutboundBytes;
        /// <summary>Lifetime inbound payload bytes recorded.</summary>
        public long totalInboundBytes;
        /// <summary>Lifetime outbound packet count recorded.</summary>
        public long totalOutboundPackets;
        /// <summary>Lifetime inbound packet count recorded.</summary>
        public long totalInboundPackets;
        /// <summary>Lifetime count of dropped packets.</summary>
        public long totalDroppedPackets;
        /// <summary>Lifetime count of duplicated packets.</summary>
        public long totalDuplicatedPackets;
        /// <summary>Lifetime count of reordered packets.</summary>
        public long totalReorderedPackets;
        /// <summary>Lifetime count of packets exceeding the MTU warning threshold.</summary>
        public long totalMtuWarnings;
        /// <summary>Highest single-window outbound throughput observed in KB/s.</summary>
        public float peakOutboundKBps;
        /// <summary>Highest single-window inbound throughput observed in KB/s.</summary>
        public float peakInboundKBps;
        /// <summary>Lifetime average applied one-way latency in milliseconds across non-dropped packets.</summary>
        public float avgAppliedLatencyMs;
        /// <summary>Largest single packet payload observed in bytes during the session.</summary>
        public int maxPacketBytes;
        /// <summary>Configured bandwidth budget threshold in KB/s when the summary was built.</summary>
        public float configuredBudgetKBps;
        /// <summary>Number of committed telemetry windows that exceeded <see cref="configuredBudgetKBps"/>.</summary>
        public int budgetViolationSeconds;
        /// <summary>Impairment settings active when the summary was captured.</summary>
        public NetworkImpairmentSettings activeSettings;
        /// <summary>Per-channel traffic statistics sorted descending by total bytes.</summary>
        public List<ChannelTrafficStat> channels = new List<ChannelTrafficStat>();
        /// <summary>Rolling telemetry sample history in chronological order.</summary>
        public List<TelemetrySample> samples = new List<TelemetrySample>();
    }
}
