using System;
using NetQAToolkit.Attributes;
using UnityEngine;
using UnityEngine.Events;

namespace NetQAToolkit.Samples
{
    /// <summary>
    /// Example mock RPC attribute used by the zero-dependency Audit Demo sample.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class ServerRpcAttribute : Attribute
    {
        /// <summary>
        /// Gets or sets whether only the owning client is allowed to invoke the RPC; setting <c>false</c> triggers <c>NA007</c>.
        /// </summary>
        public bool RequireOwnership { get; set; } = true;
    }

    /// <summary>
    /// Minimal sample component classified as <see cref="NetAuditRole.NetworkIdentity"/> so scenes can be audited without installing a netcode SDK.
    /// </summary>
    [NetAuditTracked(NetAuditRole.NetworkIdentity)]
    public sealed class DemoNetworkIdentity : MonoBehaviour { }

    /// <summary>
    /// Minimal sample component classified as <see cref="NetAuditRole.NetworkTransform"/> with <see cref="SyncScaleX"/> enabled by default to demonstrate rule <c>NA005</c>.
    /// </summary>
    [NetAuditTracked(NetAuditRole.NetworkTransform)]
    public sealed class DemoNetworkTransform : MonoBehaviour
    {
        /// <summary>Simulates position synchronization.</summary>
        public bool SyncPosition = true;

        /// <summary>Simulates rotation synchronization.</summary>
        public bool SyncRotation = true;

        /// <summary>Simulates X-axis scale synchronization; intentionally enabled to trigger <c>NA005</c> and its Quick Fix.</summary>
        public bool SyncScaleX = true;
    }

    /// <summary>
    /// Attach to a GameObject in a scene (with or without DemoNetworkIdentity) and run
    /// Tools &gt; HaruChanZ64 &gt; Networking &gt; NetQAToolkit &gt; NetQA Workbench to see NA001, NA007, NA008, and NA009 in action.
    /// </summary>
    [NetAuditTracked(NetAuditRole.NetworkBehaviour)]
    public sealed class DemoPlayerNetworkBehaviour : MonoBehaviour
    {
        /// <summary>Sample mutable static field that triggers <c>NA008</c> (breaks MPPM and Domain Reload Off).</summary>
        public static int SharedKillCounter;

        /// <summary>Sample <see cref="UnityEvent"/> that triggers <c>NA009</c> when given a broken persistent listener in the Inspector.</summary>
        public UnityEvent onPlayerEliminated;

        /// <summary>
        /// Sample client-to-server RPC intentionally configured with <c>RequireOwnership = false</c> and a <see cref="Transform"/> parameter to demonstrate <c>NA007</c>.
        /// </summary>
        [ServerRpc(RequireOwnership = false)]
        public void RequestTeleport(Transform destination)
        {
            Debug.Log($"Demo RPC called: {destination}");
        }
    }
}
