using NetQAToolkit.Editor.UI;
using NetQAToolkit.Simulation.Core;
using UnityEditor;
using UnityEngine;

namespace NetQAToolkit.Editor.Simulation
{
    /// <summary>
    /// Custom Inspector for <see cref="NetworkImpairmentProfile"/> showing computed effective packet loss
    /// and a quick action to load the profile directly into the <see cref="NetQAWorkbenchWindow"/> Simulator tab.
    /// </summary>
    [CustomEditor(typeof(NetworkImpairmentProfile))]
    public sealed class NetworkImpairmentProfileEditor : UnityEditor.Editor
    {
        /// <summary>
        /// Draws the default profile Inspector followed by an effective-loss summary box and workbench load button.
        /// </summary>
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var profile = (NetworkImpairmentProfile)target;
            EditorGUILayout.Space(8f);
            EditorGUILayout.HelpBox(
                $"Effective Packet Loss: {profile.settings.GetEffectiveLossPercent():F2}%  |  " +
                $"One-Way Latency: {profile.settings.oneWayLatencyMs:F1} ms (±{profile.settings.jitterMs:F1} ms)",
                MessageType.Info);

            if (GUILayout.Button("Load Into NetQA Workbench Simulator", GUILayout.Height(26f)))
            {
                NetQAWorkbenchWindow.LoadProfileIntoWorkbench(profile);
            }
        }
    }
}
