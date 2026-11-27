using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Telemetry;

namespace NetQAToolkit.Simulation.Proxy
{
    /// <summary>
    /// Zero-dependency pure C# localhost TCP relay proxy for testing latency, jitter,
    /// bandwidth caps, and connection blackouts on TCP / WebSocket game transports.
    /// </summary>
    public sealed class TcpImpairmentProxy : IDisposable
    {
        private readonly ImpairmentPipeline _pipeline;
        private readonly NetTelemetryCollector _telemetry;
        private readonly object _settingsSync = new object();
        private readonly object _clientsSync = new object();
        private readonly List<TcpClient> _activeSockets = new List<TcpClient>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private NetworkImpairmentSettings _settings;
        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _isRunning;
        private bool _disposed;

        /// <summary>Gets whether the TCP listener and accept thread are currently active.</summary>
        public bool IsRunning => _isRunning;
        /// <summary>Gets the localhost port currently bound by the listener, or 0 when stopped.</summary>
        public int BoundListenPort { get; private set; }
        /// <summary>Gets the target server hostname or IP address configured by the last <see cref="Start"/> call.</summary>
        public string TargetHost { get; private set; }
        /// <summary>Gets the target server TCP port configured by the last <see cref="Start"/> call.</summary>
        public int TargetPort { get; private set; }
        /// <summary>Gets the telemetry collector receiving per-read traffic and delay metrics.</summary>
        public NetTelemetryCollector Telemetry => _telemetry;

        /// <summary>Raised from background socket threads when an unexpected TCP accept or relay error occurs.</summary>
        public event Action<string> OnError;

        /// <summary>
        /// Initializes a new localhost TCP impairment proxy.
        /// </summary>
        public TcpImpairmentProxy(NetTelemetryCollector telemetry = null, int? randomSeed = null)
        {
            _telemetry = telemetry ?? new NetTelemetryCollector();
            _pipeline = new ImpairmentPipeline(randomSeed);
            _settings = NetworkImpairmentSettings.IdealLan;
        }

        /// <summary>
        /// Clamps and updates the live impairment settings applied to active and future TCP streams.
        /// </summary>
        public void UpdateSettings(NetworkImpairmentSettings settings)
        {
            settings.Clamp();
            lock (_settingsSync)
            {
                _settings = settings;
            }
        }

        /// <summary>
        /// Binds a loopback TCP listener on <paramref name="listenPort"/> (0 picks an OS ephemeral port)
        /// and begins accepting connections to relay to <paramref name="targetHost"/>:<paramref name="targetPort"/>.
        /// </summary>
        public void Start(int listenPort, string targetHost, int targetPort)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TcpImpairmentProxy));
            if (_isRunning) Stop();

            TargetHost = string.IsNullOrWhiteSpace(targetHost) ? "127.0.0.1" : targetHost;
            TargetPort = targetPort;

            _listener = new TcpListener(IPAddress.Loopback, listenPort);
            _listener.Start();
            BoundListenPort = ((IPEndPoint)_listener.LocalEndpoint).Port;

            _pipeline.ResetState();
            _isRunning = true;
            _acceptThread = new Thread(AcceptLoop)
            {
                Name = "NetQA-TcpAccept",
                IsBackground = true
            };
            _acceptThread.Start();
        }

        /// <summary>
        /// Stops the TCP listener, closes all active client and upstream sockets, and joins the accept thread.
        /// </summary>
        public void Stop()
        {
            if (!_isRunning && _listener == null) return;
            _isRunning = false;
            try { _listener?.Stop(); } catch { /* ignore */ }
            _listener = null;

            lock (_clientsSync)
            {
                for (int i = 0; i < _activeSockets.Count; i++)
                {
                    try { _activeSockets[i].Close(); } catch { /* ignore */ }
                    try { _activeSockets[i].Dispose(); } catch { /* ignore */ }
                }
                _activeSockets.Clear();
            }

            try { _acceptThread?.Join(250); } catch { /* ignore */ }
            _acceptThread = null;
            BoundListenPort = 0;
        }

        private void AcceptLoop()
        {
            while (_isRunning)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    client.NoDelay = true;
                    var upstream = new TcpClient { NoDelay = true };
                    upstream.Connect(TargetHost, TargetPort);

                    lock (_clientsSync)
                    {
                        _activeSockets.Add(client);
                        _activeSockets.Add(upstream);
                    }

                    StartPump(client, upstream, PacketDirection.Outbound);
                    StartPump(upstream, client, PacketDirection.Inbound);
                }
                catch (SocketException)
                {
                    if (!_isRunning) break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_isRunning)
                    {
                        OnError?.Invoke($"TCP proxy error: {ex.Message}");
                    }
                }
            }
        }

        private void StartPump(TcpClient source, TcpClient destination, PacketDirection direction)
        {
            var thread = new Thread(() => PumpLoop(source, destination, direction))
            {
                Name = $"NetQA-TcpPump-{direction}",
                IsBackground = true
            };
            thread.Start();
        }

        private void PumpLoop(TcpClient source, TcpClient destination, PacketDirection direction)
        {
            byte[] buffer = new byte[8192];
            try
            {
                NetworkStream srcStream = source.GetStream();
                NetworkStream dstStream = destination.GetStream();

                while (_isRunning)
                {
                    int read = srcStream.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;

                    NetworkImpairmentSettings current;
                    lock (_settingsSync)
                    {
                        current = _settings;
                    }

                    // TCP is stream-oriented: simulate latency, jitter, throttling, and blackout stall
                    // without silently dropping mid-stream bytes.
                    var streamSettings = current;
                    streamSettings.packetLossPercent = 0f;
                    streamSettings.useBurstLoss = false;
                    streamSettings.duplicatePercent = 0f;
                    streamSettings.reorderPercent = 0f;

                    while (_isRunning && streamSettings.enabled && streamSettings.blackoutActive)
                    {
                        Thread.Sleep(25);
                        lock (_settingsSync)
                        {
                            streamSettings.enabled = _settings.enabled;
                            streamSettings.blackoutActive = _settings.blackoutActive;
                        }
                    }

                    if (!_isRunning) break;

                    PacketDecision decision = _pipeline.Evaluate(
                        read,
                        direction,
                        _clock.Elapsed.TotalSeconds,
                        in streamSettings);

                    _telemetry.RecordPacket(direction, read, in decision, "TCP");

                    if (decision.DelayMs >= 1d)
                    {
                        Thread.Sleep((int)Math.Min(10000d, Math.Round(decision.DelayMs)));
                    }

                    dstStream.Write(buffer, 0, read);
                }
            }
            catch
            {
                // Socket closed cleanly on stop or peer disconnect
            }
            finally
            {
                try { source.Close(); } catch { /* ignore */ }
                try { destination.Close(); } catch { /* ignore */ }
            }
        }

        /// <summary>
        /// Stops the TCP proxy and marks this instance as disposed.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
