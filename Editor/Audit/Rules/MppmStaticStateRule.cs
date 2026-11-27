using System;
using System.Collections.Generic;
using System.Reflection;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit.Core;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA008: Flags non-readonly mutable static fields on NetworkBehaviour types, which leak state
    /// across Play Mode runs (when Domain Reload is disabled) and break local multi-client testing.
    /// </summary>
    public sealed class MppmStaticStateRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA008";
        /// <inheritdoc/>
        public string Title => "Mutable Static State in NetworkBehaviour";
        /// <inheritdoc/>
        public string Description => "Detects mutable static fields on NetworkBehaviours that leak state across Domain-Reload-Off runs or multi-instance tests.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Mppm;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Warning;

        private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            var inspectedTypes = new HashSet<Type>();

            for (int i = 0; i < context.NetworkBehaviours.Count; i++)
            {
                var entry = context.NetworkBehaviours[i];
                for (int c = 0; c < entry.NetworkComponents.Count; c++)
                {
                    var (comp, cls) = entry.NetworkComponents[c];
                    if (cls.Role != NetAuditRole.NetworkBehaviour) continue;

                    Type compType = comp.GetType();
                    if (!inspectedTypes.Add(compType)) continue;

                    var fields = compType.GetFields(StaticFlags);
                    for (int f = 0; f < fields.Length; f++)
                    {
                        var field = fields[f];
                        if (field.IsLiteral || field.IsInitOnly) continue;
                        if (field.Name.StartsWith("<", StringComparison.Ordinal)) continue;
                        if (NetcodeTypeClassifier.IsIgnored(field, RuleId)) continue;

                        results.Add(new AuditIssue
                        {
                            ruleId = RuleId,
                            title = Title,
                            message = $"'{compType.Name}.{field.Name}' is a mutable static field ({field.FieldType.Name}).",
                            recommendation = "Move state onto an instance/session object, or reset it via [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] and mark with [NetAuditIgnore(\"NA008\", \"reset on load\")].",
                            severity = DefaultSeverity,
                            category = Category,
                            framework = cls.Framework,
                            objectPath = entry.HierarchyPath,
                            assetPath = entry.AssetPath,
                            componentTypeName = compType.Name,
                            memberName = field.Name,
                            isPrefabAsset = entry.IsPrefabAsset,
                            targetObject = entry.GameObject,
                            componentType = compType
                        });
                    }
                }
            }
        }
    }
}
