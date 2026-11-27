using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using NetQAToolkit.Simulation.Telemetry;
using UnityEngine;

namespace NetQAToolkit.Simulation.Export
{
    /// <summary>
    /// Exports NetQAToolkit telemetry sessions to JSON, CSV, Markdown summaries,
    /// or portable zero-dependency .zip bundles for QA bug tickets.
    /// </summary>
    public static class NetSimExporter
    {
        /// <summary>
        /// Serializes <paramref name="summary"/> to JSON using Unity's <see cref="JsonUtility"/>.
        /// </summary>
        public static string ToJson(NetSimSessionSummary summary, bool prettyPrint = true)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));
            return JsonUtility.ToJson(summary, prettyPrint);
        }

        /// <summary>
        /// Formats the rolling telemetry sample timeline in <paramref name="summary"/> as an invariant-culture CSV table.
        /// </summary>
        public static string ToCsv(NetSimSessionSummary summary)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));

            var sb = new StringBuilder(2048);
            sb.AppendLine("elapsed_sec,outbound_kbps,inbound_kbps,outbound_pps,inbound_pps,dropped,duplicated,reordered,mtu_warnings,avg_latency_ms,max_packet_bytes,bad_burst,budget_exceeded");

            var ic = CultureInfo.InvariantCulture;
            if (summary.samples != null)
            {
                for (int i = 0; i < summary.samples.Count; i++)
                {
                    var s = summary.samples[i];
                    sb.Append(s.elapsedSeconds.ToString("F2", ic)).Append(',')
                      .Append(s.outboundKBps.ToString("F3", ic)).Append(',')
                      .Append(s.inboundKBps.ToString("F3", ic)).Append(',')
                      .Append(s.outboundPacketsPerSec.ToString("F2", ic)).Append(',')
                      .Append(s.inboundPacketsPerSec.ToString("F2", ic)).Append(',')
                      .Append(s.droppedPackets.ToString(ic)).Append(',')
                      .Append(s.duplicatedPackets.ToString(ic)).Append(',')
                      .Append(s.reorderedPackets.ToString(ic)).Append(',')
                      .Append(s.mtuWarnings.ToString(ic)).Append(',')
                      .Append(s.avgAppliedLatencyMs.ToString("F2", ic)).Append(',')
                      .Append(s.maxPacketBytes.ToString(ic)).Append(',')
                      .Append(s.inBadBurstState ? "1" : "0").Append(',')
                      .AppendLine(s.budgetExceeded ? "1" : "0");
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Generates a human-readable Markdown report summarizing route details, impairment settings,
        /// aggregate traffic metrics, and optional per-channel breakdowns.
        /// </summary>
        public static string ToMarkdown(NetSimSessionSummary summary)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));

            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(1024);
            sb.AppendLine("# NetQAToolkit Live Simulation Report");
            sb.AppendLine();
            sb.AppendLine($"- **Exported (UTC):** `{summary.exportedUtc}`");
            sb.AppendLine($"- **Protocol / Route:** `{summary.protocol}` `127.0.0.1:{summary.listenPort}` -> `{summary.targetEndpoint}`");
            sb.AppendLine($"- **Duration:** {summary.durationSeconds.ToString("F1", ic)}s");
            sb.AppendLine($"- **Active Preset:** `{summary.activeSettings.presetName}` (Enabled: `{summary.activeSettings.enabled}`, Blackout: `{summary.activeSettings.blackoutActive}`)");
            sb.AppendLine($"- **Configured Impairment:** Latency `{summary.activeSettings.oneWayLatencyMs.ToString("F1", ic)} ms` (±`{summary.activeSettings.jitterMs.ToString("F1", ic)} ms`), Effective Loss `{summary.activeSettings.GetEffectiveLossPercent().ToString("F2", ic)}%`, Cap `{summary.activeSettings.maxBandwidthKBps.ToString("F1", ic)} KB/s`");
            sb.AppendLine();
            sb.AppendLine("## Traffic Summary");
            sb.AppendLine("| Metric | Value |");
            sb.AppendLine("| :--- | ---: |");
            sb.AppendLine($"| Outbound Total | {(summary.totalOutboundBytes / 1024d).ToString("F2", ic)} KB ({summary.totalOutboundPackets} pkts) |");
            sb.AppendLine($"| Inbound Total | {(summary.totalInboundBytes / 1024d).ToString("F2", ic)} KB ({summary.totalInboundPackets} pkts) |");
            sb.AppendLine($"| Peak Outbound / Inbound | {summary.peakOutboundKBps.ToString("F2", ic)} / {summary.peakInboundKBps.ToString("F2", ic)} KB/s |");
            sb.AppendLine($"| Avg Applied One-Way Latency | {summary.avgAppliedLatencyMs.ToString("F1", ic)} ms |");
            sb.AppendLine($"| Dropped / Duplicated / Reordered | {summary.totalDroppedPackets} / {summary.totalDuplicatedPackets} / {summary.totalReorderedPackets} |");
            sb.AppendLine($"| Max Packet / MTU Warnings | {summary.maxPacketBytes} B / {summary.totalMtuWarnings} |");
            sb.AppendLine($"| Budget Violations (> {summary.configuredBudgetKBps.ToString("F1", ic)} KB/s) | {summary.budgetViolationSeconds} windows |");

            if (summary.channels != null && summary.channels.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## Channel Breakdown");
                sb.AppendLine("| Channel | Outbound KB | Inbound KB | Packets | Max Packet |");
                sb.AppendLine("| :--- | ---: | ---: | ---: | ---: |");
                for (int i = 0; i < summary.channels.Count; i++)
                {
                    var ch = summary.channels[i];
                    sb.AppendLine($"| `{ch.channelName}` | {(ch.outboundBytes / 1024d).ToString("F2", ic)} | {(ch.inboundBytes / 1024d).ToString("F2", ic)} | {ch.outboundPackets + ch.inboundPackets} | {ch.maxPacketBytes} B |");
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Creates (or overwrites) a portable <c>.zip</c> archive containing <c>summary.json</c>,
        /// <c>timeline.csv</c>, and <c>report.md</c>, creating parent directories as needed.
        /// </summary>
        public static string WriteZipBundle(NetSimSessionSummary summary, string outputZipPath)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));
            if (string.IsNullOrWhiteSpace(outputZipPath)) throw new ArgumentException("Output path is required.", nameof(outputZipPath));

            string dir = Path.GetDirectoryName(outputZipPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(outputZipPath))
            {
                File.Delete(outputZipPath);
            }

            using (var archive = ZipFile.Open(outputZipPath, ZipArchiveMode.Create))
            {
                WriteTextEntry(archive, "summary.json", ToJson(summary, true));
                WriteTextEntry(archive, "timeline.csv", ToCsv(summary));
                WriteTextEntry(archive, "report.md", ToMarkdown(summary));
            }

            return outputZipPath;
        }

        private static void WriteTextEntry(ZipArchive archive, string entryName, string content)
        {
            var entry = archive.CreateEntry(entryName, System.IO.Compression.CompressionLevel.Optimal);
            using (var writer = new StreamWriter(entry.Open(), Encoding.UTF8))
            {
                writer.Write(content);
            }
        }
    }
}
