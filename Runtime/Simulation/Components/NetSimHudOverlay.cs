using System;
using System.Collections.Generic;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Telemetry;
using UnityEngine;

namespace NetQAToolkit.Simulation.Components
{
    /// <summary>
    /// Zero-setup IMGUI runtime HUD overlay for QA playtesters and developers.
    /// Toggle with F8 (default) to switch network presets, trigger blackout pulses,
    /// view live bandwidth sparklines, and export repro bundles.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetSimHudOverlay : MonoBehaviour
    {
        /// <summary>
        /// Optional hook set by NetQAToolkit.InputSystem when the New Input System is installed.
        /// </summary>
        public static Func<bool> TogglePressedHook;

        /// <summary>Target <see cref="NetSimSession"/> controlled by this HUD; auto-resolved from this GameObject or <see cref="NetSimSession.Active"/>.</summary>
        [Header("Overlay Settings")]
        public NetSimSession session;
        /// <summary>Whether the HUD window starts visible when Play Mode begins.</summary>
        public bool visibleOnStart = true;
        /// <summary>Screen-space rectangle defining the draggable IMGUI window position and size.</summary>
        public Rect windowRect = new Rect(16f, 16f, 340f, 360f);

        private bool _visible;
        private readonly List<TelemetrySample> _historyBuffer = new List<TelemetrySample>(120);
        private string _statusMessage;
        private GUIStyle _boxStyle;
        private Texture2D _whiteTex;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            TogglePressedHook = null;
        }

        private void Awake()
        {
            _visible = visibleOnStart;
            if (session == null)
            {
                session = GetComponent<NetSimSession>();
            }
        }

        private void OnDestroy()
        {
            if (_whiteTex != null)
            {
                Destroy(_whiteTex);
                _whiteTex = null;
            }
        }

        private void Update()
        {
            if (WasToggleKeyPressed())
            {
                _visible = !_visible;
            }
        }

        private bool WasToggleKeyPressed()
        {
            if (TogglePressedHook != null)
            {
                return TogglePressedHook();
            }

#if !NETQA_INPUT_SYSTEM || ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.F8);
#else
            return false;
#endif
        }

        private void OnGUI()
        {
            if (!_visible) return;
            if (session == null) session = NetSimSession.Active;
            if (session == null) return;

            EnsureResources();
            windowRect = GUILayout.Window(64019, windowRect, DrawWindow, "NetQA Sim HUD (F8)");
        }

        private void DrawWindow(int id)
        {
            var s = session.settings;

            GUILayout.BeginHorizontal();
            GUI.color = session.IsProxyRunning ? new Color(0.45f, 1f, 0.55f) : new Color(1f, 0.55f, 0.45f);
            GUILayout.Label(session.IsProxyRunning
                ? $"LIVE 127.0.0.1:{session.ActiveListenPort} -> {session.targetHost}:{session.targetPort}"
                : "PROXY STOPPED");
            GUI.color = Color.white;
            if (GUILayout.Button(session.IsProxyRunning ? "Stop" : "Start", GUILayout.Width(54f)))
            {
                if (session.IsProxyRunning) session.StopProxy();
                else session.StartProxy();
            }
            GUILayout.EndHorizontal();

            if (session.Telemetry.TryGetLatestSample(out TelemetrySample latest))
            {
                GUILayout.BeginVertical(_boxStyle);
                GUILayout.Label($"Preset: {(string.IsNullOrEmpty(s.presetName) ? "Custom" : s.presetName)} | Clients: {session.ActiveClientCount}");
                GUILayout.Label($"Out: {latest.outboundKBps:F2} KB/s ({latest.outboundPacketsPerSec:F0} pps) | In: {latest.inboundKBps:F2} KB/s");
                GUILayout.Label($"Delay: {latest.avgAppliedLatencyMs:F1} ms | Drop: {latest.droppedPackets} | MTU Warn: {latest.mtuWarnings}");
                GUILayout.EndVertical();
            }

            DrawSparkline();

            GUILayout.Label("Quick Presets:");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("LAN")) session.ApplySettings(NetworkImpairmentSettings.IdealLan);
            if (GUILayout.Button("Wi-Fi")) session.ApplySettings(NetworkImpairmentSettings.GoodWifi);
            if (GUILayout.Button("Cafe")) session.ApplySettings(NetworkImpairmentSettings.CafeWifi);
            if (GUILayout.Button("4G")) session.ApplySettings(NetworkImpairmentSettings.Mobile4G);
            if (GUILayout.Button("3G")) session.ApplySettings(NetworkImpairmentSettings.Mobile3G);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Latency: {s.oneWayLatencyMs:F0}ms", GUILayout.Width(115f));
            float newLat = GUILayout.HorizontalSlider(s.oneWayLatencyMs, 0f, 500f);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Loss: {s.packetLossPercent:F1}%", GUILayout.Width(115f));
            float newLoss = GUILayout.HorizontalSlider(s.packetLossPercent, 0f, 50f);
            GUILayout.EndHorizontal();

            if (!Mathf.Approximately(newLat, s.oneWayLatencyMs) || !Mathf.Approximately(newLoss, s.packetLossPercent))
            {
                s.oneWayLatencyMs = newLat;
                s.packetLossPercent = newLoss;
                s.useBurstLoss = false;
                s.presetName = "Custom";
                session.ApplySettings(s);
            }

            GUILayout.BeginHorizontal();
            GUI.backgroundColor = s.blackoutActive ? new Color(1f, 0.35f, 0.35f) : Color.white;
            if (GUILayout.Button(s.blackoutActive ? "BLACKOUT ON" : "Blackout"))
            {
                s.blackoutActive = !s.blackoutActive;
                session.ApplySettings(s);
            }
            GUI.backgroundColor = Color.white;

            if (GUILayout.Button("3s Spike"))
            {
                session.TriggerBlackoutPulse(3f);
            }

            if (GUILayout.Button("Export .zip"))
            {
                try
                {
                    string path = session.ExportZipToPersistentData();
                    _statusMessage = $"Saved: {System.IO.Path.GetFileName(path)}";
                }
                catch (Exception ex)
                {
                    _statusMessage = $"Export failed: {ex.Message}";
                }
            }
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_statusMessage))
            {
                GUILayout.Label(_statusMessage);
            }

            GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
        }

        private void DrawSparkline()
        {
            Rect rect = GUILayoutUtility.GetRect(300f, 46f, GUILayout.ExpandWidth(true));
            GUI.color = new Color(0.12f, 0.14f, 0.18f, 0.9f);
            GUI.DrawTexture(rect, _whiteTex);
            GUI.color = Color.white;

            session.Telemetry.CopyHistory(_historyBuffer);
            if (_historyBuffer.Count == 0) return;

            int count = Mathf.Min(60, _historyBuffer.Count);
            int start = _historyBuffer.Count - count;
            float maxVal = Mathf.Max(session.bandwidthBudgetKBps, 10f);
            for (int i = start; i < _historyBuffer.Count; i++)
            {
                float combined = _historyBuffer[i].outboundKBps + _historyBuffer[i].inboundKBps;
                if (combined > maxVal) maxVal = combined;
            }

            float barWidth = rect.width / count;
            for (int i = 0; i < count; i++)
            {
                var sample = _historyBuffer[start + i];
                float combined = sample.outboundKBps + sample.inboundKBps;
                float norm = Mathf.Clamp01(combined / maxVal);
                float h = norm * (rect.height - 4f);
                var barRect = new Rect(rect.x + i * barWidth, rect.yMax - h - 2f, Mathf.Max(1f, barWidth - 1f), h);
                GUI.color = sample.budgetExceeded
                    ? new Color(1f, 0.35f, 0.3f)
                    : (sample.droppedPackets > 0 ? new Color(1f, 0.78f, 0.25f) : new Color(0.3f, 0.8f, 1f));
                GUI.DrawTexture(barRect, _whiteTex);
            }

            GUI.color = Color.white;
        }

        private void EnsureResources()
        {
            if (_whiteTex == null)
            {
                _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _whiteTex.SetPixel(0, 0, Color.white);
                _whiteTex.Apply();
            }

            if (_boxStyle == null)
            {
                _boxStyle = new GUIStyle(GUI.skin.box)
                {
                    padding = new RectOffset(6, 6, 4, 4)
                };
            }
        }
    }
}
