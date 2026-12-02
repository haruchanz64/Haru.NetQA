using Haru.NetQA.Editor.Audit.Core;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Haru.NetQA.Editor.Audit
{
    /// <summary>
    /// Optional pre-build guard (disabled by default) that audits the project before building
    /// and optionally aborts the build if Error-severity multiplayer misconfigurations exist.
    /// </summary>
    public sealed class NetAuditBuildGuard : IPreprocessBuildWithReport
    {
        private const string EnabledPrefKey = "Haru.NetQA.PreBuildAuditEnabled";
        private const string FailOnErrorPrefKey = "Haru.NetQA.PreBuildFailOnError";

        /// <inheritdoc/>
        public int callbackOrder => 10;

        /// <summary>
        /// Gets or sets whether the full-project pre-build multiplayer audit runs automatically during builds.
        /// Persisted in <see cref="EditorPrefs"/>; defaults to <c>false</c>.
        /// </summary>
        public static bool Enabled
        {
            get => EditorPrefs.GetBool(EnabledPrefKey, false);
            set => EditorPrefs.SetBool(EnabledPrefKey, value);
        }

        /// <summary>
        /// Gets or sets whether <see cref="AuditSeverity.Error"/> findings abort the Unity build with a <see cref="BuildFailedException"/>.
        /// Persisted in <see cref="EditorPrefs"/>; defaults to <c>false</c>.
        /// </summary>
        public static bool FailBuildOnErrors
        {
            get => EditorPrefs.GetBool(FailOnErrorPrefKey, false);
            set => EditorPrefs.SetBool(FailOnErrorPrefKey, value);
        }

        /// <summary>
        /// Runs a <see cref="AuditScanScope.FullProject"/> audit before player builds when <see cref="Enabled"/> is <c>true</c>.
        /// </summary>
        public void OnPreprocessBuild(BuildReport report)
        {
            if (!Enabled) return;

            var options = new AuditOptions { scope = AuditScanScope.FullProject };
            var audit = NetAuditScanner.RunAudit(options);

            if (audit.errorCount > 0)
            {
                string summary = $"[Haru.NetQA] Pre-build audit found {audit.errorCount} error(s) and {audit.warningCount} warning(s) (Score: {audit.readinessScore}/100).";
                if (FailBuildOnErrors)
                {
                    throw new BuildFailedException(summary);
                }

                Debug.LogWarning(summary);
            }
            else
            {
                Debug.Log($"[Haru.NetQA] Pre-build audit passed (Score: {audit.readinessScore}/100, Warnings: {audit.warningCount}).");
            }
        }
    }
}
