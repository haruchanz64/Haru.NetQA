using System;
using System.Collections.Generic;
using System.Reflection;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit.Core;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit.Rules
{
    /// <summary>
    /// NA007: Audits RPC methods ([ServerRpc], [Command], [ClientRpc], [Rpc], [ObserversRpc], [TargetRpc])
    /// for unauthenticated client-to-server authority bypasses, non-serializable UnityEngine.Object parameters,
    /// and NGO naming conventions.
    /// </summary>
    public sealed class RpcSecurityAndSignatureRule : INetAuditRule
    {
        /// <inheritdoc/>
        public string RuleId => "NA007";
        /// <inheritdoc/>
        public string Title => "RPC Security & Parameter Audit";
        /// <inheritdoc/>
        public string Description => "Audits RPC attributes for RequireOwnership=false security risks, non-serializable UnityEngine.Object parameters, and NGO naming conventions.";
        /// <inheritdoc/>
        public AuditCategory Category => AuditCategory.Security;
        /// <inheritdoc/>
        public AuditSeverity DefaultSeverity => AuditSeverity.Warning;

        private const BindingFlags MethodFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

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

                    for (Type cur = compType; cur != null && cur != typeof(MonoBehaviour); cur = cur.BaseType)
                    {
                        var methods = cur.GetMethods(MethodFlags);
                        for (int m = 0; m < methods.Length; m++)
                        {
                            var method = methods[m];
                            if (NetcodeTypeClassifier.IsIgnored(method, RuleId)) continue;
                            if (!NetcodeTypeClassifier.TryGetRpcAttribute(method, out Attribute rpcAttr, out string rpcKind))
                            {
                                continue;
                            }

                            if (rpcKind == "ServerRpc" || rpcKind == "Command")
                            {
                                if (IsOwnershipDisabled(rpcAttr))
                                {
                                    results.Add(new AuditIssue
                                    {
                                        ruleId = RuleId,
                                        title = "Unrestricted Client-to-Server RPC",
                                        message = $"[{rpcKind}] '{compType.Name}.{method.Name}' disables ownership/authority checks (any client can invoke it).",
                                        recommendation = "Validate caller identity, distance/cooldown, and permissions server-side, or re-enable RequireOwnership. Suppress with [NetAuditIgnore(\"NA007\", \"validated server-side\")] once audited.",
                                        severity = AuditSeverity.Warning,
                                        category = AuditCategory.Security,
                                        framework = cls.Framework,
                                        objectPath = entry.HierarchyPath,
                                        assetPath = entry.AssetPath,
                                        componentTypeName = compType.Name,
                                        memberName = method.Name,
                                        isPrefabAsset = entry.IsPrefabAsset,
                                        targetObject = entry.GameObject,
                                        componentType = compType
                                    });
                                }
                            }

                            if (cls.Framework == NetcodeFramework.NGO)
                            {
                                if (rpcKind == "ServerRpc" && !method.Name.EndsWith("ServerRpc", StringComparison.Ordinal))
                                {
                                    AddNamingIssue(results, entry, cls, compType, method, "ServerRpc");
                                }
                                else if (rpcKind == "ClientRpc" && !method.Name.EndsWith("ClientRpc", StringComparison.Ordinal))
                                {
                                    AddNamingIssue(results, entry, cls, compType, method, "ClientRpc");
                                }
                                else if (rpcKind == "Rpc" && !method.Name.EndsWith("Rpc", StringComparison.Ordinal))
                                {
                                    AddNamingIssue(results, entry, cls, compType, method, "Rpc");
                                }
                            }

                            var parameters = method.GetParameters();
                            for (int p = 0; p < parameters.Length; p++)
                            {
                                Type pt = parameters[p].ParameterType;
                                if (IsUnsafeRpcParameterType(pt))
                                {
                                    results.Add(new AuditIssue
                                    {
                                        ruleId = RuleId,
                                        title = "Non-Serializable RPC Parameter",
                                        message = $"RPC '{compType.Name}.{method.Name}' accepts '{pt.Name} {parameters[p].Name}', which cannot be safely serialized over the wire.",
                                        recommendation = "Pass a NetworkObjectReference / NetworkBehaviourReference, NetworkId (ulong/uint), or primitive struct instead of direct UnityEngine.Object or System.Object references.",
                                        severity = AuditSeverity.Error,
                                        category = AuditCategory.Serialization,
                                        framework = cls.Framework,
                                        objectPath = entry.HierarchyPath,
                                        assetPath = entry.AssetPath,
                                        componentTypeName = compType.Name,
                                        memberName = method.Name,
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
        }

        private static bool IsOwnershipDisabled(Attribute rpcAttr)
        {
            if (rpcAttr == null) return false;
            Type attrType = rpcAttr.GetType();
            string[] names = { "RequireOwnership", "requiresAuthority", "RequireAuthority" };

            for (int i = 0; i < names.Length; i++)
            {
                var prop = attrType.GetProperty(names[i], BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.PropertyType == typeof(bool))
                {
                    return !(bool)prop.GetValue(rpcAttr);
                }

                var field = attrType.GetField(names[i], BindingFlags.Public | BindingFlags.Instance);
                if (field != null && field.FieldType == typeof(bool))
                {
                    return !(bool)field.GetValue(rpcAttr);
                }
            }

            return false;
        }

        private static bool IsUnsafeRpcParameterType(Type pt)
        {
            if (pt == typeof(object)) return true;
            if (typeof(UnityEngine.Object).IsAssignableFrom(pt))
            {
                string name = pt.Name;
                if (name == "NetworkObject" || name == "NetworkIdentity" || name == "NetworkBehaviour")
                {
                    return false;
                }
                return true;
            }
            return false;
        }

        private void AddNamingIssue(
            List<AuditIssue> results,
            ScannedObjectEntry entry,
            NetComponentClassification cls,
            Type compType,
            MethodInfo method,
            string requiredSuffix)
        {
            results.Add(new AuditIssue
            {
                ruleId = RuleId,
                title = "NGO RPC Naming Convention",
                message = $"NGO RPC '{compType.Name}.{method.Name}' does not end with '{requiredSuffix}'.",
                recommendation = $"Rename '{method.Name}' to '{method.Name}{requiredSuffix}' to satisfy Unity NGO ILPP code generation requirements.",
                severity = AuditSeverity.Error,
                category = AuditCategory.Serialization,
                framework = cls.Framework,
                objectPath = entry.HierarchyPath,
                assetPath = entry.AssetPath,
                componentTypeName = compType.Name,
                memberName = method.Name,
                isPrefabAsset = entry.IsPrefabAsset,
                targetObject = entry.GameObject,
                componentType = compType
            });
        }
    }
}
