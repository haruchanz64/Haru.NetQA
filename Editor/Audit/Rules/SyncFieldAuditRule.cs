using System;
using System.Collections.Generic;
using System.Reflection;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit.Core;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA006: Audits NetworkVariable / SyncVar fields on NetworkBehaviours for excessive sync counts
    /// and null/uninitialized generic NetworkVariable/SyncVar instances.
    /// </summary>
    public sealed class SyncFieldAuditRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA006";
        /// <inheritdoc/>
        public string Title => "Synchronized State Audit";
        /// <inheritdoc/>
        public string Description => "Flags NetworkBehaviours with too many SyncVars/NetworkVariables or uninitialized NetworkVariable instances.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Bandwidth;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Warning;

        private const BindingFlags FieldFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            int maxSyncFields = Math.Max(1, context.Options.maxSyncFieldsPerBehaviour);

            for (int i = 0; i < context.NetworkBehaviours.Count; i++)
            {
                var entry = context.NetworkBehaviours[i];
                for (int c = 0; c < entry.NetworkComponents.Count; c++)
                {
                    var (comp, cls) = entry.NetworkComponents[c];
                    if (cls.Role != NetAuditRole.NetworkBehaviour) continue;

                    Type compType = comp.GetType();
                    int syncCount = 0;

                    for (Type cur = compType; cur != null && cur != typeof(UnityEngine.MonoBehaviour); cur = cur.BaseType)
                    {
                        var fields = cur.GetFields(FieldFlags);
                        for (int f = 0; f < fields.Length; f++)
                        {
                            var field = fields[f];
                            if (!NetcodeTypeClassifier.IsSyncField(field)) continue;
                            syncCount++;

                            if (NetcodeTypeClassifier.IsIgnored(field, RuleId)) continue;

                            if (!field.FieldType.IsValueType &&
                                (field.FieldType.Name.StartsWith("NetworkVariable", StringComparison.Ordinal) ||
                                 field.FieldType.Name.StartsWith("NetworkList", StringComparison.Ordinal) ||
                                 field.FieldType.Name.StartsWith("SyncVar", StringComparison.Ordinal)))
                            {
                                object value = null;
                                try { value = field.GetValue(comp); } catch { /* ignore */ }
                                if (value == null)
                                {
                                    results.Add(new AuditIssue
                                    {
                                        ruleId = RuleId,
                                        title = "Uninitialized NetworkVariable / SyncVar",
                                        message = $"Field '{compType.Name}.{field.Name}' on '{entry.HierarchyPath}' is null.",
                                        recommendation = $"Initialize '{field.Name}' inline (e.g. `= new {field.FieldType.Name}(...)`) or in Awake() before network spawn so NGO/FishNet discovers it.",
                                        severity = AuditSeverity.Error,
                                        category = AuditCategory.Serialization,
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

                    if (syncCount > maxSyncFields)
                    {
                        results.Add(new AuditIssue
                        {
                            ruleId = RuleId,
                            title = "Excessive Synchronized Fields",
                            message = $"'{compType.Name}' on '{entry.HierarchyPath}' declares {syncCount} synced fields (threshold: {maxSyncFields}).",
                            recommendation = "Pack related state (e.g. stats, flags, or equipment) into a custom INetworkSerializable struct or bitmask to reduce snapshot overhead and dirty-tracking cost.",
                            severity = DefaultSeverity,
                            category = Category,
                            framework = cls.Framework,
                            objectPath = entry.HierarchyPath,
                            assetPath = entry.AssetPath,
                            componentTypeName = compType.Name,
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
