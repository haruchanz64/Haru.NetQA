using System;

namespace NetQAToolkit.Attributes
{
    /// <summary>
    /// Classifies the multiplayer responsibility of a Unity <see cref="UnityEngine.Component"/> during static audits.
    /// </summary>
    public enum NetAuditRole
    {
        /// <summary>Not explicitly assigned or not recognized as a networked component.</summary>
        Auto = 0,

        /// <summary>Root network identity component (such as NGO/FishNet <c>NetworkObject</c> or Mirror <c>NetworkIdentity</c>).</summary>
        NetworkIdentity = 1,

        /// <summary>Networked script component hosting RPCs, synced variables, or networked callbacks.</summary>
        NetworkBehaviour = 2,

        /// <summary>Scene or bootstrap manager responsible for network lifecycle and spawnable prefab registration.</summary>
        NetworkManager = 3,

        /// <summary>Transform synchronization component audited for bandwidth settings in addition to behaviour rules.</summary>
        NetworkTransform = 4
    }

    /// <summary>
    /// Suppresses a specific NetQAToolkit static audit rule (e.g. "NA002" or "*") on a class, method, or field
    /// when a flagged multiplayer pattern is intentional.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Field, AllowMultiple = true, Inherited = true)]
    public sealed class NetAuditIgnoreAttribute : Attribute
    {
        /// <summary>
        /// Gets the suppressed rule identifier (for example <c>"NA002"</c>), or <c>"*"</c> to suppress all rules.
        /// </summary>
        public string RuleId { get; }

        /// <summary>
        /// Gets the optional audit justification explaining why this suppression is intentional.
        /// </summary>
        public string Reason { get; }

        /// <summary>
        /// Initializes a new suppression attribute for a single rule or all rules.
        /// </summary>
        /// <param name="ruleId">Rule identifier to suppress (case-insensitive). Null or whitespace defaults to <c>"*"</c>.</param>
        /// <param name="reason">Optional explanation recorded for code reviews and audits.</param>
        public NetAuditIgnoreAttribute(string ruleId, string reason = "")
        {
            RuleId = string.IsNullOrWhiteSpace(ruleId) ? "*" : ruleId.Trim();
            Reason = reason ?? string.Empty;
        }
    }

    /// <summary>
    /// Marks custom or lightweight networking components so NetQAToolkit classifies and audits them
    /// even when not using NGO, Mirror, or FishNet.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class NetAuditTrackedAttribute : Attribute
    {
        /// <summary>
        /// Gets the multiplayer role assigned to the annotated component type.
        /// </summary>
        public NetAuditRole Role { get; }

        /// <summary>
        /// Marks a component type for auditing under the specified multiplayer role.
        /// </summary>
        /// <param name="role">Role used by audit rules when inspecting this component. Defaults to <see cref="NetAuditRole.NetworkBehaviour"/>.</param>
        public NetAuditTrackedAttribute(NetAuditRole role = NetAuditRole.NetworkBehaviour)
        {
            Role = role;
        }
    }
}
