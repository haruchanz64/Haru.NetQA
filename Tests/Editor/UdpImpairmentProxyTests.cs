using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Proxy;
using NetQAToolkit.Simulation.Telemetry;
using NUnit.Framework;

namespace NetQAToolkit.Tests
{
    public sealed class UdpImpairmentProxyTests
    {
        [Test]
        public void UdpProxy_ForwardsRoundTripPacketWithConfiguredLatency()
        {
            using var echoServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            int serverPort = ((IPEndPoint)echoServer.Client.LocalEndPoint).Port;
            bool serverRunning = true;

            var serverThread = new Thread(() =>
            {
                var remote = new IPEndPoint(IPAddress.Any, 0);
                while (serverRunning)
                {
                    try
                    {
                        byte[] data = echoServer.Receive(ref remote);
                        echoServer.Send(data, data.Length, remote);
                    }
                    catch
                    {
                        break;
                    }
                }
            }) { IsBackground = true };
            serverThread.Start();

            var telemetry = new NetTelemetryCollector();
            using var proxy = new UdpImpairmentProxy(telemetry, randomSeed: 99);
            var settings = NetworkImpairmentSettings.IdealLan;
            settings.oneWayLatencyMs = 30f;
            settings.jitterMs = 0f;
            settings.packetLossPercent = 0f;
            proxy.UpdateSettings(settings);
            proxy.Start(0, "127.0.0.1", serverPort);

            try
            {
                using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                client.Client.ReceiveTimeout = 2000;
                client.Connect(IPAddress.Loopback, proxy.BoundListenPort);

                byte[] payload = Encoding.UTF8.GetBytes("hello-netqa");
                var sw = Stopwatch.StartNew();
                client.Send(payload, payload.Length);

                var from = new IPEndPoint(IPAddress.Any, 0);
                byte[] reply = client.Receive(ref from);
                sw.Stop();

                Assert.AreEqual("hello-netqa", Encoding.UTF8.GetString(reply));
                Assert.GreaterOrEqual(sw.ElapsedMilliseconds, 45);
                Assert.AreEqual(1, proxy.ActiveClientCount);

                telemetry.CommitWindow(1.0d);
                var summary = telemetry.BuildSummary("UDP", proxy.BoundListenPort, $"127.0.0.1:{serverPort}", settings);
                Assert.AreEqual(1, summary.totalOutboundPackets);
                Assert.AreEqual(1, summary.totalInboundPackets);
            }
            finally
            {
                serverRunning = false;
                echoServer.Close();
                proxy.Stop();
            }
        }

        [Test]
        public void UdpProxy_BlackoutBlocksTraffic()
        {
            using var echoServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            int serverPort = ((IPEndPoint)echoServer.Client.LocalEndPoint).Port;
            var telemetry = new NetTelemetryCollector();
            using var proxy = new UdpImpairmentProxy(telemetry, randomSeed: 5);

            proxy.UpdateSettings(NetworkImpairmentSettings.TotalBlackout);
            proxy.Start(0, "127.0.0.1", serverPort);

            try
            {
                using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                client.Client.ReceiveTimeout = 150;
                client.Connect(IPAddress.Loopback, proxy.BoundListenPort);

                byte[] payload = Encoding.UTF8.GetBytes("drop-me");
                client.Send(payload, payload.Length);

                var from = new IPEndPoint(IPAddress.Any, 0);
                Assert.Throws<SocketException>(() => client.Receive(ref from));

                Thread.Sleep(30);
                var summary = telemetry.BuildSummary("UDP", proxy.BoundListenPort, $"127.0.0.1:{serverPort}", NetworkImpairmentSettings.TotalBlackout);
                Assert.GreaterOrEqual(summary.totalDroppedPackets, 1);
            }
            finally
            {
                proxy.Stop();
            }
        }
    }
}
