using System;
using System.Collections.Generic;
using UnityEngine;

namespace NetQAToolkit.Simulation.Core
{
    /// <summary>
    /// Defines a single timed stage within a <see cref="ChaosTimeline"/>, pairing a duration
    /// with the impairment settings active during that stage.
    /// </summary>
    [Serializable]
    public class ChaosPhase
    {
        /// <summary>Display name identifying this phase in the Editor workbench and logs.</summary>
        public string phaseName = "Normal";
        /// <summary>Duration of the phase in seconds (minimum 0.5 s in the Inspector, clamped to 0.1 s at runtime).</summary>
        [Min(0.5f)] public float durationSeconds = 5f;
        /// <summary>Network impairment configuration applied while this phase is active.</summary>
        public NetworkImpairmentSettings settings = NetworkImpairmentSettings.GoodWifi;
    }

    /// <summary>
    /// Time-based scripted impairment runner for automated resilience testing and classroom demos.
    /// </summary>
    [Serializable]
    public sealed class ChaosTimeline
    {
        /// <summary>Whether the timeline wraps back to phase 0 after the final phase completes.</summary>
        public bool loop = true;
        /// <summary>Ordered sequence of impairment phases executed while the timeline is running.</summary>
        public List<ChaosPhase> phases = new List<ChaosPhase>();

        /// <summary>Gets whether the timeline is currently advancing.</summary>
        public bool IsRunning { get; private set; }
        /// <summary>Gets the zero-based index of the active phase, or -1 when stopped.</summary>
        public int CurrentPhaseIndex { get; private set; } = -1;
        /// <summary>Gets elapsed seconds spent inside the currently active phase.</summary>
        public float PhaseElapsedSeconds { get; private set; }
        /// <summary>Gets total elapsed seconds since <see cref="Start"/> was called.</summary>
        public float TotalElapsedSeconds { get; private set; }

        /// <summary>Gets the currently active <see cref="ChaosPhase"/>, or <c>null</c> if stopped or out of range.</summary>
        public ChaosPhase CurrentPhase =>
            CurrentPhaseIndex >= 0 && CurrentPhaseIndex < phases.Count
                ? phases[CurrentPhaseIndex]
                : null;

        /// <summary>Raised whenever the timeline enters a new phase, passing the phase index and phase definition.</summary>
        public event Action<int, ChaosPhase> OnPhaseChanged;

        /// <summary>
        /// Creates a four-stage looping demo timeline cycling through baseline Wi-Fi, 3G burst loss,
        /// a 3-second blackout, and 4G recovery.
        /// </summary>
        public static ChaosTimeline CreateDefaultDemoTimeline()
        {
            return new ChaosTimeline
            {
                loop = true,
                phases = new List<ChaosPhase>
                {
                    new ChaosPhase
                    {
                        phaseName = "Baseline Wi-Fi",
                        durationSeconds = 8f,
                        settings = NetworkImpairmentSettings.GoodWifi
                    },
                    new ChaosPhase
                    {
                        phaseName = "Lag Spike & Burst Loss",
                        durationSeconds = 6f,
                        settings = NetworkImpairmentSettings.Mobile3G
                    },
                    new ChaosPhase
                    {
                        phaseName = "3s Elevator Blackout",
                        durationSeconds = 3f,
                        settings = NetworkImpairmentSettings.TotalBlackout
                    },
                    new ChaosPhase
                    {
                        phaseName = "Recovery (4G)",
                        durationSeconds = 6f,
                        settings = NetworkImpairmentSettings.Mobile4G
                    }
                }
            };
        }

        /// <summary>
        /// Starts execution from phase 0, resetting elapsed timers and invoking <see cref="OnPhaseChanged"/>.
        /// </summary>
        public void Start()
        {
            if (phases == null || phases.Count == 0)
            {
                IsRunning = false;
                CurrentPhaseIndex = -1;
                return;
            }

            IsRunning = true;
            CurrentPhaseIndex = 0;
            PhaseElapsedSeconds = 0f;
            TotalElapsedSeconds = 0f;
            OnPhaseChanged?.Invoke(CurrentPhaseIndex, phases[0]);
        }

        /// <summary>
        /// Stops the timeline and clears the active phase index and phase elapsed timer.
        /// </summary>
        public void Stop()
        {
            IsRunning = false;
            CurrentPhaseIndex = -1;
            PhaseElapsedSeconds = 0f;
        }

        /// <summary>
        /// Stops the timeline and resets all elapsed timers back to zero.
        /// </summary>
        public void Reset()
        {
            IsRunning = false;
            CurrentPhaseIndex = -1;
            PhaseElapsedSeconds = 0f;
            TotalElapsedSeconds = 0f;
        }

        /// <summary>
        /// Advances the timeline by <paramref name="deltaSeconds"/> and transitions across any completed phases.
        /// </summary>
        public bool Tick(float deltaSeconds, out NetworkImpairmentSettings activeSettings)
        {
            activeSettings = default;
            if (!IsRunning || phases == null || phases.Count == 0 || CurrentPhaseIndex < 0)
            {
                return false;
            }

            float dt = Math.Max(0f, deltaSeconds);
            PhaseElapsedSeconds += dt;
            TotalElapsedSeconds += dt;

            bool changed = false;
            while (IsRunning && CurrentPhaseIndex < phases.Count)
            {
                float phaseDuration = Math.Max(0.1f, phases[CurrentPhaseIndex].durationSeconds);
                if (PhaseElapsedSeconds < phaseDuration)
                {
                    break;
                }

                PhaseElapsedSeconds -= phaseDuration;
                int next = CurrentPhaseIndex + 1;
                if (next >= phases.Count)
                {
                    if (loop)
                    {
                        next = 0;
                    }
                    else
                    {
                        IsRunning = false;
                        CurrentPhaseIndex = -1;
                        return false;
                    }
                }

                CurrentPhaseIndex = next;
                changed = true;
                OnPhaseChanged?.Invoke(CurrentPhaseIndex, phases[CurrentPhaseIndex]);
            }

            if (IsRunning && CurrentPhaseIndex >= 0 && CurrentPhaseIndex < phases.Count)
            {
                activeSettings = phases[CurrentPhaseIndex].settings;
            }

            return changed;
        }
    }
}
