using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit.Core
{
    /// <summary>
    /// Discovers all INetAuditRule implementations (built-in and user-defined), runs enabled rules
    /// against an AuditContext, applies [NetAuditIgnore] suppressions, and returns a scored AuditReport.
    /// </summary>
    public static class NetAuditScanner
    {
        /// <summary>
        /// Uses <see cref="TypeCache"/> to instantiate all concrete <see cref="INetAuditRule"/> types that expose a parameterless constructor.
        /// </summary>
        public static List<INetAuditRule> DiscoverAllRules()
        {
            var rules = new List<INetAuditRule>();
            var ruleTypes = TypeCache.GetTypesDerivedFrom<INetAuditRule>();
            for (int i = 0; i < ruleTypes.Count; i++)
            {
                Type t = ruleTypes[i];
                if (t.IsAbstract || t.IsInterface || t.GetConstructor(Type.EmptyTypes) == null)
                {
                    continue;
                }

                try
                {
                    if (Activator.CreateInstance(t) is INetAuditRule instance)
                    {
                        rules.Add(instance);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[NetQAToolkit] Failed to instantiate rule {t.FullName}: {ex.Message}");
                }
            }

            rules.Sort((a, b) => string.Compare(a.RuleId, b.RuleId, StringComparison.Ordinal));
            return rules;
        }

        /// <summary>
        /// Builds an <see cref="AuditContext"/> for the requested scope and runs all enabled discovered rules against it.
        /// </summary>
        public static AuditReport RunAudit(AuditOptions options = null)
        {
            options ??= new AuditOptions();
            var context = AuditContext.BuildFromScope(options);
            return RunAudit(context);
        }

        /// <summary>
        /// Executes enabled audit rules against a prebuilt <paramref name="context"/>, filters class-level
        /// <see cref="NetQAToolkit.Attributes.NetAuditIgnoreAttribute"/> suppressions, sorts findings, and computes the readiness score.
        /// </summary>
        public static AuditReport RunAudit(AuditContext context, IEnumerable<INetAuditRule> explicitRules = null)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            var rules = explicitRules != null
                ? new List<INetAuditRule>(explicitRules)
                : DiscoverAllRules();

            var report = new AuditReport
            {
                generatedUtc = DateTime.UtcNow.ToString("O"),
                scopeName = context.Options.scope.ToString(),
                scannedGameObjects = context.AllObjects.Count,
                scannedNetworkObjects = context.NetworkObjects.Count,
                scannedNetworkBehaviours = context.NetworkBehaviours.Count,
                scannedPrefabs = context.ScannedPrefabCount
            };

            var ruleBuffer = new List<AuditIssue>(32);
            for (int i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                if (!context.Options.IsRuleEnabled(rule.RuleId))
                {
                    continue;
                }

                ruleBuffer.Clear();
                try
                {
                    rule.Evaluate(context, ruleBuffer);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[NetQAToolkit] Rule {rule.RuleId} threw an exception: {ex.Message}");
                    continue;
                }

                for (int j = 0; j < ruleBuffer.Count; j++)
                {
                    var issue = ruleBuffer[j];
                    if (issue == null) continue;
                    if (issue.componentType != null && NetcodeTypeClassifier.IsIgnored(issue.componentType, issue.ruleId))
                    {
                        continue;
                    }

                    report.issues.Add(issue);
                }
            }

            report.issues.Sort((a, b) =>
            {
                int sev = b.severity.CompareTo(a.severity);
                if (sev != 0) return sev;
                return string.Compare(a.ruleId, b.ruleId, StringComparison.Ordinal);
            });

            report.ComputeTotals();
            return report;
        }
    }
}
