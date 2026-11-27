using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using NetQAToolkit.Editor.Audit;
using NetQAToolkit.Editor.Audit.Core;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Export;
using NetQAToolkit.Simulation.Telemetry;
using UnityEngine;

namespace NetQAToolkit.Editor.Export
{
    /// <summary>
    /// Serializable snapshot of a <see cref="ChaosTimeline"/>'s runtime state at export time.
    /// </summary>
    [Serializable]
    public sealed class NetQAChaosStateSnapshot
    {
        public bool isRunning;
        public bool loop;
        public int currentPhaseIndex = -1;
        public string currentPhaseName;
        public float phaseElapsedSeconds;
        public float phaseDurationSeconds;
        public float totalElapsedSeconds;
        public int phaseCount;

        public static NetQAChaosStateSnapshot FromTimeline(ChaosTimeline timeline)
        {
            if (timeline == null)
            {
                return new NetQAChaosStateSnapshot
                {
                    isRunning = false,
                    loop = false,
                    currentPhaseIndex = -1,
                    currentPhaseName = "None",
                    phaseCount = 0
                };
            }

            var current = timeline.CurrentPhase;
            return new NetQAChaosStateSnapshot
            {
                isRunning = timeline.IsRunning,
                loop = timeline.loop,
                currentPhaseIndex = timeline.CurrentPhaseIndex,
                currentPhaseName = current != null ? current.phaseName : "Idle",
                phaseElapsedSeconds = timeline.PhaseElapsedSeconds,
                phaseDurationSeconds = current != null ? current.durationSeconds : 0f,
                totalElapsedSeconds = timeline.TotalElapsedSeconds,
                phaseCount = timeline.phases != null ? timeline.phases.Count : 0
            };
        }
    }

    /// <summary>
    /// Serializable framework breakdown count used in <see cref="NetQACombinedReport"/>.
    /// </summary>
    [Serializable]
    public struct NetQAFrameworkCount
    {
        public string framework;
        public int count;
    }

    /// <summary>
    /// Unified QA report combining the latest Static Multiplayer Audit Report and the latest
    /// Live Network Simulation telemetry summary and Chaos Timeline state.
    /// </summary>
    [Serializable]
    public sealed class NetQACombinedReport
    {
        public string exportedUtc;
        public bool hasStaticAudit;
        public bool hasLiveSimulation;
        public AuditReport staticAudit;
        public List<NetQAFrameworkCount> issuesByFramework = new List<NetQAFrameworkCount>();
        public NetSimSessionSummary liveSimulation;
        public NetQAChaosStateSnapshot chaosTimeline;
    }

    /// <summary>
    /// Exports a unified Markdown, JSON, or portable .zip QA bundle combining Static Multiplayer Audit
    /// findings with Live Network Simulation telemetry and Chaos Timeline status.
    /// </summary>
    public static class NetQACombinedExporter
    {
        /// <summary>
        /// Builds a <see cref="NetQACombinedReport"/> from the latest static audit report, live simulation
        /// summary, and optional chaos timeline state.
        /// </summary>
        public static NetQACombinedReport BuildCombinedReport(
            AuditReport staticAudit,
            NetSimSessionSummary liveSimulation,
            ChaosTimeline chaosTimeline = null)
        {
            var combined = new NetQACombinedReport
            {
                exportedUtc = DateTime.UtcNow.ToString("O"),
                hasStaticAudit = staticAudit != null,
                hasLiveSimulation = liveSimulation != null,
                staticAudit = staticAudit,
                liveSimulation = liveSimulation,
                chaosTimeline = NetQAChaosStateSnapshot.FromTimeline(chaosTimeline)
            };

            if (staticAudit != null && staticAudit.issues != null)
            {
                var counts = new Dictionary<NetcodeFramework, int>();
                for (int i = 0; i < staticAudit.issues.Count; i++)
                {
                    var fw = staticAudit.issues[i].framework;
                    counts.TryGetValue(fw, out int existing);
                    counts[fw] = existing + 1;
                }

                foreach (var kvp in counts)
                {
                    combined.issuesByFramework.Add(new NetQAFrameworkCount
                    {
                        framework = kvp.Key.ToString(),
                        count = kvp.Value
                    });
                }

                combined.issuesByFramework.Sort((a, b) => string.Compare(a.framework, b.framework, StringComparison.Ordinal));
            }

            return combined;
        }

        /// <summary>
        /// Serializes a combined report to JSON using Unity's <see cref="JsonUtility"/>.
        /// </summary>
        public static string ToJson(NetQACombinedReport combined, bool prettyPrint = true)
        {
            if (combined == null) throw new ArgumentNullException(nameof(combined));
            return JsonUtility.ToJson(combined, prettyPrint);
        }

        /// <summary>
        /// Builds and serializes a combined QA report to JSON.
        /// </summary>
        public static string ToJson(
            AuditReport staticAudit,
            NetSimSessionSummary liveSimulation,
            ChaosTimeline chaosTimeline = null,
            bool prettyPrint = true)
        {
            return ToJson(BuildCombinedReport(staticAudit, liveSimulation, chaosTimeline), prettyPrint);
        }

        /// <summary>
        /// Formats a <see cref="NetQACombinedReport"/> into a unified GitHub-flavored Markdown QA bundle.
        /// </summary>
        public static string ToMarkdown(NetQACombinedReport combined)
        {
            if (combined == null) throw new ArgumentNullException(nameof(combined));

            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(4096);

            sb.AppendLine("# NetQAToolkit Combined Multiplayer QA Report");
            sb.AppendLine();
            sb.AppendLine($"- **Exported (UTC):** `{combined.exportedUtc}`");
            sb.AppendLine($"- **Static Audit Included:** `{(combined.hasStaticAudit ? "Yes" : "No")}`");
            sb.AppendLine($"- **Live Simulation Included:** `{(combined.hasLiveSimulation ? "Yes" : "No")}`");
            sb.AppendLine();

            // Section 1: Static Multiplayer Audit
            sb.AppendLine("## 1. Static Multiplayer Audit");
            sb.AppendLine();
            if (!combined.hasStaticAudit || combined.staticAudit == null)
            {
                sb.AppendLine("_No static audit report captured in this session._");
                sb.AppendLine();
            }
            else
            {
                var audit = combined.staticAudit;
                sb.AppendLine($"- **Readiness Health Score:** **{audit.readinessScore} / 100**");
                sb.AppendLine($"- **Scan Scope:** `{audit.scopeName}` (Generated: `{audit.generatedUtc}`)");
                sb.AppendLine($"- **Scanned:** {audit.scannedGameObjects} GameObjects, {audit.scannedNetworkObjects} NetworkObjects, {audit.scannedNetworkBehaviours} NetworkBehaviours, {audit.scannedPrefabs} Prefabs");
                sb.AppendLine($"- **Issues by Severity:** {audit.errorCount} Errors, {audit.warningCount} Warnings, {audit.infoCount} Info");

                if (combined.issuesByFramework != null && combined.issuesByFramework.Count > 0)
                {
                    var fwParts = new List<string>(combined.issuesByFramework.Count);
                    for (int i = 0; i < combined.issuesByFramework.Count; i++)
                    {
                        var fc = combined.issuesByFramework[i];
                        fwParts.Add($"{fc.framework}: {fc.count}");
                    }
                    sb.AppendLine($"- **Issues by Framework:** {string.Join(", ", fwParts)}");
                }

                sb.AppendLine();
                if (audit.issues == null || audit.issues.Count == 0)
                {
                    sb.AppendLine("All enabled multiplayer audit checks passed with zero issues.");
                    sb.AppendLine();
                }
                else
                {
                    sb.AppendLine("| Severity | Rule | Category | Framework | Target | Message |");
                    sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");
                    for (int i = 0; i < audit.issues.Count; i++)
                    {
                        var issue = audit.issues[i];
                        string target = !string.IsNullOrEmpty(issue.objectPath) ? issue.objectPath : issue.assetPath;
                        string safeMsg = (issue.message ?? string.Empty).Replace("|", "\\|");
                        sb.AppendLine($"| **{issue.severity}** | `{issue.ruleId}` | {issue.category} | {issue.framework} | `{target}` | {safeMsg} |");
                    }
                    sb.AppendLine();
                }
            }

            // Section 2: Live Network Simulation & Telemetry
            sb.AppendLine("## 2. Live Network Simulation & Telemetry");
            sb.AppendLine();
            if (!combined.hasLiveSimulation || combined.liveSimulation == null)
            {
                sb.AppendLine("_No live simulation telemetry snapshot captured in this session._");
                sb.AppendLine();
            }
            else
            {
                var sim = combined.liveSimulation;
                var s = sim.activeSettings;
                string presetName = string.IsNullOrEmpty(s.presetName) ? "Custom" : s.presetName;

                sb.AppendLine($"- **Protocol / Route:** `{sim.protocol}` `127.0.0.1:{sim.listenPort}` -> `{sim.targetEndpoint}`");
                sb.AppendLine($"- **Session Duration:** {sim.durationSeconds.ToString("F1", ic)}s");
                sb.AppendLine($"- **Active Impairment Profile:** `{presetName}` (Enabled: `{s.enabled}`, Blackout: `{s.blackoutActive}`)");
                sb.AppendLine($"- **Impairment Settings:** Latency `{s.oneWayLatencyMs.ToString("F1", ic)} ms` (±`{s.jitterMs.ToString("F1", ic)} ms`, `{s.jitterDistribution}`), Effective Loss `{s.GetEffectiveLossPercent().ToString("F2", ic)}%`, Reorder `{s.reorderPercent.ToString("F1", ic)}%`, Duplicate `{s.duplicatePercent.ToString("F1", ic)}%`, Cap `{s.maxBandwidthKBps.ToString("F1", ic)} KB/s`");

                if (combined.chaosTimeline != null)
                {
                    var ct = combined.chaosTimeline;
                    string chaosDesc = ct.isRunning
                        ? $"Running — Phase {ct.currentPhaseIndex + 1}/{ct.phaseCount} (`{ct.currentPhaseName}`, {ct.phaseElapsedSeconds.ToString("F1", ic)}s / {ct.phaseDurationSeconds.ToString("F1", ic)}s, Total {ct.totalElapsedSeconds.ToString("F1", ic)}s)"
                        : $"Stopped ({ct.phaseCount} phase(s) configured, Loop: `{ct.loop}`)";
                    sb.AppendLine($"- **Chaos Timeline:** {chaosDesc}");
                }

                sb.AppendLine();
                sb.AppendLine("| Metric | Value |");
                sb.AppendLine("| :--- | ---: |");
                sb.AppendLine($"| Outbound Total | {(sim.totalOutboundBytes / 1024d).ToString("F2", ic)} KB ({sim.totalOutboundPackets} pkts) |");
                sb.AppendLine($"| Inbound Total | {(sim.totalInboundBytes / 1024d).ToString("F2", ic)} KB ({sim.totalInboundPackets} pkts) |");
                sb.AppendLine($"| Peak Outbound / Inbound | {sim.peakOutboundKBps.ToString("F2", ic)} / {sim.peakInboundKBps.ToString("F2", ic)} KB/s |");
                sb.AppendLine($"| Avg Applied One-Way Latency | {sim.avgAppliedLatencyMs.ToString("F1", ic)} ms |");
                sb.AppendLine($"| Dropped / Duplicated / Reordered | {sim.totalDroppedPackets} / {sim.totalDuplicatedPackets} / {sim.totalReorderedPackets} |");
                sb.AppendLine($"| Max Packet / MTU Warnings | {sim.maxPacketBytes} B / {sim.totalMtuWarnings} |");
                sb.AppendLine($"| Budget Violations (> {sim.configuredBudgetKBps.ToString("F1", ic)} KB/s) | {sim.budgetViolationSeconds} windows |");

                if (sim.channels != null && sim.channels.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("### Channel Breakdown");
                    sb.AppendLine("| Channel | Outbound KB | Inbound KB | Packets | Max Packet |");
                    sb.AppendLine("| :--- | ---: | ---: | ---: | ---: |");
                    for (int i = 0; i < sim.channels.Count; i++)
                    {
                        var ch = sim.channels[i];
                        sb.AppendLine($"| `{ch.channelName}` | {(ch.outboundBytes / 1024d).ToString("F2", ic)} | {(ch.inboundBytes / 1024d).ToString("F2", ic)} | {ch.outboundPackets + ch.inboundPackets} | {ch.maxPacketBytes} B |");
                    }
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Builds and formats a combined QA report as Markdown.
        /// </summary>
        public static string ToMarkdown(
            AuditReport staticAudit,
            NetSimSessionSummary liveSimulation,
            ChaosTimeline chaosTimeline = null)
        {
            return ToMarkdown(BuildCombinedReport(staticAudit, liveSimulation, chaosTimeline));
        }

        /// <summary>
        /// Writes a portable <c>.zip</c> QA bundle containing combined Markdown &amp; JSON reports alongside
        /// standalone static audit and simulation artifacts when present.
        /// </summary>
        public static string WriteZipBundle(NetQACombinedReport combined, string outputZipPath)
        {
            if (combined == null) throw new ArgumentNullException(nameof(combined));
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
                WriteTextEntry(archive, "combined_report.md", ToMarkdown(combined));
                WriteTextEntry(archive, "combined_report.json", ToJson(combined, true));

                if (combined.hasStaticAudit && combined.staticAudit != null)
                {
                    WriteTextEntry(archive, "static_audit.md", NetAuditReportExporter.ToMarkdown(combined.staticAudit));
                    WriteTextEntry(archive, "static_audit.json", NetAuditReportExporter.ToJson(combined.staticAudit, true));
                }

                if (combined.hasLiveSimulation && combined.liveSimulation != null)
                {
                    WriteTextEntry(archive, "netsim_summary.json", NetSimExporter.ToJson(combined.liveSimulation, true));
                    WriteTextEntry(archive, "netsim_timeline.csv", NetSimExporter.ToCsv(combined.liveSimulation));
                    WriteTextEntry(archive, "netsim_report.md", NetSimExporter.ToMarkdown(combined.liveSimulation));
                }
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
