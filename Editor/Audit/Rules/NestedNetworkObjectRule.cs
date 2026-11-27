using System.Collections.Generic;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit.Core;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA002: Flags nested NetworkObject / NetworkIdentity components under another networked parent.
    /// </summary>
    public sealed class NestedNetworkObjectRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA002";
        /// <inheritdoc/>
        public string Title => "Nested NetworkObject / NetworkIdentity";
        /// <inheritdoc/>
        public string Description => "Flags nested networked identities inside a hierarchy, which can cause spawn-order and reparenting bugs.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Hierarchy;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Warning;

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            for (int i = 0; i < context.NetworkObjects.Count; i++)
            {
                var entry = context.NetworkObjects[i];
                Transform parent = entry.GameObject != null ? entry.GameObject.transform.parent : null;
                if (parent == null) continue;

                if (!context.HasNetworkIdentityInHierarchy(parent.gameObject))
                {
                    continue;
                }

                Component identityComp = null;
                NetcodeFramework framework = NetcodeFramework.Unknown;
                for (int c = 0; c < entry.NetworkComponents.Count; c++)
                {
                    if (entry.NetworkComponents[c].Classification.Role == NetAuditRole.NetworkIdentity)
                    {
                        identityComp = entry.NetworkComponents[c].Component;
                        framework = entry.NetworkComponents[c].Classification.Framework;
                        break;
                    }
                }

                results.Add(new AuditIssue
                {
                    ruleId = RuleId,
                    title = Title,
                    message = $"'{entry.HierarchyPath}' contains a nested {identityComp?.GetType().Name ?? "NetworkObject"} beneath another networked parent.",
                    recommendation = "Prefer a single root NetworkObject with child NetworkBehaviours, or spawn child NetworkObjects dynamically and parent them at runtime. Suppress with [NetAuditIgnore(\"NA002\", \"reason\")] if intentional.",
                    severity = DefaultSeverity,
                    category = Category,
                    framework = framework,
                    objectPath = entry.HierarchyPath,
                    assetPath = entry.AssetPath,
                    componentTypeName = identityComp?.GetType().Name ?? "NetworkObject",
                    isPrefabAsset = entry.IsPrefabAsset,
                    targetObject = entry.GameObject,
                    componentType = identityComp?.GetType()
                });
            }
        }
    }
}
