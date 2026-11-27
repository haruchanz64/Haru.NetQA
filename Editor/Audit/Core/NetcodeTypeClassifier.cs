using System;
using System.Reflection;
using NetQAToolkit.Attributes;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit.Core
{
    /// <summary>
    /// Immutable classification result pairing a detected <see cref="NetcodeFramework"/> with a <see cref="NetAuditRole"/>.
    /// </summary>
    public readonly struct NetComponentClassification
    {
        /// <summary>Detected networking framework for the classified component.</summary>
        public readonly NetcodeFramework Framework;

        /// <summary>Assigned multiplayer audit role, or <see cref="NetAuditRole.Auto"/> if not networked.</summary>
        public readonly NetAuditRole Role;

        /// <summary>
        /// Gets a value indicating whether the component is recognized as a networked component.
        /// </summary>
        public bool IsNetworked => Role != NetAuditRole.Auto;

        /// <summary>
        /// Initializes a new classification value with the given framework and audit role.
        /// </summary>
        public NetComponentClassification(NetcodeFramework framework, NetAuditRole role)
        {
            Framework = framework;
            Role = role;
        }
    }

    /// <summary>
    /// Zero-dependency reflection classifier that recognizes Unity NGO, Mirror, FishNet,
    /// and custom [NetAuditTracked] networking types without requiring hard assembly references.
    /// </summary>
    public static class NetcodeTypeClassifier
    {
        /// <summary>
        /// Classifies a live Unity component instance by inspecting its runtime type.
        /// </summary>
        public static NetComponentClassification Classify(Component component)
        {
            return component == null ? default : Classify(component.GetType());
        }

        /// <summary>
        /// Classifies a component CLR <see cref="Type"/> by checking <see cref="NetAuditTrackedAttribute"/> first,
        /// then walking the inheritance chain for NGO, Mirror, and FishNet base types.
        /// </summary>
        public static NetComponentClassification Classify(Type type)
        {
            if (type == null || !typeof(Component).IsAssignableFrom(type))
            {
                return default;
            }

            // Explicit custom attribute from NetQAToolkit.Attributes takes precedence
            var trackedAttr = type.GetCustomAttribute<NetAuditTrackedAttribute>(inherit: true);
            if (trackedAttr != null)
            {
                return new NetComponentClassification(NetcodeFramework.Custom, trackedAttr.Role);
            }

            for (Type cur = type; cur != null && cur != typeof(MonoBehaviour) && cur != typeof(Component); cur = cur.BaseType)
            {
                string ns = cur.Namespace ?? string.Empty;
                string name = cur.Name;

                // Unity Netcode for GameObjects (NGO)
                if (ns.StartsWith("Unity.Netcode", StringComparison.Ordinal))
                {
                    if (name == "NetworkObject") return new NetComponentClassification(NetcodeFramework.NGO, NetAuditRole.NetworkIdentity);
                    if (name == "NetworkManager") return new NetComponentClassification(NetcodeFramework.NGO, NetAuditRole.NetworkManager);
                    if (name.Contains("NetworkTransform")) return new NetComponentClassification(NetcodeFramework.NGO, NetAuditRole.NetworkTransform);
                    if (name == "NetworkBehaviour") return new NetComponentClassification(NetcodeFramework.NGO, NetAuditRole.NetworkBehaviour);
                }

                // Mirror
                if (ns.StartsWith("Mirror", StringComparison.Ordinal))
                {
                    if (name == "NetworkIdentity") return new NetComponentClassification(NetcodeFramework.Mirror, NetAuditRole.NetworkIdentity);
                    if (name == "NetworkManager") return new NetComponentClassification(NetcodeFramework.Mirror, NetAuditRole.NetworkManager);
                    if (name.Contains("NetworkTransform")) return new NetComponentClassification(NetcodeFramework.Mirror, NetAuditRole.NetworkTransform);
                    if (name == "NetworkBehaviour") return new NetComponentClassification(NetcodeFramework.Mirror, NetAuditRole.NetworkBehaviour);
                }

                // FishNet
                if (ns.StartsWith("FishNet", StringComparison.Ordinal))
                {
                    if (name == "NetworkObject") return new NetComponentClassification(NetcodeFramework.FishNet, NetAuditRole.NetworkIdentity);
                    if (name == "NetworkManager") return new NetComponentClassification(NetcodeFramework.FishNet, NetAuditRole.NetworkManager);
                    if (name.Contains("NetworkTransform")) return new NetComponentClassification(NetcodeFramework.FishNet, NetAuditRole.NetworkTransform);
                    if (name == "NetworkBehaviour") return new NetComponentClassification(NetcodeFramework.FishNet, NetAuditRole.NetworkBehaviour);
                }
            }

            return default;
        }

        /// <summary>
        /// Checks whether a type, method, or field suppresses <paramref name="ruleId"/> via <see cref="NetAuditIgnoreAttribute"/>.
        /// </summary>
        public static bool IsIgnored(MemberInfo member, string ruleId)
        {
            if (member == null) return false;
            var attrs = member.GetCustomAttributes<NetAuditIgnoreAttribute>(inherit: true);
            foreach (var attr in attrs)
            {
                if (attr.RuleId == "*" || string.Equals(attr.RuleId, ruleId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Determines whether a reflected field represents a network-synchronized variable or collection across NGO, Mirror, or FishNet.
        /// </summary>
        public static bool IsSyncField(FieldInfo field)
        {
            if (field == null) return false;

            string typeName = field.FieldType.Name;
            if (typeName.StartsWith("NetworkVariable", StringComparison.Ordinal) ||
                typeName.StartsWith("NetworkList", StringComparison.Ordinal) ||
                typeName.StartsWith("SyncVar", StringComparison.Ordinal) ||
                typeName.StartsWith("SyncList", StringComparison.Ordinal) ||
                typeName.StartsWith("SyncDictionary", StringComparison.Ordinal) ||
                typeName.StartsWith("SyncHashSet", StringComparison.Ordinal))
            {
                return true;
            }

            foreach (var attr in field.GetCustomAttributes(true))
            {
                string attrName = attr.GetType().Name;
                if (attrName == "SyncVarAttribute" || attrName == "SyncVar")
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Attempts to locate a recognized RPC attribute (<c>ServerRpc</c>, <c>ClientRpc</c>, <c>Rpc</c>,
        /// <c>Command</c>, <c>TargetRpc</c>, or <c>ObserversRpc</c>) on <paramref name="method"/>.
        /// </summary>
        public static bool TryGetRpcAttribute(MethodInfo method, out Attribute rpcAttribute, out string rpcKind)
        {
            rpcAttribute = null;
            rpcKind = null;
            if (method == null) return false;

            foreach (object obj in method.GetCustomAttributes(true))
            {
                if (!(obj is Attribute attr)) continue;
                string name = attr.GetType().Name;
                if (name == "ServerRpcAttribute" ||
                    name == "ClientRpcAttribute" ||
                    name == "RpcAttribute" ||
                    name == "CommandAttribute" ||
                    name == "TargetRpcAttribute" ||
                    name == "ObserversRpcAttribute")
                {
                    rpcAttribute = attr;
                    rpcKind = name.Replace("Attribute", string.Empty);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Builds a slash-delimited hierarchy path from the root transform down to <paramref name="t"/>.
        /// </summary>
        public static string GetHierarchyPath(Transform t)
        {
            if (t == null) return string.Empty;
            string path = t.name;
            while (t.parent != null)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }
    }
}
