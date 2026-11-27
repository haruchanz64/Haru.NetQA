using System.Collections.Generic;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit.Core;
using UnityEditor;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA005: Inspects NetworkTransform serialized properties for unnecessary Scale syncing
    /// or overly chatty precision settings that waste multiplayer bandwidth.
    /// </summary>
    public sealed class NetworkTransformBandwidthRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA005";
        /// <inheritdoc/>
        public string Title => "Bandwidth-Heavy NetworkTransform";
        /// <inheritdoc/>
        public string Description => "Flags NetworkTransform components syncing Scale unnecessarily, with a one-click Quick Fix.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Bandwidth;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Warning;

        private static readonly string[] ScaleBoolPropertyNames =
        {
            "SyncScaleX", "SyncScaleY", "SyncScaleZ",
            "syncScale", "_syncScale", "m_SyncScaleX", "m_SyncScaleY", "m_SyncScaleZ"
        };

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            for (int i = 0; i < context.NetworkTransforms.Count; i++)
            {
                var entry = context.NetworkTransforms[i];
                for (int c = 0; c < entry.NetworkComponents.Count; c++)
                {
                    var (comp, cls) = entry.NetworkComponents[c];
                    if (cls.Role != NetAuditRole.NetworkTransform) continue;

                    var so = new SerializedObject(comp);
                    var enabledScaleProps = new List<string>();
                    for (int p = 0; p < ScaleBoolPropertyNames.Length; p++)
                    {
                        var prop = so.FindProperty(ScaleBoolPropertyNames[p]);
                        if (prop != null && prop.propertyType == SerializedPropertyType.Boolean && prop.boolValue)
                        {
                            enabledScaleProps.Add(ScaleBoolPropertyNames[p]);
                        }
                    }

                    if (enabledScaleProps.Count == 0) continue;

                    Component capturedComp = comp;
                    string[] capturedProps = enabledScaleProps.ToArray();

                    results.Add(new AuditIssue
                    {
                        ruleId = RuleId,
                        title = Title,
                        message = $"'{comp.GetType().Name}' on '{entry.HierarchyPath}' is syncing Scale ({string.Join(", ", capturedProps)}).",
                        recommendation = "Most multiplayer actors never animate localScale over the network. Disable Scale sync on NetworkTransform to save 12 bytes per transform snapshot.",
                        severity = DefaultSeverity,
                        category = Category,
                        framework = cls.Framework,
                        objectPath = entry.HierarchyPath,
                        assetPath = entry.AssetPath,
                        componentTypeName = comp.GetType().Name,
                        isPrefabAsset = entry.IsPrefabAsset,
                        targetObject = entry.GameObject,
                        componentType = comp.GetType(),
                        quickFixLabel = "Disable Scale Sync",
                        quickFixAction = () =>
                        {
                            if (capturedComp == null) return;
                            var fixSo = new SerializedObject(capturedComp);
                            for (int k = 0; k < capturedProps.Length; k++)
                            {
                                var prop = fixSo.FindProperty(capturedProps[k]);
                                if (prop != null && prop.propertyType == SerializedPropertyType.Boolean)
                                {
                                    prop.boolValue = false;
                                }
                            }
                            fixSo.ApplyModifiedProperties();
                            EditorUtility.SetDirty(capturedComp);
                        }
                    });
                }
            }
        }
    }
}
