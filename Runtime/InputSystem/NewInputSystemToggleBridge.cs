using NetQAToolkit.Simulation.Components;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NetQAToolkit.InputSystemBridge
{
    /// <summary>
    /// Automatically wires Unity's New Input System (F8) to NetSimHudOverlay when com.unity.inputsystem is installed.
    /// </summary>
    internal static class NewInputSystemToggleBridge
    {
        /// <summary>
        /// Registers the New Input System F8 key check on <see cref="NetSimHudOverlay.TogglePressedHook"/>
        /// immediately after assemblies load.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Register()
        {
            NetSimHudOverlay.TogglePressedHook = () =>
            {
                var kb = Keyboard.current;
                return kb != null && kb.f8Key.wasPressedThisFrame;
            };
        }
    }
}
