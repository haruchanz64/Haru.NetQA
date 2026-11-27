using System.Collections.Generic;
using NetQAToolkit.Editor.Audit.Core;
using UnityEditor;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA009: Scans serialized UnityEvent fields on networked components for broken/missing persistent
    /// listeners (missing target object or empty method name), with a one-click Quick Fix.
    /// </summary>
    public sealed class BrokenNetworkUnityEventRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA009";
        /// <inheritdoc/>
        public string Title => "Broken UnityEvent Listener on Networked Object";
        /// <inheritdoc/>
        public string Description => "Detects missing targets or empty method names in UnityEvent fields on networked components.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Events;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Warning;

        /// <inheritdoc/>
        public void Evaluate(AuditContext context, List<AuditIssue> results)
        {
            for (int i = 0; i < context.NetworkBehaviours.Count; i++)
            {
                var entry = context.NetworkBehaviours[i];
                for (int c = 0; c < entry.NetworkComponents.Count; c++)
                {
                    var (comp, cls) = entry.NetworkComponents[c];
                    if (comp == null) continue;

                    var so = new SerializedObject(comp);
                    var iterator = so.GetIterator();
                    bool enterChildren = true;

                    while (iterator.NextVisible(enterChildren))
                    {
                        enterChildren = true;
                        var callsProp = iterator.FindPropertyRelative("m_PersistentCalls.m_Calls");
                        if (callsProp == null || !callsProp.isArray) continue;

                        enterChildren = false;
                        int brokenCount = 0;
                        for (int k = 0; k < callsProp.arraySize; k++)
                        {
                            var call = callsProp.GetArrayElementAtIndex(k);
                            var targetProp = call.FindPropertyRelative("m_Target");
                            var methodProp = call.FindPropertyRelative("m_MethodName");

                            bool missingTarget = targetProp == null || targetProp.objectReferenceValue == null;
                            bool missingMethod = methodProp == null || string.IsNullOrEmpty(methodProp.stringValue);
                            if (missingTarget || missingMethod)
                            {
                                brokenCount++;
                            }
                        }

                        if (brokenCount == 0) continue;

                        Component capturedComp = comp;
                        string capturedEventPath = iterator.propertyPath;
                        string eventDisplayName = iterator.displayName;

                        results.Add(new AuditIssue
                        {
                            ruleId = RuleId,
                            title = Title,
                            message = $"'{comp.GetType().Name}.{eventDisplayName}' on '{entry.HierarchyPath}' has {brokenCount} broken persistent listener(s).",
                            recommendation = "Remove stale UnityEvent listeners or reassign their targets so networked callbacks do not silently fail.",
                            severity = DefaultSeverity,
                            category = Category,
                            framework = cls.Framework,
                            objectPath = entry.HierarchyPath,
                            assetPath = entry.AssetPath,
                            componentTypeName = comp.GetType().Name,
                            memberName = eventDisplayName,
                            isPrefabAsset = entry.IsPrefabAsset,
                            targetObject = entry.GameObject,
                            componentType = comp.GetType(),
                            quickFixLabel = $"Remove {brokenCount} Broken Listener(s)",
                            quickFixAction = () =>
                            {
                                if (capturedComp == null) return;
                                var fixSo = new SerializedObject(capturedComp);
                                var evProp = fixSo.FindProperty(capturedEventPath);
                                var fixCalls = evProp?.FindPropertyRelative("m_PersistentCalls.m_Calls");
                                if (fixCalls == null || !fixCalls.isArray) return;

                                for (int k = fixCalls.arraySize - 1; k >= 0; k--)
                                {
                                    var call = fixCalls.GetArrayElementAtIndex(k);
                                    var targetProp = call.FindPropertyRelative("m_Target");
                                    var methodProp = call.FindPropertyRelative("m_MethodName");
                                    if (targetProp == null || targetProp.objectReferenceValue == null ||
                                        methodProp == null || string.IsNullOrEmpty(methodProp.stringValue))
                                    {
                                        fixCalls.DeleteArrayElementAtIndex(k);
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
}
