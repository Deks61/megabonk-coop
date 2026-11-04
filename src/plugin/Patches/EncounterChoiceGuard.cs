using Assets.Scripts.UI.InGame.Levelup;
using Assets.Scripts.UI.InGame.Rewards;
using HarmonyLib;
using OmniBonk.Helpers;

namespace OmniBonk.Patches
{
    /// <summary>
    /// Not session-gated on purpose: confirm-is-also-jump misfires in singleplayer too; the config entry is the off switch.
    /// <b>CONFIRMED: never patch the virtual <c>Open</c>/<c>ChooseOffer</c> overrides.</b> Under Il2CppInterop the
    /// original re-dispatches through the replaced vtable slot and recurses to a stack overflow.
    /// </summary>
    [HarmonyPatch(typeof(LevelupScreen))]
    internal static class LevelupScreenChoiceGuardPatches
    {
        /// <summary><b>UNVERIFIED:</b> that it runs on every level-up window when it becomes interactive. Fails toward an inert guard.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(LevelupScreen.ShowLevelupScreen))]
        public static void ShowLevelupScreen_Postfix() => EncounterInputGrace.Arm();

        // ChooseOffer is virtual and cannot be patched; the item pick is guarded via UpgradeButton below.

        [HarmonyPrefix]
        [HarmonyPatch(nameof(LevelupScreen.Banish))]
        public static bool Banish_Prefix() => !EncounterInputGrace.IsBlocking();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(LevelupScreen.Skip))]
        public static bool Skip_Prefix() => !EncounterInputGrace.IsBlocking();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(LevelupScreen.Leave))]
        public static bool Leave_Prefix() => !EncounterInputGrace.IsBlocking();
    }

    /// <summary>
    /// <c>OnClick</c> is virtual (same trap), so the non-virtual <c>SelectUpgrade</c> is guarded.
    /// <b>UNVERIFIED:</b> that every offer click goes through it, and that moai, shady guy and balance shrine reuse <c>UpgradeButton</c>.
    /// </summary>
    [HarmonyPatch(typeof(UpgradeButton))]
    internal static class UpgradeButtonChoiceGuardPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(UpgradeButton.SelectUpgrade))]
        public static bool SelectUpgrade_Prefix() => !EncounterInputGrace.IsBlocking();
    }

    [HarmonyPatch(typeof(ChestWindowUi))]
    internal static class ChestWindowChoiceGuardPatches
    {
        /// <summary><b>UNVERIFIED</b>, as <c>ShowLevelupScreen_Postfix</c>.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestWindowUi.OpeningFinished))]
        public static void OpeningFinished_Postfix() => EncounterInputGrace.Arm();

        // ChooseOffer is virtual; the chest's real commits are the buttons below.

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ChestWindowUi.TakeButton))]
        public static bool TakeButton_Prefix() => !EncounterInputGrace.IsBlocking();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ChestWindowUi.BanishButton))]
        public static bool BanishButton_Prefix() => !EncounterInputGrace.IsBlocking();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ChestWindowUi.DiscardButton))]
        public static bool DiscardButton_Prefix() => !EncounterInputGrace.IsBlocking();

        // OpenButton is not guarded: it commits nothing.
    }
}
