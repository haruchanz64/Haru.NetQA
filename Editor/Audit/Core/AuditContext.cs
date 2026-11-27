using System;
using System.Collections.Generic;
using NetQAToolkit.Attributes;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NetQAToolkit.Editor.Audit.Core
{
    /// <summary>
    /// Snapshot metadata for a single scanned <see cref="UnityEngine.GameObject"/> and its classified networking components.
    /// </summary>
    public sealed class ScannedObjectEntry
    {
        /// <summary>Scanned scene or prefab GameObject.</summary>
        public GameObject GameObject;

        /// <summary>Full transform path from the hierarchy root to <see cref="GameObject"/>.</summary>
        public string HierarchyPath;

        /// <summary>Scene or prefab asset path, or empty string for in-memory test objects.</summary>
        public string AssetPath;

        /// <summary><c>true</c> when this object came from a project prefab asset; <c>false</c> for scene or in-memory objects.</summary>
        public bool IsPrefabAsset;

        /// <summary>All components on <see cref="GameObject"/> that classified as networked, paired with their classification.</summary>
        public List<(Component Component, NetComponentClassification Classification)> NetworkComponents =
            new List<(Component, NetComponentClassification)>();
    }

    /// <summary>
    /// Collected snapshot of scenes, prefabs, registered network prefabs, and classified components
    /// shared across all INetAuditRule evaluations in a single scan pass.
    /// </summary>
    public sealed class AuditContext
    {
        /// <summary>Gets the scan configuration options used to build and evaluate this context.</summary>
        public AuditOptions Options { get; }

        /// <summary>Gets every GameObject traversed in the current scan scope.</summary>
        public List<ScannedObjectEntry> AllObjects { get; } = new List<ScannedObjectEntry>();

        /// <summary>Gets entries containing a component classified as <see cref="NetAuditRole.NetworkIdentity"/>.</summary>
        public List<ScannedObjectEntry> NetworkObjects { get; } = new List<ScannedObjectEntry>();

        /// <summary>Gets entries containing a <see cref="NetAuditRole.NetworkBehaviour"/> or <see cref="NetAuditRole.NetworkTransform"/> component.</summary>
        public List<ScannedObjectEntry> NetworkBehaviours { get; } = new List<ScannedObjectEntry>();

        /// <summary>Gets entries containing a component classified as <see cref="NetAuditRole.NetworkManager"/>.</summary>
        public List<ScannedObjectEntry> NetworkManagers { get; } = new List<ScannedObjectEntry>();

        /// <summary>Gets entries containing a component classified as <see cref="NetAuditRole.NetworkTransform"/>.</summary>
        public List<ScannedObjectEntry> NetworkTransforms { get; } = new List<ScannedObjectEntry>();

        /// <summary>
        /// Asset paths of prefabs registered in any NetworkManager or NetworkPrefabsList asset.
        /// </summary>
        public HashSet<string> RegisteredPrefabAssetPaths { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Prefab root entries discovered that contain a NetworkObject / NetworkIdentity on the root GameObject.
        /// </summary>
        public List<ScannedObjectEntry> NetworkPrefabRoots { get; } = new List<ScannedObjectEntry>();

        /// <summary>Gets or sets the total number of prefab assets loaded during project prefab collection.</summary>
        public int ScannedPrefabCount { get; set; }

        /// <summary>
        /// Initializes an empty audit context with the provided options.
        /// </summary>
        public AuditContext(AuditOptions options)
        {
            Options = options ?? new AuditOptions();
        }

        /// <summary>
        /// Collects scenes, prefab assets, and registered spawnable prefab paths according to <paramref name="options"/>.
        /// </summary>
        public static AuditContext BuildFromScope(AuditOptions options)
        {
            var ctx = new AuditContext(options);

            ctx.CollectRegisteredPrefabsFromAssets();

            if (options.scope == AuditScanScope.ActiveScene)
            {
                ctx.CollectScene(SceneManager.GetActiveScene());
            }
            else if (options.scope == AuditScanScope.OpenScenes || options.scope == AuditScanScope.FullProject)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (scene.isLoaded)
                    {
                        ctx.CollectScene(scene);
                    }
                }
            }

            if (options.scope == AuditScanScope.ProjectPrefabs || options.scope == AuditScanScope.FullProject)
            {
                ctx.CollectProjectPrefabs(options.includeSamplesAndPackages);
            }

            return ctx;
        }

        /// <summary>
        /// Builds an AuditContext directly from in-memory GameObjects (ideal for unit tests).
        /// </summary>
        public static AuditContext BuildFromObjects(IEnumerable<GameObject> roots, AuditOptions options = null)
        {
            var ctx = new AuditContext(options);
            if (roots != null)
            {
                foreach (var root in roots)
                {
                    if (root != null)
                    {
                        ctx.CollectHierarchy(root, string.Empty, isPrefabAsset: false);
                    }
                }
            }
            return ctx;
        }

        private void CollectScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                CollectHierarchy(roots[i], scene.path, isPrefabAsset: false);
            }
        }

        private void CollectProjectPrefabs(bool includePackages)
        {
            string[] searchFolders = includePackages ? null : new[] { "Assets" };
            string[] guids = searchFolders != null
                ? AssetDatabase.FindAssets("t:Prefab", searchFolders)
                : AssetDatabase.FindAssets("t:Prefab");

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                ScannedPrefabCount++;
                CollectHierarchy(prefab, path, isPrefabAsset: true);
            }
        }

        private void CollectHierarchy(GameObject root, string assetPath, bool isPrefabAsset)
        {
            var transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                var go = transforms[i].gameObject;
                var entry = new ScannedObjectEntry
                {
                    GameObject = go,
                    HierarchyPath = NetcodeTypeClassifier.GetHierarchyPath(go.transform),
                    AssetPath = assetPath,
                    IsPrefabAsset = isPrefabAsset
                };

                bool hasIdentity = false;
                bool hasBehaviour = false;
                bool hasManager = false;
                bool hasTransform = false;

                var components = go.GetComponents<Component>();
                for (int c = 0; c < components.Length; c++)
                {
                    var comp = components[c];
                    if (comp == null) continue;

                    var cls = NetcodeTypeClassifier.Classify(comp);
                    if (!cls.IsNetworked) continue;

                    entry.NetworkComponents.Add((comp, cls));

                    switch (cls.Role)
                    {
                        case NetAuditRole.NetworkIdentity:
                            hasIdentity = true;
                            break;
                        case NetAuditRole.NetworkBehaviour:
                            hasBehaviour = true;
                            break;
                        case NetAuditRole.NetworkManager:
                            hasManager = true;
                            CollectRegisteredPrefabsFromComponent(comp);
                            break;
                        case NetAuditRole.NetworkTransform:
                            hasTransform = true;
                            hasBehaviour = true;
                            break;
                    }
                }

                AllObjects.Add(entry);
                if (hasIdentity)
                {
                    NetworkObjects.Add(entry);
                    if (isPrefabAsset && go == root)
                    {
                        NetworkPrefabRoots.Add(entry);
                    }
                }

                if (hasBehaviour) NetworkBehaviours.Add(entry);
                if (hasManager) NetworkManagers.Add(entry);
                if (hasTransform) NetworkTransforms.Add(entry);
            }
        }

        private void CollectRegisteredPrefabsFromAssets()
        {
            string[] guids = AssetDatabase.FindAssets("t:ScriptableObject", new[] { "Assets" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (asset == null) continue;

                string typeName = asset.GetType().Name;
                if (typeName.IndexOf("NetworkPrefabs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("PrefabObjects", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    CollectPrefabReferencesFromSerializedObject(new SerializedObject(asset));
                }
            }
        }

        private void CollectRegisteredPrefabsFromComponent(Component manager)
        {
            if (manager == null) return;
            CollectPrefabReferencesFromSerializedObject(new SerializedObject(manager));
        }

        private void CollectPrefabReferencesFromSerializedObject(SerializedObject so)
        {
            if (so == null) return;
            var prop = so.GetIterator();
            bool enterChildren = true;
            while (prop.NextVisible(enterChildren))
            {
                enterChildren = true;
                if (prop.propertyType == SerializedPropertyType.ObjectReference && prop.objectReferenceValue != null)
                {
                    if (prop.objectReferenceValue is GameObject go)
                    {
                        string assetPath = AssetDatabase.GetAssetPath(go);
                        if (!string.IsNullOrEmpty(assetPath))
                        {
                            RegisteredPrefabAssetPaths.Add(assetPath);
                        }
                    }
                    else if (prop.objectReferenceValue is Component comp)
                    {
                        string assetPath = AssetDatabase.GetAssetPath(comp.gameObject);
                        if (!string.IsNullOrEmpty(assetPath))
                        {
                            RegisteredPrefabAssetPaths.Add(assetPath);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Walks upward from <paramref name="go"/> through its ancestor transforms to check for a <see cref="NetAuditRole.NetworkIdentity"/> component.
        /// </summary>
        public bool HasNetworkIdentityInHierarchy(GameObject go)
        {
            if (go == null) return false;
            Transform cur = go.transform;
            while (cur != null)
            {
                var comps = cur.GetComponents<Component>();
                for (int i = 0; i < comps.Length; i++)
                {
                    if (NetcodeTypeClassifier.Classify(comps[i]).Role == NetAuditRole.NetworkIdentity)
                    {
                        return true;
                    }
                }
                cur = cur.parent;
            }
            return false;
        }
    }
}
