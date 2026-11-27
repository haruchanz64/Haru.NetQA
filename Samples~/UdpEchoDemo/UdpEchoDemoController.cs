using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using NetQAToolkit.Simulation.Components;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace NetQAToolkit.Samples
{
    /// <summary>
    /// Self-contained local UDP echo server and client for demonstrating NetQAToolkit
    /// latency, jitter, burst packet loss, and bandwidth caps without any third-party netcode SDK.
    /// </summary>
    public sealed class UdpEchoDemoController : MonoBehaviour
    {
        /// <summary>Localhost UDP port bound by the embedded echo server.</summary>
        [Header("Ports")]
        public int serverPort = 7777;
        /// <summary>Localhost UDP proxy listen port that the demo client sends packets to.</summary>
        public int proxyPort = 7778;

        /// <summary>Rate at which the demo client transmits ping datagrams (packets per second).</summary>
        [Header("Client Send Rate")]
        [Range(1f, 60f)] public float packetsPerSecond = 20f;
        /// <summary>Size of each ping datagram payload in bytes (minimum 16 bytes).</summary>
        [Range(16, 1400)] public int payloadBytes = 128;

        private UdpClient _server;
        private UdpClient _client;
        private Thread _serverThread;
        private Thread _clientReceiveThread;
        private volatile bool _running;
        private int _sequence;
        private float _sendTimer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        /// <summary>Gets the total number of ping datagrams sent by the demo client.</summary>
        public int SentCount { get; private set; }
        /// <summary>Gets the total number of echoed datagrams received back by the demo client.</summary>
        public int ReceivedCount { get; private set; }
        /// <summary>Gets the round-trip time in milliseconds measured on the most recently received echo.</summary>
        public double LastRttMs { get; private set; }

        private void OnEnable()
        {
            if (NetSimSession.Active == null && GetComponent<NetSimSession>() == null)
            {
                var session = gameObject.AddComponent<NetSimSession>();
                session.listenPort = proxyPort;
                session.targetPort = serverPort;
                gameObject.AddComponent<NetSimHudOverlay>();
            }

            StartEchoEndpoints();
        }

        private void OnDisable()
        {
            StopEchoEndpoints();
        }

        private void Update()
        {
            if (!_running || _client == null) return;

            _sendTimer += Time.unscaledDeltaTime;
            float interval = 1f / Mathf.Max(1f, packetsPerSecond);
            if (_sendTimer >= interval)
            {
                _sendTimer -= interval;
                SendPingPacket();
            }
        }

        private void StartEchoEndpoints()
        {
            StopEchoEndpoints();
            _running = true;

            _server = new UdpClient(new IPEndPoint(IPAddress.Loopback, serverPort));
            _client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            _client.Connect(IPAddress.Loopback, proxyPort);

            _serverThread = new Thread(ServerLoop) { IsBackground = true, Name = "NetQADemo-Server" };
            _clientReceiveThread = new Thread(ClientReceiveLoop) { IsBackground = true, Name = "NetQADemo-ClientRecv" };
            _serverThread.Start();
            _clientReceiveThread.Start();
        }

        private void StopEchoEndpoints()
        {
            _running = false;
            try { _server?.Close(); } catch { /* ignore */ }
            try { _client?.Close(); } catch { /* ignore */ }
            _server = null;
            _client = null;
        }

        private void SendPingPacket()
        {
            try
            {
                int seq = Interlocked.Increment(ref _sequence);
                long sentTicks = _clock.ElapsedTicks;
                byte[] buffer = new byte[Mathf.Max(16, payloadBytes)];
                BitConverter.GetBytes(seq).CopyTo(buffer, 0);
                BitConverter.GetBytes(sentTicks).CopyTo(buffer, 4);

                _client.Send(buffer, buffer.Length);
                SentCount++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UdpEchoDemo] Send failed: {ex.Message}");
            }
        }

        private void ServerLoop()
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    byte[] data = _server.Receive(ref remote);
                    _server.Send(data, data.Length, remote);
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void ClientReceiveLoop()
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    byte[] data = _client.Receive(ref remote);
                    if (data.Length >= 12)
                    {
                        long sentTicks = BitConverter.ToInt64(data, 4);
                        LastRttMs = ((_clock.ElapsedTicks - sentTicks) * 1000d) / Stopwatch.Frequency;
                        ReceivedCount++;
                    }
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }
    }
}
