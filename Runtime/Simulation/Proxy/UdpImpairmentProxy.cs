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
    /// Zero-dependency pure C# localhost UDP proxy that transparently sits between one or more
    /// local multiplayer clients and a target UDP server, injecting realistic latency, jitter,
    /// Gilbert-Elliott burst packet loss, reordering, duplication, and token-bucket bandwidth caps.
    /// </summary>
    public sealed class UdpImpairmentProxy : IDisposable
    {
        private sealed class ClientRoute
        {
            public readonly IPEndPoint ClientEndPoint;
            public readonly UdpClient UpstreamSocket;
            public long LastActivityTicks;

            public ClientRoute(IPEndPoint clientEndPoint, UdpClient upstreamSocket, long nowTicks)
            {
                ClientEndPoint = clientEndPoint;
                UpstreamSocket = upstreamSocket;
                LastActivityTicks = nowTicks;
            }
        }

        private readonly struct ScheduledDatagram
        {
            public readonly long DueTicks;
            public readonly byte[] Payload;
            public readonly PacketDirection Direction;
            public readonly ClientRoute Route;

            public ScheduledDatagram(long dueTicks, byte[] payload, PacketDirection direction, ClientRoute route)
            {
                DueTicks = dueTicks;
                Payload = payload;
                Direction = direction;
                Route = route;
            }
        }

        private const int SioUdpConnReset = -1744830452;

        private readonly ImpairmentPipeline _pipeline;
        private readonly NetTelemetryCollector _telemetry;
        private readonly object _settingsSync = new object();
        private readonly object _routesSync = new object();
        private readonly object _queueSync = new object();

        private readonly Dictionary<IPEndPoint, ClientRoute> _routes = new Dictionary<IPEndPoint, ClientRoute>();
        private readonly List<ScheduledDatagram> _scheduled = new List<ScheduledDatagram>(128);
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private NetworkImpairmentSettings _settings;
        private UdpClient _listenSocket;
        private IPEndPoint _targetEndPoint;
        private CancellationTokenSource _cts;
        private Thread _listenThread;
        private Thread _dispatchThread;
        private volatile bool _isRunning;
        private bool _disposed;

        /// <summary>Gets whether the UDP listen and dispatch loops are currently active.</summary>
        public bool IsRunning => _isRunning;
        /// <summary>Gets the localhost UDP port currently bound by the listen socket, or 0 when stopped.</summary>
        public int BoundListenPort { get; private set; }
        /// <summary>Gets the target server hostname or IPv4 address configured by the last <see cref="Start"/> call.</summary>
        public string TargetHost { get; private set; }
        /// <summary>Gets the target server UDP port configured by the last <see cref="Start"/> call.</summary>
        public int TargetPort { get; private set; }

        /// <summary>Gets the number of distinct local client endpoints currently tracked by upstream routes.</summary>
        public int ActiveClientCount
        {
            get
            {
                lock (_routesSync) return _routes.Count;
            }
        }

        /// <summary>Gets the telemetry collector receiving per-datagram traffic and impairment metrics.</summary>
        public NetTelemetryCollector Telemetry => _telemetry;

        /// <summary>Raised from background socket threads when an unexpected UDP listen or upstream error occurs.</summary>
        public event Action<string> OnError;

        /// <summary>
        /// Initializes a new localhost UDP impairment proxy.
        /// </summary>
        public UdpImpairmentProxy(
            NetTelemetryCollector telemetry = null,
            int? randomSeed = null)
        {
            _telemetry = telemetry ?? new NetTelemetryCollector();
            _pipeline = new ImpairmentPipeline(randomSeed);
            _settings = NetworkImpairmentSettings.IdealLan;
        }

        /// <summary>
        /// Returns a thread-safe snapshot of the currently active <see cref="NetworkImpairmentSettings"/>.
        /// </summary>
        public NetworkImpairmentSettings GetSettings()
        {
            lock (_settingsSync)
            {
                return _settings;
            }
        }

        /// <summary>
        /// Clamps and updates the live impairment settings applied to subsequent datagrams without restarting sockets.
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
        /// Starts the local UDP proxy listening on <paramref name="listenPort"/> (0 picks an ephemeral OS port)
        /// and forwarding traffic to <paramref name="targetHost"/>:<paramref name="targetPort"/>.
        /// </summary>
        public void Start(int listenPort, string targetHost, int targetPort)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(UdpImpairmentProxy));
            }

            if (_isRunning)
            {
                Stop();
            }

            if (string.IsNullOrWhiteSpace(targetHost))
            {
                targetHost = "127.0.0.1";
            }

            IPAddress targetIp = ResolveIpv4(targetHost);
            _targetEndPoint = new IPEndPoint(targetIp, targetPort);
            TargetHost = targetHost;
            TargetPort = targetPort;

            _listenSocket = new UdpClient(new IPEndPoint(IPAddress.Loopback, listenPort));
            DisableWindowsUdpConnReset(_listenSocket);
            BoundListenPort = ((IPEndPoint)_listenSocket.Client.LocalEndPoint).Port;

            _pipeline.ResetState();
            _cts = new CancellationTokenSource();
            _isRunning = true;

            _listenThread = new Thread(ListenLoop)
            {
                Name = "NetQA-UdpListen",
                IsBackground = true
            };
            _dispatchThread = new Thread(DispatchLoop)
            {
                Name = "NetQA-UdpDispatch",
                IsBackground = true
            };

            _listenThread.Start();
            _dispatchThread.Start();
        }

        /// <summary>
        /// Stops the UDP proxy, closes the listen socket and all per-client upstream sockets,
        /// clears scheduled datagrams, and joins background threads.
        /// </summary>
        public void Stop()
        {
            if (!_isRunning && _listenSocket == null)
            {
                return;
            }

            _isRunning = false;
            try { _cts?.Cancel(); } catch { /* ignore */ }
            try { _listenSocket?.Close(); } catch { /* ignore */ }
            try { _listenSocket?.Dispose(); } catch { /* ignore */ }
            _listenSocket = null;

            lock (_routesSync)
            {
                foreach (var kvp in _routes)
                {
                    try { kvp.Value.UpstreamSocket.Close(); } catch { /* ignore */ }
                    try { kvp.Value.UpstreamSocket.Dispose(); } catch { /* ignore */ }
                }
                _routes.Clear();
            }

            lock (_queueSync)
            {
                _scheduled.Clear();
            }

            try { _listenThread?.Join(250); } catch { /* ignore */ }
            try { _dispatchThread?.Join(250); } catch { /* ignore */ }
            _listenThread = null;
            _dispatchThread = null;

            try { _cts?.Dispose(); } catch { /* ignore */ }
            _cts = null;
            BoundListenPort = 0;
        }

        private void ListenLoop()
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);
            while (_isRunning)
            {
                try
                {
                    byte[] payload = _listenSocket.Receive(ref remote);
                    if (payload == null || payload.Length == 0)
                    {
                        continue;
                    }

                    ClientRoute route = GetOrCreateRoute(remote);
                    route.LastActivityTicks = _clock.ElapsedTicks;
                    ProcessPacket(payload, PacketDirection.Outbound, route);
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
                        OnError?.Invoke($"UDP listen error: {ex.Message}");
                    }
                }
            }
        }

        private ClientRoute GetOrCreateRoute(IPEndPoint clientEndPoint)
        {
            lock (_routesSync)
            {
                if (_routes.TryGetValue(clientEndPoint, out ClientRoute existing))
                {
                    return existing;
                }

                var keyCopy = new IPEndPoint(clientEndPoint.Address, clientEndPoint.Port);
                var upstream = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                DisableWindowsUdpConnReset(upstream);
                upstream.Connect(_targetEndPoint);

                var route = new ClientRoute(keyCopy, upstream, _clock.ElapsedTicks);
                _routes[keyCopy] = route;

                var upstreamThread = new Thread(() => UpstreamReceiveLoop(route))
                {
                    Name = $"NetQA-UdpUp-{keyCopy.Port}",
                    IsBackground = true
                };
                upstreamThread.Start();
                return route;
            }
        }

        private void UpstreamReceiveLoop(ClientRoute route)
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);
            while (_isRunning)
            {
                try
                {
                    byte[] payload = route.UpstreamSocket.Receive(ref remote);
                    if (payload == null || payload.Length == 0)
                    {
                        continue;
                    }

                    route.LastActivityTicks = _clock.ElapsedTicks;
                    ProcessPacket(payload, PacketDirection.Inbound, route);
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
                        OnError?.Invoke($"UDP upstream error: {ex.Message}");
                    }
                }
            }
        }

        private void ProcessPacket(byte[] payload, PacketDirection direction, ClientRoute route)
        {
            NetworkImpairmentSettings currentSettings;
            lock (_settingsSync)
            {
                currentSettings = _settings;
            }

            double nowSeconds = _clock.Elapsed.TotalSeconds;
            PacketDecision decision = _pipeline.Evaluate(payload.Length, direction, nowSeconds, in currentSettings);
            _telemetry.RecordPacket(direction, payload.Length, in decision, "UDP");

            if (decision.Dropped)
            {
                return;
            }

            if (decision.DelayMs <= 0.25d && !decision.Duplicated)
            {
                SendNow(payload, direction, route);
                return;
            }

            long nowTicks = _clock.ElapsedTicks;
            long dueTicks = nowTicks + MsToTicks(decision.DelayMs);

            lock (_queueSync)
            {
                _scheduled.Add(new ScheduledDatagram(dueTicks, payload, direction, route));
                if (decision.Duplicated)
                {
                    var dupCopy = new byte[payload.Length];
                    Buffer.BlockCopy(payload, 0, dupCopy, 0, payload.Length);
                    long dupTicks = nowTicks + MsToTicks(decision.DuplicateDelayMs);
                    _scheduled.Add(new ScheduledDatagram(dupTicks, dupCopy, direction, route));
                }
            }
        }

        private void DispatchLoop()
        {
            var dueBatch = new List<ScheduledDatagram>(32);
            while (_isRunning)
            {
                dueBatch.Clear();
                long nowTicks = _clock.ElapsedTicks;

                lock (_queueSync)
                {
                    for (int i = _scheduled.Count - 1; i >= 0; i--)
                    {
                        if (_scheduled[i].DueTicks <= nowTicks)
                        {
                            dueBatch.Add(_scheduled[i]);
                            _scheduled.RemoveAt(i);
                        }
                    }
                }

                if (dueBatch.Count > 1)
                {
                    dueBatch.Sort((a, b) => a.DueTicks.CompareTo(b.DueTicks));
                }

                for (int i = 0; i < dueBatch.Count; i++)
                {
                    var item = dueBatch[i];
                    SendNow(item.Payload, item.Direction, item.Route);
                }

                Thread.Sleep(1);
            }
        }

        private void SendNow(byte[] payload, PacketDirection direction, ClientRoute route)
        {
            if (!_isRunning)
            {
                return;
            }

            try
            {
                if (direction == PacketDirection.Outbound)
                {
                    route.UpstreamSocket.Send(payload, payload.Length);
                }
                else
                {
                    _listenSocket?.Send(payload, payload.Length, route.ClientEndPoint);
                }
            }
            catch (ObjectDisposedException)
            {
                // Proxy stopping
            }
            catch (SocketException)
            {
                // Target or client socket closed
            }
        }

        private static long MsToTicks(double ms)
        {
            return (long)(Math.Max(0d, ms) * Stopwatch.Frequency / 1000d);
        }

        private static IPAddress ResolveIpv4(string host)
        {
            if (IPAddress.TryParse(host, out IPAddress parsed))
            {
                return parsed;
            }

            var addresses = Dns.GetHostAddresses(host);
            for (int i = 0; i < addresses.Length; i++)
            {
                if (addresses[i].AddressFamily == AddressFamily.InterNetwork)
                {
                    return addresses[i];
                }
            }

            return IPAddress.Loopback;
        }

        private static void DisableWindowsUdpConnReset(UdpClient client)
        {
            try
            {
                client.Client.IOControl(SioUdpConnReset, new byte[] { 0 }, null);
            }
            catch
            {
                // Not supported on non-Windows platforms; safe to ignore.
            }
        }

        /// <summary>
        /// Stops the UDP proxy and marks this instance as disposed.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
