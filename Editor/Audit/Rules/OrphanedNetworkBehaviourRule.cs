using System.Collections.Generic;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit.Core;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA001: Detects NetworkBehaviour components that have no NetworkObject / NetworkIdentity
    /// on the same GameObject or any parent transform.
    /// </summary>
    public sealed class OrphanedNetworkBehaviourRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA001";
        /// <inheritdoc/>
        public string Title => "Orphaned NetworkBehaviour";
        /// <inheritdoc/>
        public string Description => "Flags NetworkBehaviour scripts missing a NetworkObject or NetworkIdentity on self or any parent.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Hierarchy;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Error;

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            for (int i = 0; i < context.NetworkBehaviours.Count; i++)
            {
                var entry = context.NetworkBehaviours[i];
                if (context.HasNetworkIdentityInHierarchy(entry.GameObject))
                {
                    continue;
                }

                for (int c = 0; c < entry.NetworkComponents.Count; c++)
                {
                    var (comp, cls) = entry.NetworkComponents[c];
                    if (cls.Role != NetAuditRole.NetworkBehaviour && cls.Role != NetAuditRole.NetworkTransform)
                    {
                        continue;
                    }

                    results.Add(new AuditIssue
                    {
                        ruleId = RuleId,
                        title = Title,
                        message = $"'{comp.GetType().Name}' on '{entry.HierarchyPath}' has no NetworkObject/NetworkIdentity on itself or any parent.",
                        recommendation = "Attach a NetworkObject (NGO/FishNet) or NetworkIdentity (Mirror) to this GameObject or a parent root so RPCs and synced variables initialize at runtime.",
                        severity = DefaultSeverity,
                        category = Category,
                        framework = cls.Framework,
                        objectPath = entry.HierarchyPath,
                        assetPath = entry.AssetPath,
                        componentTypeName = comp.GetType().Name,
                        isPrefabAsset = entry.IsPrefabAsset,
                        targetObject = entry.GameObject,
                        componentType = comp.GetType()
                    });
                }
            }
        }
    }
}
