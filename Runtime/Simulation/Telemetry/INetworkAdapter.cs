using NetQAToolkit.Simulation.Core;

namespace NetQAToolkit.Simulation.Telemetry
{
    /// <summary>
    /// Implement to report logical RPC, SyncVar, NetworkVariable, or custom channel traffic into NetQAToolkit.
    /// </summary>
    public interface INetworkTrafficTap
    {
        /// <summary>Gets a display name identifying this traffic tap in diagnostics or tooling.</summary>
        string TapName { get; }
        /// <summary>Subscribes this tap to forward channel traffic into <paramref name="collector"/>.</summary>
        void Bind(NetTelemetryCollector collector);
        /// <summary>Detaches this tap from any previously bound telemetry collector.</summary>
        void Unbind();
    }

    /// <summary>
    /// Implement to integrate a specific netcode stack (NGO, Mirror, FishNet, custom sockets)
    /// so NetQAToolkit can read or redirect local transport endpoints automatically.
    /// </summary>
    public interface INetworkTransportAdapter
    {
        /// <summary>Gets a display name identifying the wrapped netcode transport.</summary>
        string AdapterName { get; }
        /// <summary>Attempts to read the currently configured server host and port from the transport.</summary>
        bool TryGetTargetEndpoint(out string host, out int port);
        /// <summary>Attempts to point the local client transport to the NetQAToolkit proxy endpoint.</summary>
        bool TryRedirectClientToProxy(string proxyHost, int proxyPort);
    }
}
