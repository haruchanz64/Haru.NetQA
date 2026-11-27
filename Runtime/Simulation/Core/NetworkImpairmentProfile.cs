using System;
using UnityEngine;

namespace NetQAToolkit.Simulation.Core
{
    /// <summary>
    /// Statistical distribution used when sampling per-packet jitter offsets.
    /// </summary>
    public enum JitterDistribution
    {
        /// <summary>Uniform random offset in [-jitterMs, +jitterMs].</summary>
        Uniform = 0,
        /// <summary>Box-Muller Gaussian offset centered at 0 with standard deviation jitterMs * 0.5, clamped to +/- 2 * jitterMs.</summary>
        Normal = 1,
        /// <summary>Heavy-tailed distribution: 85% mild jitter (+/- 0.35x) and 15% positive lag spikes (1.5x to 3.5x).</summary>
        Spiky = 2
    }

    /// <summary>
    /// Action taken by <see cref="TokenBucketShaper"/> when a packet exceeds available bandwidth tokens.
    /// </summary>
    public enum BandwidthOverflowPolicy
    {
        /// <summary>Queue the packet by adding serialization delay until tokens replenish (drops if debt exceeds 5 seconds).</summary>
        Delay = 0,
        /// <summary>Drop the packet immediately when the token bucket cannot cover its size.</summary>
        Drop = 1
    }

    /// <summary>
    /// Direction of relayed traffic relative to the local game client.
    /// </summary>
    public enum PacketDirection
    {
        /// <summary>Traffic flowing from the local client through the proxy to the target server.</summary>
        Outbound = 0,
        /// <summary>Traffic flowing from the target server through the proxy back to the local client.</summary>
        Inbound = 1
    }

    /// <summary>
    /// Serializable configuration for network condition simulation.
    /// </summary>
    [Serializable]
    public struct NetworkImpairmentSettings
    {
        /// <summary>Human-readable label for the active preset or "Custom" when edited manually.</summary>
        public string presetName;
        /// <summary>Master switch enabling or bypassing all simulated impairments.</summary>
        public bool enabled;
        /// <summary>When <c>true</c>, drops 100% of UDP packets or stalls TCP streams to simulate a disconnect.</summary>
        public bool blackoutActive;

        /// <summary>Base one-way latency in milliseconds added to outbound (and scaled inbound) traffic.</summary>
        [Header("Latency & Jitter (One-Way)")]
        [Min(0f)] public float oneWayLatencyMs;
        /// <summary>Jitter magnitude in milliseconds interpreted according to <see cref="jitterDistribution"/>.</summary>
        [Min(0f)] public float jitterMs;
        /// <summary>Distribution curve used to sample per-packet jitter.</summary>
        public JitterDistribution jitterDistribution;

        /// <summary>Independent per-packet drop percentage in [0, 100] used when <see cref="useBurstLoss"/> is <c>false</c>.</summary>
        [Header("Packet Loss")]
        [Range(0f, 100f)] public float packetLossPercent;
        /// <summary>When <c>true</c>, replaces uniform random loss with the two-state Gilbert-Elliott burst loss model.</summary>
        public bool useBurstLoss;
        /// <summary>Gilbert-Elliott probability in [0, 1] of entering the Bad burst state on each packet.</summary>
        [Range(0f, 1f)] public float goodToBadProbability;
        /// <summary>Gilbert-Elliott probability in [0, 1] of returning to the Good state on each packet.</summary>
        [Range(0f, 1f)] public float badToGoodProbability;
        /// <summary>Gilbert-Elliott drop probability in [0, 1] while in the Good state.</summary>
        [Range(0f, 1f)] public float lossInGoodState;
        /// <summary>Gilbert-Elliott drop probability in [0, 1] while in the Bad burst state.</summary>
        [Range(0f, 1f)] public float lossInBadState;

        /// <summary>Percentage chance in [0, 100] of injecting extra delay so later packets overtake this packet.</summary>
        [Header("Reordering & Duplication")]
        [Range(0f, 100f)] public float reorderPercent;
        /// <summary>Base extra delay in milliseconds (scaled by 0.5x to 1.5x) applied to reordered packets.</summary>
        [Min(0f)] public float reorderExtraDelayMs;
        /// <summary>Percentage chance in [0, 100] of scheduling an additional copy of a non-dropped packet.</summary>
        [Range(0f, 100f)] public float duplicatePercent;

        /// <summary>Per-direction bandwidth ceiling in KB/s (1024 bytes/s); 0 disables bandwidth shaping.</summary>
        [Header("Bandwidth & MTU")]
        [Min(0f)] public float maxBandwidthKBps;
        /// <summary>Behavior when traffic exceeds <see cref="maxBandwidthKBps"/> (delay pacing or drop).</summary>
        public BandwidthOverflowPolicy overflowPolicy;
        /// <summary>Payload size threshold in bytes above which packets trigger MTU fragmentation warnings.</summary>
        [Min(64)] public int mtuWarningBytes;

        /// <summary>Whether impairments apply to outbound (client-to-server) traffic.</summary>
        [Header("Directionality")]
        public bool applyOutbound;
        /// <summary>Whether impairments apply to inbound (server-to-client) traffic.</summary>
        public bool applyInbound;
        /// <summary>Multiplier applied to <see cref="oneWayLatencyMs"/> for inbound packets to model asymmetric links.</summary>
        [Min(0f)] public float inboundLatencyMultiplier;

        /// <summary>Gets a low-latency local network preset (1 ms one-way, 0.5 ms uniform jitter, 0% loss).</summary>
        public static NetworkImpairmentSettings IdealLan => new NetworkImpairmentSettings
        {
            presetName = "Ideal LAN",
            enabled = true,
            blackoutActive = false,
            oneWayLatencyMs = 1f,
            jitterMs = 0.5f,
            jitterDistribution = JitterDistribution.Uniform,
            packetLossPercent = 0f,
            useBurstLoss = false,
            goodToBadProbability = 0.01f,
            badToGoodProbability = 0.5f,
            lossInGoodState = 0f,
            lossInBadState = 0.25f,
            reorderPercent = 0f,
            reorderExtraDelayMs = 10f,
            duplicatePercent = 0f,
            maxBandwidthKBps = 0f,
            overflowPolicy = BandwidthOverflowPolicy.Delay,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1f
        };

        /// <summary>Gets a typical home Wi-Fi preset (20 ms one-way, 6 ms normal jitter, 0.5% random loss).</summary>
        public static NetworkImpairmentSettings GoodWifi => new NetworkImpairmentSettings
        {
            presetName = "Good Wi-Fi",
            enabled = true,
            blackoutActive = false,
            oneWayLatencyMs = 20f,
            jitterMs = 6f,
            jitterDistribution = JitterDistribution.Normal,
            packetLossPercent = 0.5f,
            useBurstLoss = false,
            goodToBadProbability = 0.02f,
            badToGoodProbability = 0.4f,
            lossInGoodState = 0.002f,
            lossInBadState = 0.25f,
            reorderPercent = 0.5f,
            reorderExtraDelayMs = 15f,
            duplicatePercent = 0.1f,
            maxBandwidthKBps = 0f,
            overflowPolicy = BandwidthOverflowPolicy.Delay,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1f
        };

        /// <summary>Gets a congested public Wi-Fi preset (55 ms one-way, 35 ms spiky jitter, burst loss, 128 KB/s cap).</summary>
        public static NetworkImpairmentSettings CafeWifi => new NetworkImpairmentSettings
        {
            presetName = "Crowded Cafe Wi-Fi",
            enabled = true,
            blackoutActive = false,
            oneWayLatencyMs = 55f,
            jitterMs = 35f,
            jitterDistribution = JitterDistribution.Spiky,
            packetLossPercent = 0f,
            useBurstLoss = true,
            goodToBadProbability = 0.05f,
            badToGoodProbability = 0.25f,
            lossInGoodState = 0.005f,
            lossInBadState = 0.35f,
            reorderPercent = 3f,
            reorderExtraDelayMs = 45f,
            duplicatePercent = 0.5f,
            maxBandwidthKBps = 128f,
            overflowPolicy = BandwidthOverflowPolicy.Delay,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1.15f
        };

        /// <summary>Gets a mobile 4G / LTE preset (42 ms one-way, 18 ms normal jitter, burst loss, 256 KB/s cap).</summary>
        public static NetworkImpairmentSettings Mobile4G => new NetworkImpairmentSettings
        {
            presetName = "Mobile 4G / LTE",
            enabled = true,
            blackoutActive = false,
            oneWayLatencyMs = 42f,
            jitterMs = 18f,
            jitterDistribution = JitterDistribution.Normal,
            packetLossPercent = 0f,
            useBurstLoss = true,
            goodToBadProbability = 0.03f,
            badToGoodProbability = 0.35f,
            lossInGoodState = 0.002f,
            lossInBadState = 0.2f,
            reorderPercent = 1.5f,
            reorderExtraDelayMs = 25f,
            duplicatePercent = 0.2f,
            maxBandwidthKBps = 256f,
            overflowPolicy = BandwidthOverflowPolicy.Delay,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1f
        };

        /// <summary>Gets a weak mobile 3G preset (130 ms one-way, 55 ms spiky jitter, heavy burst loss, 48 KB/s cap).</summary>
        public static NetworkImpairmentSettings Mobile3G => new NetworkImpairmentSettings
        {
            presetName = "Mobile 3G / Weak Signal",
            enabled = true,
            blackoutActive = false,
            oneWayLatencyMs = 130f,
            jitterMs = 55f,
            jitterDistribution = JitterDistribution.Spiky,
            packetLossPercent = 0f,
            useBurstLoss = true,
            goodToBadProbability = 0.08f,
            badToGoodProbability = 0.22f,
            lossInGoodState = 0.01f,
            lossInBadState = 0.45f,
            reorderPercent = 5f,
            reorderExtraDelayMs = 60f,
            duplicatePercent = 1f,
            maxBandwidthKBps = 48f,
            overflowPolicy = BandwidthOverflowPolicy.Delay,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1.25f
        };

        /// <summary>Gets a cross-region high-ping preset modeling SEA to North America (115 ms one-way, 15 ms normal jitter, 1.2% loss).</summary>
        public static NetworkImpairmentSettings SeaToNaHighPing => new NetworkImpairmentSettings
        {
            presetName = "Cross-Region (SEA <-> NA)",
            enabled = true,
            blackoutActive = false,
            oneWayLatencyMs = 115f,
            jitterMs = 15f,
            jitterDistribution = JitterDistribution.Normal,
            packetLossPercent = 1.2f,
            useBurstLoss = false,
            goodToBadProbability = 0.02f,
            badToGoodProbability = 0.4f,
            lossInGoodState = 0.005f,
            lossInBadState = 0.25f,
            reorderPercent = 1f,
            reorderExtraDelayMs = 20f,
            duplicatePercent = 0.1f,
            maxBandwidthKBps = 0f,
            overflowPolicy = BandwidthOverflowPolicy.Delay,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1f
        };

        /// <summary>Gets a severely bandwidth-capped preset (16 KB/s cap with drop-on-overflow policy).</summary>
        public static NetworkImpairmentSettings BandwidthStarved => new NetworkImpairmentSettings
        {
            presetName = "Bandwidth Starved (16 KB/s)",
            enabled = true,
            blackoutActive = false,
            oneWayLatencyMs = 35f,
            jitterMs = 10f,
            jitterDistribution = JitterDistribution.Uniform,
            packetLossPercent = 0.5f,
            useBurstLoss = false,
            goodToBadProbability = 0.02f,
            badToGoodProbability = 0.4f,
            lossInGoodState = 0f,
            lossInBadState = 0.2f,
            reorderPercent = 0f,
            reorderExtraDelayMs = 10f,
            duplicatePercent = 0f,
            maxBandwidthKBps = 16f,
            overflowPolicy = BandwidthOverflowPolicy.Drop,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1f
        };

        /// <summary>Gets a total blackout preset with <see cref="blackoutActive"/> enabled (100% packet drop or TCP stall).</summary>
        public static NetworkImpairmentSettings TotalBlackout => new NetworkImpairmentSettings
        {
            presetName = "Total Blackout (Disconnect)",
            enabled = true,
            blackoutActive = true,
            oneWayLatencyMs = 0f,
            jitterMs = 0f,
            jitterDistribution = JitterDistribution.Uniform,
            packetLossPercent = 100f,
            useBurstLoss = false,
            goodToBadProbability = 1f,
            badToGoodProbability = 0f,
            lossInGoodState = 1f,
            lossInBadState = 1f,
            reorderPercent = 0f,
            reorderExtraDelayMs = 0f,
            duplicatePercent = 0f,
            maxBandwidthKBps = 0f,
            overflowPolicy = BandwidthOverflowPolicy.Drop,
            mtuWarningBytes = 1200,
            applyOutbound = true,
            applyInbound = true,
            inboundLatencyMultiplier = 1f
        };

        /// <summary>
        /// Clamps all numeric fields to valid non-negative or probability bounds in place.
        /// </summary>
        public void Clamp()
        {
            oneWayLatencyMs = Mathf.Max(0f, oneWayLatencyMs);
            jitterMs = Mathf.Max(0f, jitterMs);
            packetLossPercent = Mathf.Clamp(packetLossPercent, 0f, 100f);
            goodToBadProbability = Mathf.Clamp01(goodToBadProbability);
            badToGoodProbability = Mathf.Clamp01(badToGoodProbability);
            lossInGoodState = Mathf.Clamp01(lossInGoodState);
            lossInBadState = Mathf.Clamp01(lossInBadState);
            reorderPercent = Mathf.Clamp(reorderPercent, 0f, 100f);
            reorderExtraDelayMs = Mathf.Max(0f, reorderExtraDelayMs);
            duplicatePercent = Mathf.Clamp(duplicatePercent, 0f, 100f);
            maxBandwidthKBps = Mathf.Max(0f, maxBandwidthKBps);
            mtuWarningBytes = Mathf.Max(64, mtuWarningBytes);
            inboundLatencyMultiplier = Mathf.Max(0f, inboundLatencyMultiplier);
        }

        /// <summary>
        /// Calculates the effective long-run packet loss percentage in [0, 100], accounting for
        /// <see cref="enabled"/>, <see cref="blackoutActive"/>, and Gilbert-Elliott steady-state loss.
        /// </summary>
        /// <returns>Expected packet loss percentage in [0, 100].</returns>
        public float GetEffectiveLossPercent()
        {
            if (!enabled) return 0f;
            if (blackoutActive) return 100f;
            if (!useBurstLoss) return Mathf.Clamp(packetLossPercent, 0f, 100f);

            return GilbertElliottLossModel.ComputeSteadyStateLossRate(
                goodToBadProbability,
                badToGoodProbability,
                lossInGoodState,
                lossInBadState) * 100f;
        }
    }

    /// <summary>
    /// Reusable ScriptableObject asset storing a named network impairment profile.
    /// </summary>
    [CreateAssetMenu(fileName = "NetQAProfile", menuName = "NetQAToolkit/Network Impairment Profile", order = 100)]
    public class NetworkImpairmentProfile : ScriptableObject
    {
        /// <summary>Free-form notes describing the intended test scenario for this asset.</summary>
        [TextArea(2, 4)]
        public string description = "Custom network condition profile for QA and multiplayer testing.";

        /// <summary>Stored network impairment parameters clamped on Inspector validation.</summary>
        public NetworkImpairmentSettings settings = NetworkImpairmentSettings.GoodWifi;

        private void OnValidate()
        {
            settings.Clamp();
        }
    }
}
