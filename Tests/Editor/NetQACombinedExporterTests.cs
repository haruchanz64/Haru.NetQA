using System;
using System.IO;
using System.IO.Compression;
using NetQAToolkit.Editor.Audit.Core;
using NetQAToolkit.Editor.Export;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Telemetry;
using NUnit.Framework;

namespace NetQAToolkit.Tests
{
    public sealed class NetQACombinedExporterTests
    {
        [Test]
        public void CombinedExporter_FormatsMarkdownJsonAndZipWithAuditTelemetryAndChaosState()
        {
            // Build mock static audit report
            var audit = new AuditReport
            {
                generatedUtc = "2026-11-28T00:00:00.0000000Z",
                scopeName = "FullProject",
                scannedGameObjects = 42,
                scannedNetworkObjects = 8,
                scannedNetworkBehaviours = 14,
                scannedPrefabs = 6
            };
            audit.issues.Add(new AuditIssue
            {
                ruleId = "NA001",
                title = "Orphaned NetworkBehaviour",
                message = "PlayerCombat has no NetworkObject.",
                severity = AuditSeverity.Error,
                category = AuditCategory.Hierarchy,
                framework = NetcodeFramework.NGO,
                objectPath = "World/OrphanPlayer"
            });
            audit.issues.Add(new AuditIssue
            {
                ruleId = "NA005",
                title = "Bandwidth-Heavy NetworkTransform",
                message = "SyncScaleX enabled.",
                severity = AuditSeverity.Warning,
                category = AuditCategory.Bandwidth,
                framework = NetcodeFramework.Custom,
                objectPath = "World/Boss"
            });
            audit.ComputeTotals();

            // Build live simulation summary
            var collector = new NetTelemetryCollector(32) { BandwidthBudgetKBps = 32f };
            var decision = new PacketDecision(false, false, false, true, true, 55d, 0d);
            collector.RecordPacket(PacketDirection.Outbound, 1500, in decision, "MovementRPC");
            var dropDecision = new PacketDecision(true, false, false, false, true, 0d, 0d);
            collector.RecordPacket(PacketDirection.Inbound, 512, in dropDecision, "StateSnapshot");
            collector.CommitWindow(1.0d);

            var simSummary = collector.BuildSummary("UDP", 7778, "127.0.0.1:7777", NetworkImpairmentSettings.Mobile3G);

            // Build active chaos timeline
            var chaos = ChaosTimeline.CreateDefaultDemoTimeline();
            chaos.Start();
            chaos.Tick(1.5f, out _);

            var combined = NetQACombinedExporter.BuildCombinedReport(audit, simSummary, chaos);
            Assert.IsTrue(combined.hasStaticAudit);
            Assert.IsTrue(combined.hasLiveSimulation);
            Assert.AreEqual(2, combined.issuesByFramework.Count);
            Assert.IsTrue(combined.chaosTimeline.isRunning);
            Assert.AreEqual("Baseline Wi-Fi", combined.chaosTimeline.currentPhaseName);

            // Verify Markdown contains both Static Audit and Live Simulation + Chaos sections
            string md = NetQACombinedExporter.ToMarkdown(combined);
            Assert.That(md, Does.Contain("NetQAToolkit Combined Multiplayer QA Report"));
            Assert.That(md, Does.Contain("## 1. Static Multiplayer Audit"));
            Assert.That(md, Does.Contain($"**{audit.readinessScore} / 100**"));
            Assert.That(md, Does.Contain("NA001"));
            Assert.That(md, Does.Contain("NGO: 1"));
            Assert.That(md, Does.Contain("## 2. Live Network Simulation & Telemetry"));
            Assert.That(md, Does.Contain("Mobile 3G / Weak Signal"));
            Assert.That(md, Does.Contain("Baseline Wi-Fi"));
            Assert.That(md, Does.Contain("MovementRPC"));

            // Verify JSON contains both staticAudit, liveSimulation, and chaosTimeline
            string json = NetQACombinedExporter.ToJson(combined, prettyPrint: true);
            Assert.That(json, Does.Contain("\"hasStaticAudit\": true"));
            Assert.That(json, Does.Contain("\"hasLiveSimulation\": true"));
            Assert.That(json, Does.Contain("\"readinessScore\": 80"));
            Assert.That(json, Does.Contain("\"MovementRPC\""));
            Assert.That(json, Does.Contain("\"Baseline Wi-Fi\""));

            // Verify combined ZIP bundle includes combined + standalone files
            string tempZip = Path.Combine(Path.GetTempPath(), $"netqa_combined_{Guid.NewGuid():N}.zip");
            try
            {
                NetQACombinedExporter.WriteZipBundle(combined, tempZip);
                Assert.IsTrue(File.Exists(tempZip));
                using (var archive = ZipFile.OpenRead(tempZip))
                {
                    Assert.IsNotNull(archive.GetEntry("combined_report.md"));
                    Assert.IsNotNull(archive.GetEntry("combined_report.json"));
                    Assert.IsNotNull(archive.GetEntry("static_audit.md"));
                    Assert.IsNotNull(archive.GetEntry("static_audit.json"));
                    Assert.IsNotNull(archive.GetEntry("netsim_summary.json"));
                    Assert.IsNotNull(archive.GetEntry("netsim_timeline.csv"));
                    Assert.IsNotNull(archive.GetEntry("netsim_report.md"));
                }
            }
            finally
            {
                if (File.Exists(tempZip)) File.Delete(tempZip);
            }
        }

        [Test]
        public void CombinedExporter_HandlesPartialSnapshotsGracefully()
        {
            var combined = NetQACombinedExporter.BuildCombinedReport(null, null, null);
            Assert.IsFalse(combined.hasStaticAudit);
            Assert.IsFalse(combined.hasLiveSimulation);

            string md = NetQACombinedExporter.ToMarkdown(combined);
            string json = NetQACombinedExporter.ToJson(combined, false);

            Assert.That(md, Does.Contain("No static audit report captured"));
            Assert.That(md, Does.Contain("No live simulation telemetry snapshot captured"));
            Assert.That(json, Does.Contain("\"hasStaticAudit\":false"));
            Assert.That(json, Does.Contain("\"hasLiveSimulation\":false"));
        }
    }
}
