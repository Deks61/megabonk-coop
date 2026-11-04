using OmniBonk.Configuration;
using UnityEngine;

namespace OmniBonk.Helpers
{
    /// <summary>
    /// Swallows reward choices briefly after a window opens, so a controller jump press (same button
    /// as confirm) cannot pick a reward in a window another player opened. Unscaled time: the game is paused.
    /// </summary>
    internal static class EncounterInputGrace
    {
        /// <summary>Caps the hold extension so a stuck input cannot lock the player out.</summary>
        private const float HoldCapSeconds = 1.5f;

        private static float armedAt = -999f;
        private static bool wasHeldOnOpen;
        private static bool holdCheckAvailable = true;
        private static bool loggedBinding;
        private static volatile bool runtimeReady;

        /// <summary>
        /// Set once <c>Harmony.PatchAll()</c> returns. These patches can be entered during patching via
        /// BepInEx's runtime-invoke hook, where an IL2CPP call recursed into a stack overflow.
        /// </summary>
        internal static void MarkRuntimeReady() => runtimeReady = true;

        /// <summary>Re-entry latch against recursing through our own IL2CPP calls; thread-static.</summary>
        [System.ThreadStatic]
        private static bool reentered;

        internal static void Arm()
        {
            if (!runtimeReady || reentered)
            {
                return;
            }

            // Idempotent per window: arming hooks fire repeatedly, and re-arming would never expire.
            if (Time.unscaledTime - armedAt < HoldCapSeconds)
            {
                return;
            }

            reentered = true;
            try
            {
                ArmCore();
            }
            finally
            {
                reentered = false;
            }
        }

        private static void ArmCore()
        {
            armedAt = Time.unscaledTime;
            wasHeldOnOpen = IsSubmitHeld();

            if (wasHeldOnOpen && !loggedBinding)
            {
                loggedBinding = true;
                Plugin.Log.LogInfo(
                    "[input] A reward window opened with the confirm action already held - the " +
                    "carry-over press guard is doing its job. Holding the choice until release " +
                    $"(capped at {HoldCapSeconds:F1}s).");
            }
        }

        internal static bool IsBlocking()
        {
            // Before anything that could touch IL2CPP. See MarkRuntimeReady.
            if (!runtimeReady || reentered)
            {
                return false;
            }

            reentered = true;
            try
            {
                return IsBlockingCore();
            }
            finally
            {
                reentered = false;
            }
        }

        private static bool IsBlockingCore()
        {
            var grace = ModConfig.EncounterInputGraceSeconds?.Value ?? 0f;
            if (grace <= 0f)
            {
                return false;
            }

            var elapsed = Time.unscaledTime - armedAt;

            if (elapsed < grace)
            {
                return true;
            }

            // Still held since before the window opened: not a choice.
            return wasHeldOnOpen && elapsed < HoldCapSeconds && IsSubmitHeld();
        }

        private static bool IsSubmitHeld()
        {
            if (!holdCheckAvailable)
            {
                return false;
            }

            try
            {
                var submit = MyInputManager.UISubmit;
                return !string.IsNullOrEmpty(submit) && MyInputManager.GetButton(submit);
            }
            catch (System.Exception ex)
            {
                // Never retried; degrade to the time window.
                holdCheckAvailable = false;
                Plugin.Log.LogWarning(
                    $"[input] Cannot read the confirm action ({ex.GetType().Name}); falling back to " +
                    "the time window only for the rest of this process.");
                return false;
            }
        }

        internal static void Reset()
        {
            armedAt = -999f;
            wasHeldOnOpen = false;
        }
    }
}
