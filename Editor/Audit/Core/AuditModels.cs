using System;
using System.Collections.Generic;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit.Core
{
    /// <summary>
    /// Severity level assigned to an <see cref="AuditIssue"/>; used for sorting, filtering, readiness scoring, and build gating.
    /// </summary>
    public enum AuditSeverity
    {
        /// <summary>Informational note or advisory check (-1 readiness point).</summary>
        Info = 0,

        /// <summary>Non-fatal risk, bandwidth concern, or security review item (-5 readiness points).</summary>
        Warning = 1,

        /// <summary>High-impact misconfiguration likely to cause runtime or serialization failures (-15 readiness points).</summary>
        Error = 2
    }

    /// <summary>
    /// Functional domain grouping for multiplayer audit rules and reported findings.
    /// </summary>
    public enum AuditCategory
    {
        /// <summary>Scene and prefab object hierarchy structure (orphaned behaviours, nested identities, managers).</summary>
        Hierarchy = 0,

        /// <summary>Spawnable prefab registration in network managers or prefab lists.</summary>
        Registration = 1,

        /// <summary>Network traffic efficiency such as transform sync flags and synced field counts.</summary>
        Bandwidth = 2,

        /// <summary>RPC ownership, authority, and server-side validation checks.</summary>
        Security = 3,

        /// <summary>Wire serialization compatibility, RPC naming conventions, and synced container initialization.</summary>
        Serialization = 4,

        /// <summary>Multiplayer Play Mode (MPPM) and Domain-Reload-Off static state safety.</summary>
        Mppm = 5,

        /// <summary>Serialized <see cref="UnityEngine.Events.UnityEvent"/> listener integrity on networked components.</summary>
        Events = 6
    }

    /// <summary>
    /// Multiplayer networking stack detected for a classified component.
    /// </summary>
    public enum NetcodeFramework
    {
        /// <summary>Framework could not be determined.</summary>
        Unknown = 0,

        /// <summary>Unity Netcode for GameObjects (<c>Unity.Netcode.*</c>).</summary>
        NGO = 1,

        /// <summary>Mirror Networking (<c>Mirror.*</c>).</summary>
        Mirror = 2,

        /// <summary>Fish-Networking (<c>FishNet.*</c>).</summary>
        FishNet = 3,

        /// <summary>Custom networking component tagged with <see cref="NetQAToolkit.Attributes.NetAuditTrackedAttribute"/>.</summary>
        Custom = 4
    }

    /// <summary>
    /// Determines which scenes and project prefabs are collected into an <see cref="AuditContext"/>.
    /// </summary>
    public enum AuditScanScope
    {
        /// <summary>Scans only the currently active loaded scene.</summary>
        ActiveScene = 0,

        /// <summary>Scans all currently loaded scenes in the Editor.</summary>
        OpenScenes = 1,

        /// <summary>Scans prefab assets in the project without scanning open scenes.</summary>
        ProjectPrefabs = 2,

        /// <summary>Scans all loaded scenes and all project prefab assets.</summary>
        FullProject = 3
    }

    /// <summary>
    /// Configuration options controlling scan scope, rule thresholds, and rule enablement for <see cref="NetAuditScanner"/>.
    /// </summary>
    [Serializable]
    public sealed class AuditOptions
    {
        /// <summary>Scene and prefab collection scope for the scan.</summary>
        public AuditScanScope scope = AuditScanScope.OpenScenes;

        /// <summary>Maximum allowed synced fields per behaviour before rule <c>NA006</c> emits a warning.</summary>
        public int maxSyncFieldsPerBehaviour = 12;

        /// <summary>When <c>true</c>, prefab scans search all folders including <c>Packages/</c>; otherwise only <c>Assets/</c>.</summary>
        public bool includeSamplesAndPackages = false;

        /// <summary>Case-insensitive set of rule IDs skipped during <see cref="NetAuditScanner.RunAudit(AuditContext, IEnumerable{INetAuditRule})"/>.</summary>
        public HashSet<string> disabledRuleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Returns whether the specified rule identifier is enabled for execution.
        /// </summary>
        public bool IsRuleEnabled(string ruleId) =>
            !string.IsNullOrEmpty(ruleId) && !disabledRuleIds.Contains(ruleId);
    }

    /// <summary>
    /// Single diagnostic finding produced by an <see cref="INetAuditRule"/>, including serializable report data
    /// and optional Editor-only handles for pinging targets and running one-click quick fixes.
    /// </summary>
    [Serializable]
    public sealed class AuditIssue
    {
        /// <summary>Unique identifier of the rule that emitted this finding (for example <c>"NA005"</c>).</summary>
        public string ruleId;

        /// <summary>Short human-readable summary displayed in the issue list and report header.</summary>
        public string title;

        /// <summary>Detailed description of the detected misconfiguration and affected object or member.</summary>
        public string message;

        /// <summary>Actionable remediation guidance shown in the detail pane.</summary>
        public string recommendation;

        /// <summary>Severity level of this finding.</summary>
        public AuditSeverity severity;

        /// <summary>Functional category of this finding.</summary>
        public AuditCategory category;

        /// <summary>Netcode stack associated with the audited component.</summary>
        public NetcodeFramework framework;

        /// <summary>Full transform hierarchy path of the affected GameObject.</summary>
        public string objectPath;

        /// <summary>Scene or prefab asset path relative to the project root, or empty for in-memory objects.</summary>
        public string assetPath;

        /// <summary>Simple type name of the inspected component.</summary>
        public string componentTypeName;

        /// <summary>Optional field, method, or serialized property name associated with the finding.</summary>
        public string memberName;

        /// <summary><c>true</c> when the finding originates from a prefab asset rather than a scene object.</summary>
        public bool isPrefabAsset;

        /// <summary>Editor reference to the affected GameObject or asset used for Ping and Select actions.</summary>
        [NonSerialized] public UnityEngine.Object targetObject;

        /// <summary>CLR type of the inspected component, used to check class-level <see cref="NetQAToolkit.Attributes.NetAuditIgnoreAttribute"/> suppressions.</summary>
        [NonSerialized] public Type componentType;

        /// <summary>Button label displayed for the one-click quick fix when <see cref="quickFixAction"/> is provided.</summary>
        [NonSerialized] public string quickFixLabel;

        /// <summary>Optional delegate that automatically repairs the issue in the Editor.</summary>
        [NonSerialized] public Action quickFixAction;

        /// <summary>
        /// Gets a value indicating whether this issue provides both a quick-fix delegate and a non-empty button label.
        /// </summary>
        public bool HasQuickFix => quickFixAction != null && !string.IsNullOrEmpty(quickFixLabel);
    }

    /// <summary>
    /// Aggregated output of an audit pass, containing scan statistics, sorted <see cref="AuditIssue"/> entries,
    /// severity counts, and a clamped 0-100 multiplayer readiness score.
    /// </summary>
    [Serializable]
    public sealed class AuditReport
    {
        /// <summary>ISO-8601 UTC timestamp recorded when the report was generated.</summary>
        public string generatedUtc;

        /// <summary>String representation of the <see cref="AuditScanScope"/> used for the scan.</summary>
        public string scopeName;

        /// <summary>Total number of GameObjects traversed during context collection.</summary>
        public int scannedGameObjects;

        /// <summary>Number of scanned GameObjects hosting a network identity component.</summary>
        public int scannedNetworkObjects;

        /// <summary>Number of scanned GameObjects hosting at least one network behaviour or transform component.</summary>
        public int scannedNetworkBehaviours;

        /// <summary>Number of prefab assets loaded and inspected during the scan.</summary>
        public int scannedPrefabs;

        /// <summary>Count of findings in <see cref="issues"/> with <see cref="AuditSeverity.Error"/>.</summary>
        public int errorCount;

        /// <summary>Count of findings in <see cref="issues"/> with <see cref="AuditSeverity.Warning"/>.</summary>
        public int warningCount;

        /// <summary>Count of findings in <see cref="issues"/> with <see cref="AuditSeverity.Info"/>.</summary>
        public int infoCount;

        /// <summary>Computed multiplayer readiness score from 0 to 100 (100 indicates zero findings).</summary>
        public int readinessScore = 100;

        /// <summary>All non-suppressed findings produced during the audit, sorted by descending severity then rule ID.</summary>
        public List<AuditIssue> issues = new List<AuditIssue>();

        /// <summary>
        /// Recalculates <see cref="errorCount"/>, <see cref="warningCount"/>, <see cref="infoCount"/>, and <see cref="readinessScore"/>
        /// from <see cref="issues"/>, deducting 15 points per error, 5 per warning, and 1 per info finding (clamped to 0-100).
        /// </summary>
        public void ComputeTotals()
        {
            errorCount = 0;
            warningCount = 0;
            infoCount = 0;

            for (int i = 0; i < issues.Count; i++)
            {
                switch (issues[i].severity)
                {
                    case AuditSeverity.Error: errorCount++; break;
                    case AuditSeverity.Warning: warningCount++; break;
                    case AuditSeverity.Info: infoCount++; break;
                }
            }

            int penalty = (errorCount * 15) + (warningCount * 5) + (infoCount * 1);
            readinessScore = Mathf.Clamp(100 - penalty, 0, 100);
        }
    }
}
