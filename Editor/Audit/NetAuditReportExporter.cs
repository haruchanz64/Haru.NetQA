using System;
using System.Text;
using NetQAToolkit.Editor.Audit.Core;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit
{
    /// <summary>
    /// Exports AuditReport instances as JSON or PR-ready Markdown tables.
    /// </summary>
    public static class NetAuditReportExporter
    {
        /// <summary>
        /// Serializes an <see cref="AuditReport"/> to JSON using <see cref="JsonUtility"/>.
        /// </summary>
        public static string ToJson(AuditReport report, bool prettyPrint = true)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            return JsonUtility.ToJson(report, prettyPrint);
        }

        /// <summary>
        /// Formats an <see cref="AuditReport"/> as a summary header and GitHub-flavored Markdown findings table.
        /// </summary>
        public static string ToMarkdown(AuditReport report)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));

            var sb = new StringBuilder(2048);
            sb.AppendLine("# NetQAToolkit Static Multiplayer Audit Report");
            sb.AppendLine();
            sb.AppendLine($"- **Generated (UTC):** `{report.generatedUtc}`");
            sb.AppendLine($"- **Scan Scope:** `{report.scopeName}`");
            sb.AppendLine($"- **Readiness Score:** **{report.readinessScore} / 100**");
            sb.AppendLine($"- **Scanned:** {report.scannedGameObjects} GameObjects, {report.scannedNetworkObjects} NetworkObjects, {report.scannedNetworkBehaviours} NetworkBehaviours, {report.scannedPrefabs} Prefabs");
            sb.AppendLine($"- **Findings:** {report.errorCount} Errors, {report.warningCount} Warnings, {report.infoCount} Info");
            sb.AppendLine();

            if (report.issues == null || report.issues.Count == 0)
            {
                sb.AppendLine("All enabled multiplayer audit checks passed with zero issues.");
                return sb.ToString();
            }

            sb.AppendLine("| Severity | Rule | Category | Framework | Target | Message |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");
            for (int i = 0; i < report.issues.Count; i++)
            {
                var issue = report.issues[i];
                string target = !string.IsNullOrEmpty(issue.objectPath) ? issue.objectPath : issue.assetPath;
                string safeMsg = (issue.message ?? string.Empty).Replace("|", "\\|");
                sb.AppendLine($"| **{issue.severity}** | `{issue.ruleId}` | {issue.category} | {issue.framework} | `{target}` | {safeMsg} |");
            }

            return sb.ToString();
        }
    }
}
