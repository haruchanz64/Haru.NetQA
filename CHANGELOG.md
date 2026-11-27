# Changelog

All notable changes to `NetQAToolkit` are documented in this file.

## [1.0.0] - 2026-11-27

### Added
- Unified `NetQAToolkit` (`com.haruchanz64.netqa-toolkit`) merging static multiplayer auditing and live localhost network simulation into one Unity 6 package.
- Split ultra-lightweight `NetQAToolkit.Attributes` runtime assembly (`NetAuditRole`, `[NetAuditTracked]`, `[NetAuditIgnore]`) from `NetQAToolkit.Runtime` (`NetQAToolkit.Simulation.*`) so production game code can annotate networked types without pulling proxy/simulator code.
- Optional `NetQAToolkit.InputSystem` bridge activated automatically via `versionDefines` when `com.unity.inputsystem >= 1.0.0` is present.
- Full 9-rule static multiplayer auditor (`NA001`-`NA009`), `INetAuditRule` TypeCache discovery, `NetAuditBuildGuard`, `NetAuditHierarchyOverlay`, and standalone Markdown/JSON exporters.
- Full localhost UDP/TCP impairment proxy (`UdpImpairmentProxy`, `TcpImpairmentProxy`), `ImpairmentPipeline`, `GilbertElliottLossModel`, `TokenBucketShaper`, `ChaosTimeline`, `NetTelemetryCollector`, `NetSimSession`, `NetSimHudOverlay`, `NetSimContextSnapshot`, and `NetSimExporter`.
- Combined QA report exporter (`NetQACombinedExporter`) bundling static audit readiness findings with live simulation telemetry and chaos timeline state into unified Markdown, JSON, and portable `.zip` reports.
- Unified 6-tab Unity 6 UI Toolkit Workbench (`NetQAWorkbenchWindow`) featuring custom `Painter2D` live bandwidth and latency/loss sparklines (`NetTelemetryGraphElement`).
- Included `AuditDemo` and `UdpEchoDemo` samples and comprehensive EditMode NUnit test suites.
