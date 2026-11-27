# NetQAToolkit

Unified Unity 6 multiplayer QA workbench combining **Static Scene & Prefab Multiplayer Auditing** (NGO, Mirror, FishNet, and custom `[NetAuditTracked]` setups) with a **Localhost UDP/TCP Network Condition Simulator**, **Live `Painter2D` Bandwidth & Latency Inspector**, **Chaos Timeline Runner**, and **Combined NetQA Report Exporter**.

## Features

- **Ultra-lightweight Attributes Assembly (`NetQAToolkit.Attributes`):** Production game scripts only reference `NetQAToolkit.Attributes` for `[NetAuditTracked]`, `[NetAuditIgnore]`, and `NetAuditRole` without pulling the proxy/simulator runtime into release builds.
- **9 Built-In Static Audit Rules (`NA001`–`NA009`):** Detects orphaned `NetworkBehaviour`s, nested `NetworkObject`/`NetworkIdentity` components, unregistered spawnable prefabs, duplicate/missing `NetworkManager`s, scale-syncing `NetworkTransform`s (with Quick Fix), uninitialized or excessive `NetworkVariable`/`SyncVar` fields, insecure or non-serializable RPC signatures, mutable MPPM static state, and broken `UnityEvent` listeners (with Quick Fix).
- **Hierarchy Badges & Pre-Build Guard:** `NetAuditHierarchyOverlay` renders `NET` / `INFO` / `WARN` / `ERR` pills in the Unity Hierarchy, and `NetAuditBuildGuard` optionally runs a full-project audit during `IPreprocessBuildWithReport`.
- **Zero-Dependency Localhost UDP & TCP Impairment Proxy (`NetQAToolkit.Runtime`):** Injects one-way latency, uniform/normal/spiky jitter, uniform or two-state Gilbert-Elliott burst packet loss, packet reordering, duplication, token-bucket bandwidth throttling, MTU warnings, and instant or timed blackout pulses.
- **Unified 6-Tab Unity 6 UI Toolkit Workbench (`NetQAWorkbenchWindow`):** Open via **Tools > HaruChanZ64 > Networking > NetQAToolkit > NetQA Workbench** for Static Audit, Audit Rules, Net Simulator, Live Inspector (pure UI Toolkit `Painter2D` vector sparklines), Chaos Timeline, and QA Export.
- **Combined NetQA Report Exporter (`NetQACombinedExporter`):** Bundles the latest Static Audit Report (health score, issues by severity/framework) with the latest Live Simulation telemetry snapshot and Chaos Timeline state into unified Markdown, JSON, or portable `.zip` bundles alongside standalone exports.
- **Optional New Input System Bridge (`NetQAToolkit.InputSystem`):** Automatically wires `F8` to `NetSimHudOverlay` via `versionDefines` when `com.unity.inputsystem >= 1.0.0` is installed, with zero hard dependencies.

## Assemblies

| Assembly | Root Namespace | Purpose |
| :--- | :--- | :--- |
| `NetQAToolkit.Attributes` | `NetQAToolkit.Attributes` | Zero-dependency runtime attributes (`NetAuditRole`, `[NetAuditTracked]`, `[NetAuditIgnore]`). |
| `NetQAToolkit.Runtime` | `NetQAToolkit.Simulation` | UDP/TCP proxy, impairment pipeline, Gilbert-Elliott model, token bucket, chaos timeline, telemetry, `NetSimSession`, `NetSimHudOverlay`, exporters. |
| `NetQAToolkit.InputSystem` | `NetQAToolkit.InputSystemBridge` | Optional New Input System `F8` toggle hook (`defineConstraints: ["NETQA_INPUT_SYSTEM"]`). |
| `NetQAToolkit.Editor` | `NetQAToolkit.Editor` | Static audit engine & rules (`NA001`–`NA009`), hierarchy overlay, pre-build guard, profile inspector, combined exporter, and 6-tab UI Toolkit Workbench. |
| `NetQAToolkit.Editor.Tests` | `NetQAToolkit.Tests` | EditMode NUnit test suites for static audit rules, impairment core, live UDP proxy, and combined QA exporter. |

## Menu Items

- **Tools > HaruChanZ64 > Networking > NetQAToolkit > NetQA Workbench**
- **Tools > HaruChanZ64 > Networking > NetQAToolkit > Toggle Hierarchy Badges**
- **Assets > Create > NetQAToolkit > Network Impairment Profile**

## Included Samples

- `Samples~/AuditDemo`: Zero-dependency mock components (`DemoNetworkIdentity`, `DemoNetworkTransform`, `DemoPlayerNetworkBehaviour`) demonstrating `NA001`, `NA005`, `NA007`, `NA008`, and `NA009`.
- `Samples~/UdpEchoDemo`: Self-contained local UDP echo client/server (`UdpEchoDemoController`) for testing latency, jitter, burst loss, and throttling without external netcode SDKs.

## License

[MIT](LICENSE.md)
