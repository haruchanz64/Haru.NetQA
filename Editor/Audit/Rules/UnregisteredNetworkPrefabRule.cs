using System.Collections.Generic;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit.Core;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA003: Detects networked prefabs that are not registered in any discovered NetworkManager
    /// or NetworkPrefabsList asset in the project.
    /// </summary>
    public sealed class UnregisteredNetworkPrefabRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA003";
        /// <inheritdoc/>
        public string Title => "Unregistered Network Prefab";
        /// <inheritdoc/>
        public string Description => "Checks whether prefabs containing a root NetworkObject/NetworkIdentity are registered in a NetworkPrefabsList or NetworkManager.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Registration;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Error;

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            if (context.NetworkPrefabRoots.Count == 0)
            {
                return;
            }

            for (int i = 0; i < context.NetworkPrefabRoots.Count; i++)
            {
                var entry = context.NetworkPrefabRoots[i];
                if (string.IsNullOrEmpty(entry.AssetPath)) continue;
                if (context.RegisteredPrefabAssetPaths.Contains(entry.AssetPath)) continue;

                NetcodeFramework framework = NetcodeFramework.Unknown;
                string compName = "NetworkObject";
                System.Type compType = null;
                for (int c = 0; c < entry.NetworkComponents.Count; c++)
                {
                    if (entry.NetworkComponents[c].Classification.Role == NetAuditRole.NetworkIdentity)
                    {
                        framework = entry.NetworkComponents[c].Classification.Framework;
                        compName = entry.NetworkComponents[c].Component.GetType().Name;
                        compType = entry.NetworkComponents[c].Component.GetType();
                        break;
                    }
                }

                results.Add(new AuditIssue
                {
                    ruleId = RuleId,
                    title = Title,
                    message = $"Prefab '{entry.AssetPath}' has a {compName} but is not referenced in any NetworkManager or NetworkPrefabsList.",
                    recommendation = "Register this prefab in your NetworkPrefabsList (NGO), Registered Spawnable Prefabs (Mirror), or DefaultPrefabObjects (FishNet) so clients can spawn it without hash mismatch errors.",
                    severity = DefaultSeverity,
                    category = Category,
                    framework = framework,
                    objectPath = entry.HierarchyPath,
                    assetPath = entry.AssetPath,
                    componentTypeName = compName,
                    isPrefabAsset = true,
                    targetObject = entry.GameObject,
                    componentType = compType
                });
            }
        }
    }
}
