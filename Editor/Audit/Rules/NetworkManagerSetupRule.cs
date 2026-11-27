using System.Collections.Generic;
using NetQAToolkit.Editor.Audit.Core;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA004: Detects duplicate NetworkManagers in scanned scenes or networked scenes missing a NetworkManager.
    /// </summary>
    public sealed class NetworkManagerSetupRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA004";
        /// <inheritdoc/>
        public string Title => "NetworkManager Scene Setup";
        /// <inheritdoc/>
        public string Description => "Detects multiple NetworkManagers in loaded scenes or scenes containing networked objects with no NetworkManager.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Hierarchy;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Warning;

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            var sceneManagers = new List<ScannedObjectEntry>();
            int sceneNetworkObjects = 0;

            for (int i = 0; i < context.NetworkManagers.Count; i++)
            {
                if (!context.NetworkManagers[i].IsPrefabAsset)
                {
                    sceneManagers.Add(context.NetworkManagers[i]);
                }
            }

            for (int i = 0; i < context.NetworkObjects.Count; i++)
            {
                if (!context.NetworkObjects[i].IsPrefabAsset)
                {
                    sceneNetworkObjects++;
                }
            }

            if (sceneManagers.Count > 1)
            {
                for (int i = 1; i < sceneManagers.Count; i++)
                {
                    var mgr = sceneManagers[i];
                    var firstNet = mgr.NetworkComponents.Count > 0 ? mgr.NetworkComponents[0] : default;
                    results.Add(new AuditIssue
                    {
                        ruleId = RuleId,
                        title = "Duplicate NetworkManager in Scene(s)",
                        message = $"Found {sceneManagers.Count} NetworkManager instances across scanned scenes; duplicate at '{mgr.HierarchyPath}'.",
                        recommendation = "Keep a single bootstrap NetworkManager (DontDestroyOnLoad) to avoid singleton conflicts during scene transitions.",
                        severity = AuditSeverity.Error,
                        category = Category,
                        framework = firstNet.Classification.Framework,
                        objectPath = mgr.HierarchyPath,
                        assetPath = mgr.AssetPath,
                        componentTypeName = firstNet.Component?.GetType().Name ?? "NetworkManager",
                        isPrefabAsset = false,
                        targetObject = mgr.GameObject,
                        componentType = firstNet.Component?.GetType()
                    });
                }
            }
            else if (sceneManagers.Count == 0 && sceneNetworkObjects > 0)
            {
                var sampleObj = context.NetworkObjects[0];
                results.Add(new AuditIssue
                {
                    ruleId = RuleId,
                    title = "No NetworkManager in Scanned Scene",
                    message = $"Found {sceneNetworkObjects} networked scene object(s) but no NetworkManager in the scanned scene(s).",
                    recommendation = "Verify that a bootstrap scene loads a NetworkManager prior to this scene, or add one for standalone Play Mode testing.",
                    severity = AuditSeverity.Info,
                    category = Category,
                    framework = sampleObj.NetworkComponents.Count > 0 ? sampleObj.NetworkComponents[0].Classification.Framework : NetcodeFramework.Unknown,
                    objectPath = sampleObj.HierarchyPath,
                    assetPath = sampleObj.AssetPath,
                    componentTypeName = "NetworkManager",
                    isPrefabAsset = false,
                    targetObject = sampleObj.GameObject
                });
            }
        }
    }
}
