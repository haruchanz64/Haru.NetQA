using System.Collections.Generic;
using NetQAToolkit.Editor.Audit.Core;
using UnityEditor;
using UnityEngine;

namespace NetQAToolkit.Editor.Audit
{
    /// <summary>
    /// Optional Hierarchy Window badge overlay displaying NET / ERR / WARN / INFO pills
    /// next to networked GameObjects in the Unity Hierarchy.
    /// </summary>
    [InitializeOnLoad]
    public static class NetAuditHierarchyOverlay
    {
        private const string PrefKey = "NetQAToolkit.HierarchyBadgesEnabled";
        private const string ToggleBadgesMenuPath = "Tools/HaruChanZ64/Networking/NetQAToolkit/Toggle Hierarchy Badges";

        private static readonly Dictionary<GameObject, AuditSeverity> IssueSeverityByObject = new Dictionary<GameObject, AuditSeverity>();
        private static GUIStyle _badgeStyle;

        /// <summary>
        /// Gets or sets whether Hierarchy status badges (<c>NET</c>, <c>INFO</c>, <c>WARN</c>, <c>ERR</c>) are drawn.
        /// Persisted in <see cref="EditorPrefs"/> (defaults to <c>true</c>) and triggers a Hierarchy repaint on change.
        /// </summary>
        public static bool IsEnabled
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set
            {
                EditorPrefs.SetBool(PrefKey, value);
                EditorApplication.RepaintHierarchyWindow();
            }
        }

        static NetAuditHierarchyOverlay()
        {
#if UNITY_6000_3_OR_NEWER
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyItemByEntityIdGUI;
#else
            EditorApplication.hierarchyWindowItemOnGUI += OnHierarchyItemGUI;
#endif
        }

        /// <summary>
        /// Menu command that toggles <see cref="IsEnabled"/> to show or hide Hierarchy badges.
        /// </summary>
        [MenuItem(ToggleBadgesMenuPath, false, 141)]
        public static void ToggleBadges()
        {
            IsEnabled = !IsEnabled;
        }

        /// <summary>
        /// Synchronizes the Unity menu checkmark state with <see cref="IsEnabled"/>.
        /// </summary>
        [MenuItem(ToggleBadgesMenuPath, true)]
        private static bool ToggleBadgesValidate()
        {
            Menu.SetChecked(ToggleBadgesMenuPath, IsEnabled);
            return true;
        }

        /// <summary>
        /// Updates cached per-GameObject highest severity from <paramref name="report"/> and repaints the Hierarchy window.
        /// </summary>
        public static void ApplyReport(AuditReport report)
        {
            IssueSeverityByObject.Clear();
            if (report == null) return;

            for (int i = 0; i < report.issues.Count; i++)
            {
                var issue = report.issues[i];
                if (issue.targetObject is GameObject go && go != null)
                {
                    if (!IssueSeverityByObject.TryGetValue(go, out AuditSeverity current) || issue.severity > current)
                    {
                        IssueSeverityByObject[go] = issue.severity;
                    }
                }
            }

            EditorApplication.RepaintHierarchyWindow();
        }

#if UNITY_6000_3_OR_NEWER
        private static void OnHierarchyItemByEntityIdGUI(EntityId entityId, Rect selectionRect)
        {
            if (!IsEnabled) return;
            var obj = EditorUtility.EntityIdToObject(entityId) as GameObject;
            DrawBadgeForObject(obj, selectionRect);
        }
#else
        private static void OnHierarchyItemGUI(int instanceID, Rect selectionRect)
        {
            if (!IsEnabled) return;
            var obj = EditorUtility.InstanceIDToObject(instanceID) as GameObject;
            DrawBadgeForObject(obj, selectionRect);
        }
#endif

        private static void DrawBadgeForObject(GameObject obj, Rect selectionRect)
        {
            if (obj == null) return;

            bool hasIssue = IssueSeverityByObject.TryGetValue(obj, out AuditSeverity severity);
            bool hasNetComp = false;

            if (!hasIssue)
            {
                var comps = obj.GetComponents<Component>();
                for (int i = 0; i < comps.Length; i++)
                {
                    if (NetcodeTypeClassifier.Classify(comps[i]).IsNetworked)
                    {
                        hasNetComp = true;
                        break;
                    }
                }
            }

            if (!hasIssue && !hasNetComp) return;

            EnsureStyle();

            string label;
            Color bg;
            if (hasIssue)
            {
                switch (severity)
                {
                    case AuditSeverity.Error:
                        label = "ERR";
                        bg = new Color(0.85f, 0.22f, 0.22f, 0.92f);
                        break;
                    case AuditSeverity.Warning:
                        label = "WARN";
                        bg = new Color(0.88f, 0.62f, 0.14f, 0.92f);
                        break;
                    default:
                        label = "INFO";
                        bg = new Color(0.24f, 0.58f, 0.88f, 0.92f);
                        break;
                }
            }
            else
            {
                label = "NET";
                bg = new Color(0.20f, 0.62f, 0.45f, 0.85f);
            }

            float width = label.Length * 7.5f + 10f;
            var badgeRect = new Rect(selectionRect.xMax - width - 4f, selectionRect.y + 1f, width, selectionRect.height - 2f);
            EditorGUI.DrawRect(badgeRect, bg);
            GUI.Label(badgeRect, label, _badgeStyle);
        }

        private static void EnsureStyle()
        {
            if (_badgeStyle == null)
            {
                _badgeStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.white },
                    fontSize = 9
                };
            }
        }
    }
}
