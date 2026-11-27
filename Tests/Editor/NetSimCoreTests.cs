using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Export;
using NetQAToolkit.Simulation.Telemetry;
using NUnit.Framework;

namespace NetQAToolkit.Tests
{
    public sealed class NetSimCoreTests
    {
        [Test]
        public void RingBuffer_WrapsAndPreservesChronologicalOrder()
        {
            var rb = new NetSimRingBuffer<int>(3);
            rb.Push(10);
            rb.Push(20);
            rb.Push(30);
            rb.Push(40);

            Assert.AreEqual(3, rb.Count);
            Assert.IsTrue(rb.TryGetLatest(out int latest));
            Assert.AreEqual(40, latest);
            CollectionAssert.AreEqual(new[] { 20, 30, 40 }, rb.ToArray());
        }

        [Test]
        public void GilbertElliott_EmpiricalLossMatchesSteadyStateFormula()
        {
            float p = 0.05f;
            float r = 0.25f;
            float lg = 0.01f;
            float lb = 0.40f;

            float expected = GilbertElliottLossModel.ComputeSteadyStateLossRate(p, r, lg, lb);
            var model = new GilbertElliottLossModel();
            var rng = new Random(42);

            int total = 40000;
            int dropped = 0;
            for (int i = 0; i < total; i++)
            {
                if (model.ShouldDrop(rng, p, r, lg, lb))
                {
                    dropped++;
                }
            }

            float empirical = dropped / (float)total;
            Assert.That(empirical, Is.InRange(expected - 0.02f, expected + 0.02f));
        }

        [Test]
        public void TokenBucketShaper_DropPolicyDropsWhenBucketExhausted()
        {
            var shaper = new TokenBucketShaper();
            int dropped = 0;

            for (int i = 0; i < 20; i++)
            {
                shaper.Evaluate(1000, 0d, 10f, BandwidthOverflowPolicy.Drop, out bool shouldDrop);
                if (shouldDrop) dropped++;
            }

            Assert.Greater(dropped, 0);

            shaper.Evaluate(500, 1.0d, 10f, BandwidthOverflowPolicy.Drop, out bool droppedAfterRefill);
            Assert.IsFalse(droppedAfterRefill);
        }

        [Test]
        public void ImpairmentPipeline_BlackoutDropsAllPacketsAndFlagsMtu()
        {
            var pipeline = new ImpairmentPipeline(seed: 123);
            var settings = NetworkImpairmentSettings.TotalBlackout;
            settings.mtuWarningBytes = 1000;

            var decision = pipeline.Evaluate(1400, PacketDirection.Outbound, 0d, in settings);
            Assert.IsTrue(decision.Dropped);
            Assert.IsTrue(decision.ExceedsMtu);
        }

        [Test]
        public void ImpairmentPipeline_AppliesInboundLatencyMultiplierAndDuplication()
        {
            var pipeline = new ImpairmentPipeline(seed: 7);
            var settings = NetworkImpairmentSettings.IdealLan;
            settings.oneWayLatencyMs = 50f;
            settings.jitterMs = 0f;
            settings.inboundLatencyMultiplier = 2f;
            settings.duplicatePercent = 100f;
            settings.reorderPercent = 0f;

            var outDecision = pipeline.Evaluate(100, PacketDirection.Outbound, 0d, in settings);
            var inDecision = pipeline.Evaluate(100, PacketDirection.Inbound, 0d, in settings);

            Assert.IsFalse(outDecision.Dropped);
            Assert.IsTrue(outDecision.Duplicated);
            Assert.AreEqual(50d, outDecision.DelayMs, 0.01d);
            Assert.AreEqual(100d, inDecision.DelayMs, 0.01d);
            Assert.Greater(inDecision.DuplicateDelayMs, inDecision.DelayMs);
        }

        [Test]
        public void ChaosTimeline_AdvancesAndLoopsThroughPhases()
        {
            var timeline = new ChaosTimeline
            {
                loop = true,
                phases = new List<ChaosPhase>
                {
                    new ChaosPhase { phaseName = "A", durationSeconds = 2f, settings = NetworkImpairmentSettings.IdealLan },
                    new ChaosPhase { phaseName = "B", durationSeconds = 3f, settings = NetworkImpairmentSettings.TotalBlackout }
                }
            };

            timeline.Start();
            Assert.AreEqual(0, timeline.CurrentPhaseIndex);

            bool changed1 = timeline.Tick(2.1f, out var s1);
            Assert.IsTrue(changed1);
            Assert.AreEqual(1, timeline.CurrentPhaseIndex);
            Assert.IsTrue(s1.blackoutActive);

            bool changed2 = timeline.Tick(3.0f, out var s2);
            Assert.IsTrue(changed2);
            Assert.AreEqual(0, timeline.CurrentPhaseIndex);
            Assert.IsFalse(s2.blackoutActive);
        }

        [Test]
        public void TelemetryAndExporter_RecordsBudgetViolationPopulatesContextAndProducesValidZip()
        {
            var collector = new NetTelemetryCollector(32) { BandwidthBudgetKBps = 10f };
            bool budgetFired = false;
            collector.OnBandwidthBudgetExceeded += _ => budgetFired = true;

            var decision = new PacketDecision(false, false, false, true, false, 25d, 0d);
            collector.RecordPacket(PacketDirection.Outbound, 20480, in decision, "PlayerSync");
            var sample = collector.CommitWindow(1.0d);

            Assert.IsTrue(budgetFired);
            Assert.IsTrue(sample.budgetExceeded);
            Assert.AreEqual(20f, sample.outboundKBps, 0.01f);
            Assert.AreEqual(1, sample.mtuWarnings);

            // Verify IDictionary<string, string> QA snapshot helper
            var ctxMap = new Dictionary<string, string>();
            NetSimContextSnapshot.Populate(ctxMap, collector, NetworkImpairmentSettings.GoodWifi, true, 7778, "127.0.0.1:7777");
            Assert.AreEqual("True", ctxMap["ProxyRunning"]);
            Assert.AreEqual("True", ctxMap["BudgetExceeded"]);
            Assert.AreEqual("20.00", ctxMap["OutboundKBps"]);

            var summary = collector.BuildSummary("UDP", 7778, "127.0.0.1:7777", NetworkImpairmentSettings.GoodWifi);
            string md = NetSimExporter.ToMarkdown(summary);
            string csv = NetSimExporter.ToCsv(summary);
            Assert.That(md, Does.Contain("PlayerSync"));
            Assert.That(csv, Does.Contain("outbound_kbps"));

            string tempZip = Path.Combine(Path.GetTempPath(), $"netqa_sim_test_{Guid.NewGuid():N}.zip");
            try
            {
                NetSimExporter.WriteZipBundle(summary, tempZip);
                Assert.IsTrue(File.Exists(tempZip));
                using (var archive = ZipFile.OpenRead(tempZip))
                {
                    Assert.IsNotNull(archive.GetEntry("summary.json"));
                    Assert.IsNotNull(archive.GetEntry("timeline.csv"));
                    Assert.IsNotNull(archive.GetEntry("report.md"));
                }
            }
            finally
            {
                if (File.Exists(tempZip)) File.Delete(tempZip);
            }
        }
    }
}
