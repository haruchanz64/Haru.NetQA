using System;
using System.IO;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Export;
using NetQAToolkit.Simulation.Proxy;
using NetQAToolkit.Simulation.Telemetry;
using UnityEngine;

namespace NetQAToolkit.Simulation.Components
{
    /// <summary>
    /// Transport protocol used by the localhost impairment proxy.
    /// </summary>
    public enum ProxyProtocol
    {
        /// <summary>Datagram-oriented UDP relay supporting full loss, reordering, duplication, jitter, and throttling.</summary>
        Udp = 0,
        /// <summary>Stream-oriented TCP relay supporting latency, jitter, token-bucket pacing, and blackout stalls.</summary>
        Tcp = 1
    }

    /// <summary>
    /// Runtime manager for running a local NetQAToolkit impairment proxy, chaos timeline,
    /// and live telemetry collector inside Unity Play Mode or standalone QA builds.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetSimSession : MonoBehaviour
    {
        private static NetSimSession _active;

        /// <summary>Gets the first initialized <see cref="NetSimSession"/> instance in the scene, or <c>null</c> if none exists.</summary>
        public static NetSimSession Active => _active;

        /// <summary>Transport protocol (UDP or TCP) instantiated when <see cref="StartProxy"/> is called.</summary>
        [Header("Proxy Configuration")]
        public ProxyProtocol protocol = ProxyProtocol.Udp;
        /// <summary>Whether the proxy starts automatically inside <c>OnEnable</c>.</summary>
        public bool autoStartOnEnable = true;
        /// <summary>Localhost port that local game clients connect to (0 binds an OS-assigned ephemeral port).</summary>
        public int listenPort = 7778;
        /// <summary>Target game server hostname or IPv4 address forwarded to by the proxy.</summary>
        public string targetHost = "127.0.0.1";
        /// <summary>Target game server port forwarded to by the proxy.</summary>
        public int targetPort = 7777;

        /// <summary>Optional ScriptableObject profile copied into <see cref="settings"/> on <c>Awake</c>.</summary>
        [Header("Impairment Settings")]
        public NetworkImpairmentProfile profileAsset;
        /// <summary>Live impairment parameters pushed to the active proxy.</summary>
        public NetworkImpairmentSettings settings = NetworkImpairmentSettings.GoodWifi;

        /// <summary>Interval in seconds between telemetry window commits (minimum 0.1 s).</summary>
        [Header("Telemetry & Budget")]
        [Min(0.1f)] public float sampleIntervalSeconds = 0.5f;
        /// <summary>Per-direction bandwidth alert threshold in KB/s; 0 disables budget alerts.</summary>
        [Min(0f)] public float bandwidthBudgetKBps = 64f;
        /// <summary>When <c>true</c>, logs a Unity warning whenever a telemetry window exceeds <see cref="bandwidthBudgetKBps"/>.</summary>
        public bool logBudgetWarnings = false;

        /// <summary>When <c>true</c>, starts <see cref="chaosTimeline"/> automatically in <c>OnEnable</c> (populating the default demo timeline if empty).</summary>
        [Header("Chaos Timeline")]
        public bool runChaosTimelineOnStart = false;
        /// <summary>Scripted phase timeline ticked during <c>Update</c> using unscaled time.</summary>
        public ChaosTimeline chaosTimeline = new ChaosTimeline();

        private UdpImpairmentProxy _udpProxy;
        private TcpImpairmentProxy _tcpProxy;
        private NetTelemetryCollector _telemetry;
        private float _sampleTimer;
        private float _pulseBlackoutRemaining;
        private bool _prePulseBlackoutState;

        /// <summary>Gets the lazily created <see cref="NetTelemetryCollector"/> (300-sample history) bound to this session.</summary>
        public NetTelemetryCollector Telemetry
        {
            get
            {
                if (_telemetry == null)
                {
                    _telemetry = new NetTelemetryCollector(300)
                    {
                        BandwidthBudgetKBps = bandwidthBudgetKBps
                    };
                }
                return _telemetry;
            }
        }

        /// <summary>Gets whether either the UDP or TCP proxy is currently listening and forwarding traffic.</summary>
        public bool IsProxyRunning =>
            (_udpProxy != null && _udpProxy.IsRunning) ||
            (_tcpProxy != null && _tcpProxy.IsRunning);

        /// <summary>Gets the OS-bound localhost listen port of the running proxy, or 0 when stopped.</summary>
        public int ActiveListenPort =>
            _udpProxy != null && _udpProxy.IsRunning ? _udpProxy.BoundListenPort :
            _tcpProxy != null && _tcpProxy.IsRunning ? _tcpProxy.BoundListenPort : 0;

        /// <summary>Gets the number of distinct local UDP client routes active on the proxy (0 when using TCP or stopped).</summary>
        public int ActiveClientCount => _udpProxy != null ? _udpProxy.ActiveClientCount : 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _active = null;
        }

        private void Awake()
        {
            if (_active == null)
            {
                _active = this;
            }

            if (profileAsset != null)
            {
                settings = profileAsset.settings;
            }

            settings.Clamp();
            Telemetry.BandwidthBudgetKBps = bandwidthBudgetKBps;
            Telemetry.OnBandwidthBudgetExceeded += HandleBudgetExceeded;
        }

        private void OnEnable()
        {
            if (autoStartOnEnable)
            {
                StartProxy();
            }

            if (runChaosTimelineOnStart)
            {
                if (chaosTimeline == null || chaosTimeline.phases.Count == 0)
                {
                    chaosTimeline = ChaosTimeline.CreateDefaultDemoTimeline();
                }

                chaosTimeline.Start();
                if (chaosTimeline.CurrentPhase != null)
                {
                    ApplySettings(chaosTimeline.CurrentPhase.settings);
                }
            }
        }

        private void OnDisable()
        {
            StopProxy();
        }

        private void OnDestroy()
        {
            StopProxy();
            if (_telemetry != null)
            {
                _telemetry.OnBandwidthBudgetExceeded -= HandleBudgetExceeded;
            }

            if (_active == this)
            {
                _active = null;
            }
        }

        private void OnApplicationQuit()
        {
            StopProxy();
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            if (_pulseBlackoutRemaining > 0f)
            {
                _pulseBlackoutRemaining -= dt;
                if (_pulseBlackoutRemaining <= 0f)
                {
                    settings.blackoutActive = _prePulseBlackoutState;
                    PushSettingsToProxy();
                }
            }

            if (chaosTimeline != null && chaosTimeline.IsRunning)
            {
                if (chaosTimeline.Tick(dt, out NetworkImpairmentSettings phaseSettings))
                {
                    ApplySettings(phaseSettings);
                }
            }

            _sampleTimer += dt;
            float interval = Mathf.Max(0.1f, sampleIntervalSeconds);
            if (_sampleTimer >= interval)
            {
                Telemetry.BandwidthBudgetKBps = bandwidthBudgetKBps;
                Telemetry.CommitWindow(_sampleTimer);
                _sampleTimer = 0f;
            }
        }

        /// <summary>
        /// Stops any running proxy and starts a new UDP or TCP impairment proxy bound to
        /// <see cref="listenPort"/> forwarding to <see cref="targetHost"/>:<see cref="targetPort"/>.
        /// </summary>
        public void StartProxy()
        {
            StopProxy();
            Telemetry.BandwidthBudgetKBps = bandwidthBudgetKBps;

            if (protocol == ProxyProtocol.Udp)
            {
                _udpProxy = new UdpImpairmentProxy(Telemetry);
                _udpProxy.OnError += msg => Debug.LogWarning($"[NetQAToolkit] {msg}");
                _udpProxy.UpdateSettings(settings);
                _udpProxy.Start(listenPort, targetHost, targetPort);
            }
            else
            {
                _tcpProxy = new TcpImpairmentProxy(Telemetry);
                _tcpProxy.OnError += msg => Debug.LogWarning($"[NetQAToolkit] {msg}");
                _tcpProxy.UpdateSettings(settings);
                _tcpProxy.Start(listenPort, targetHost, targetPort);
            }
        }

        /// <summary>
        /// Stops and disposes any active UDP or TCP proxy instances, closing all relayed sockets.
        /// </summary>
        public void StopProxy()
        {
            if (_udpProxy != null)
            {
                _udpProxy.Dispose();
                _udpProxy = null;
            }

            if (_tcpProxy != null)
            {
                _tcpProxy.Dispose();
                _tcpProxy = null;
            }
        }

        /// <summary>
        /// Clamps <paramref name="newSettings"/>, stores them on this session, and applies them live to the running proxy.
        /// </summary>
        public void ApplySettings(NetworkImpairmentSettings newSettings)
        {
            newSettings.Clamp();
            settings = newSettings;
            PushSettingsToProxy();
        }

        /// <summary>
        /// Clamps the current <see cref="settings"/> struct and pushes it to the active proxy without restarting sockets.
        /// </summary>
        public void PushSettingsToProxy()
        {
            settings.Clamp();
            _udpProxy?.UpdateSettings(settings);
            _tcpProxy?.UpdateSettings(settings);
        }

        /// <summary>
        /// Temporarily activates <see cref="NetworkImpairmentSettings.blackoutActive"/> for
        /// <paramref name="durationSeconds"/> (minimum 0.25 s) and restores the previous blackout state afterwards.
        /// </summary>
        public void TriggerBlackoutPulse(float durationSeconds = 3f)
        {
            if (_pulseBlackoutRemaining <= 0f)
            {
                _prePulseBlackoutState = settings.blackoutActive;
            }

            _pulseBlackoutRemaining = Mathf.Max(0.25f, durationSeconds);
            settings.enabled = true;
            settings.blackoutActive = true;
            PushSettingsToProxy();
        }

        /// <summary>
        /// Builds a point-in-time <see cref="NetSimSessionSummary"/> containing lifetime totals,
        /// channel breakdowns, active settings, and rolling telemetry history.
        /// </summary>
        public NetSimSessionSummary BuildSummary()
        {
            return Telemetry.BuildSummary(
                protocol.ToString().ToUpperInvariant(),
                ActiveListenPort > 0 ? ActiveListenPort : listenPort,
                $"{targetHost}:{targetPort}",
                settings);
        }

        /// <summary>
        /// Writes a timestamped <c>.zip</c> QA repro bundle into <c>Application.persistentDataPath/NetQAReports</c>.
        /// </summary>
        public string ExportZipToPersistentData()
        {
            string fileName = $"netqa_sim_report_{DateTime.UtcNow:yyyyMMdd_HHmmss}.zip";
            string path = Path.Combine(Application.persistentDataPath, "NetQAReports", fileName);
            return NetSimExporter.WriteZipBundle(BuildSummary(), path);
        }

        private void HandleBudgetExceeded(TelemetrySample sample)
        {
            if (logBudgetWarnings)
            {
                Debug.LogWarning(
                    $"[NetQAToolkit] Bandwidth budget exceeded ({bandwidthBudgetKBps:F1} KB/s): " +
                    $"Out={sample.outboundKBps:F2} KB/s, In={sample.inboundKBps:F2} KB/s");
            }
        }
    }
}
