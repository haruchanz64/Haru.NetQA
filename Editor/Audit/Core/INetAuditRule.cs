using System.Collections.Generic;

namespace NetQAToolkit.Editor.Audit.Core
{
    /// <summary>
    /// Implement this interface in any Editor assembly to add custom multiplayer audit rules.
    /// Rules are automatically discovered via UnityEditor.TypeCache.
    /// </summary>
    public interface INetAuditRule
    {
        /// <summary>
        /// Gets the unique rule code used for sorting, filtering, and <see cref="NetQAToolkit.Attributes.NetAuditIgnoreAttribute"/> suppressions (for example <c>"NA001"</c>).
        /// </summary>
        string RuleId { get; }

        /// <summary>
        /// Gets the short human-readable title shown in the Audit Rules tab and default issue headers.
        /// </summary>
        string Title { get; }

        /// <summary>
        /// Gets a concise explanation of what misconfiguration or hazard this rule detects.
        /// </summary>
        string Description { get; }

        /// <summary>
        /// Gets the primary <see cref="AuditCategory"/> associated with this rule.
        /// </summary>
        AuditCategory Category { get; }

        /// <summary>
        /// Gets the default <see cref="AuditSeverity"/> assigned to issues emitted by this rule.
        /// </summary>
        AuditSeverity DefaultSeverity { get; }

        /// <summary>
        /// Evaluates this rule against the collected <paramref name="context"/> and appends any detected issues to <paramref name="results"/>.
        /// </summary>
        void Evaluate(AuditContext context, List<AuditIssue> results);
    }
}
