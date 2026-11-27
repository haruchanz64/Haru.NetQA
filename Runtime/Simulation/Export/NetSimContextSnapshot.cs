using System.Collections.Generic;
using System.Globalization;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Telemetry;

namespace NetQAToolkit.Simulation.Export
{
    /// <summary>
    /// Generates a flat key-value diagnostics map suitable for attaching to DevQAToolkit
    /// or any custom crash/QA logger accepting <see cref="IDictionary{TKey,TValue}"/>.
    /// </summary>
    public static class NetSimContextSnapshot
    {
        /// <summary>
        /// Writes invariant-culture diagnostic key-value pairs describing proxy state, active impairment
        /// configuration, and the most recent telemetry window into <paramref name="target"/>.
        /// Does nothing if <paramref name="target"/> is <c>null</c>.
        /// </summary>
        public static void Populate(
            IDictionary<string, string> target,
            NetTelemetryCollector telemetry,
            NetworkImpairmentSettings settings,
            bool proxyRunning,
            int listenPort,
            string targetEndpoint)
        {
            if (target == null) return;
            var ic = CultureInfo.InvariantCulture;

            target["ProxyRunning"] = proxyRunning ? "True" : "False";
            target["Route"] = proxyRunning ? $"127.0.0.1:{listenPort} -> {targetEndpoint}" : "Inactive";
            target["Preset"] = string.IsNullOrEmpty(settings.presetName) ? "Custom" : settings.presetName;
            target["ImpairmentEnabled"] = settings.enabled ? "True" : "False";
            target["Blackout"] = settings.blackoutActive ? "True" : "False";
            target["ConfiguredLatencyMs"] = $"{settings.oneWayLatencyMs.ToString("F1", ic)} ± {settings.jitterMs.ToString("F1", ic)}";
            target["EffectiveLossPercent"] = settings.GetEffectiveLossPercent().ToString("F2", ic);

            if (telemetry != null && telemetry.TryGetLatestSample(out TelemetrySample latest))
            {
                target["OutboundKBps"] = latest.outboundKBps.ToString("F2", ic);
                target["InboundKBps"] = latest.inboundKBps.ToString("F2", ic);
                target["DroppedLastWindow"] = latest.droppedPackets.ToString(ic);
                target["MtuWarningsLastWindow"] = latest.mtuWarnings.ToString(ic);
                target["BudgetExceeded"] = latest.budgetExceeded ? "True" : "False";
            }
        }
    }
}
