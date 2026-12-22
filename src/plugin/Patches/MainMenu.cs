using HarmonyLib;
using OmniBonk.Common;
using OmniBonk.Configuration;
using OmniBonk.Scripts.Button;
using OmniBonk.Scripts.Modal;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(MainMenu))]
    internal static class MainMenuPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetRequiredService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetRequiredService<IPlayerManagerService>();
        private static readonly IChangelogService changelogService = Plugin.Services.GetRequiredService<IChangelogService>();
        private static readonly ISaveSlotService saveSlotService = Plugin.Services.GetRequiredService<ISaveSlotService>();

        private static bool hasCheckedChangelog = false;
        private static CustomButton saveSlotsButton;

        [HarmonyPostfix]
        [HarmonyPatch(nameof(MainMenu.Start))]
        public static void Start_Postfix(MainMenu __instance)
        {
            var playBtn = __instance.btnPlay;

            var go = UnityEngine.Object.Instantiate(playBtn.gameObject);

            // See Helpers/ButtonStyle: otherwise every hover throws.
            var style = OmniBonk.Helpers.ButtonStyle.CaptureAndRemove(go);

            UnityEngine.UI.Button button = go.GetComponentInChildren<UnityEngine.UI.Button>();
            if (button != null)
            {
                button.onClick = new();
            }

            var customButton = go.AddComponent<PlayTogetherButton>();
            style.ApplyTo(customButton);
            customButton.SetMainMenu(__instance);

            var textWrapper = go.GetComponent<ButtonTextWrapper>();
            textWrapper.t_text.text = OmniBonk.Helpers.ModVersionLabel.Name;

            var version = new UnityEngine.GameObject("VersionText");
            version.transform.SetParent(textWrapper.t_text.transform);
            version.transform.localPosition = new UnityEngine.Vector3(0, -35, 0);
            version.transform.localScale = UnityEngine.Vector3.one;

            var tmpText = textWrapper.t_text;
            var versionTmp = version.AddComponent<TMPro.TextMeshProUGUI>();
            versionTmp.font = tmpText.font;
            versionTmp.fontSize = tmpText.fontSize * 0.45f;
            versionTmp.alignment = tmpText.alignment;
            versionTmp.color = tmpText.color;


            var menuColumn = playBtn.transform.parent;
            saveSlotsButton = CreateSaveSlotsButton(playBtn, menuColumn);
            AddSpacerAbove(menuColumn, go.transform, playBtn.transform);
            go.transform.SetParent(menuColumn);

            Plugin.Instance.PlayTogetherButton = customButton;
            Plugin.Instance.SetMainMenu(__instance);
            saveSlotService.NotifyMainMenuStarted();
            RefreshSaveSlotsButtonLabel();

            if (!hasCheckedChangelog)
            {
                hasCheckedChangelog = true;

                // Fresh install (empty PreviousVersion: newest entry only) or a new version since the
                // changelog was last closed, which records the version.
                if (ModConfig.PreviousVersion.Value != MyPluginInfo.PLUGIN_VERSION)
                {
                    Plugin.Log.LogInfo($"Showing the changelog (last seen: {(string.IsNullOrEmpty(ModConfig.PreviousVersion.Value) ? "none" : ModConfig.PreviousVersion.Value)}).");
                    ModConfig.ShowChangelog.Value = true;
                    ModConfig.Save();
                }

                bool shouldShow = changelogService.ShouldShowChangelog();

                if (shouldShow)
                {
                    ShowChangelogModal();
                }
            }
        }

        /// <summary><c>SetParent</c> keeps world scale, so the clone is ~1.5x its rect (kept on purpose); the spacer absorbs the overhang.</summary>
        private static void AddSpacerAbove(UnityEngine.Transform menuColumn, UnityEngine.Transform button, UnityEngine.Transform reference)
        {
            var columnScale = menuColumn.lossyScale.y;
            var scaleRatio = columnScale > 0f ? button.lossyScale.y / columnScale / reference.localScale.y : 1f;

            var rect = button.GetComponent<UnityEngine.RectTransform>();
            var height = rect != null ? rect.rect.height : 0f;
            var pivotFromTop = rect != null ? 1f - rect.pivot.y : 0.5f;
            var overhang = (scaleRatio - 1f) * height * pivotFromTop;

            if (overhang <= 0.5f)
            {
                return;
            }

            var spacer = new UnityEngine.GameObject("OmniBonkSpacer");
            var spacerRect = spacer.AddComponent<UnityEngine.RectTransform>();
            spacer.transform.SetParent(menuColumn, false);
            spacerRect.sizeDelta = new UnityEngine.Vector2(0f, overhang);

            var element = spacer.AddComponent<UnityEngine.UI.LayoutElement>();
            element.minHeight = overhang;
            element.preferredHeight = overhang;
            element.flexibleHeight = 0f;
        }

        private static void ShowChangelogModal()
        {
            Task.Run(async () =>
            {
                try
                {
                    var previousVersion = Configuration.ModConfig.PreviousVersion.Value;
                    var currentVersion = MyPluginInfo.PLUGIN_VERSION;

                    Plugin.Log.LogInfo($"Fetching changelog for versions: {previousVersion} -> {currentVersion}");

                    var changelog = await changelogService.LoadChangelogAsync();
                    if (changelog == null || changelog.Count == 0)
                    {
                        Plugin.Log.LogInfo("No changelog data available");
                        changelogService.MarkChangelogAsShown();
                        return;
                    }

                    var changes = changelogService.GetChangesBetweenVersions(changelog, previousVersion, currentVersion);
                    if (changes == null || changes.Count == 0)
                    {
                        Plugin.Log.LogInfo("No changes found between versions");
                        changelogService.MarkChangelogAsShown();
                        return;
                    }

                    Plugin.Log.LogInfo($"Found {changes.Count} version(s) with changes to display");

                    ChangelogModal.Show(changes);
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogError($"Error showing changelog: {ex.Message}");
                    changelogService.MarkChangelogAsShown();
                }
            });
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(MainMenu.GoToMapSelection))]
        public static bool GoToMapSelection_Prefix()
        {
            if (!Plugin.Instance.NetworkHandler.HasFoundMatch.HasValue || !Plugin.Instance.NetworkHandler.HasFoundMatch.Value)
            {
                return true;
            }

            if (synchronizationService.IsLoading())
            {
                return false;
            }

            synchronizationService.OnSelectedCharacter();

            var isHost = synchronizationService.IsServerMode() ?? false;
            if (!isHost)
            {
                Plugin.Instance.ShowModal("Ожидание хоста...");
                return false;
            }

            return true;
        }

        internal static void RefreshSaveSlotsButtonLabel()
        {
            if (saveSlotsButton == null)
            {
                return;
            }

            var textWrapper = saveSlotsButton.GetComponent<ButtonTextWrapper>();
            if (textWrapper == null || textWrapper.t_text == null)
            {
                return;
            }

            OmniBonk.Helpers.UiFontHelper.ApplyGameFont(textWrapper.t_text);
            textWrapper.t_text.text = GetSaveSlotsButtonLabel();
            textWrapper.Refresh();
        }

        private static string GetSaveSlotsButtonLabel()
        {
            var activeSlot = saveSlotService != null ? saveSlotService.ActiveSlot : OmniBonk.Common.Saves.SaveSlotPaths.MinSlot;
            return $"Сейвы (Слот {activeSlot})";
        }

        private static CustomButton CreateSaveSlotsButton(MyButton playBtn, UnityEngine.Transform menuColumn)
        {
            var saveGo = UnityEngine.Object.Instantiate(playBtn.gameObject);
            saveGo.name = "OmniBonkSaveSlotsButton";

            var style = OmniBonk.Helpers.ButtonStyle.CaptureAndRemove(saveGo);

            var unityButton = saveGo.GetComponentInChildren<UnityEngine.UI.Button>();
            if (unityButton != null)
            {
                unityButton.onClick.RemoveAllListeners();
                for (var i = unityButton.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                {
                    unityButton.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                }
            }

            var localize = saveGo.GetComponentInChildren<UnityEngine.Localization.Components.LocalizeStringEvent>();
            if (localize != null)
            {
                UnityEngine.Object.DestroyImmediate(localize);
            }

            var button = saveGo.AddComponent<CustomButton>();
            style.ApplyTo(button);
            button.SetOnClickAction(OnSaveSlotsButtonClicked);

            var textWrapper = saveGo.GetComponent<ButtonTextWrapper>();
            if (textWrapper != null && textWrapper.t_text != null)
            {
                OmniBonk.Helpers.UiFontHelper.ApplyGameFont(textWrapper.t_text);
                textWrapper.t_text.text = GetSaveSlotsButtonLabel();
                textWrapper.t_text.fontSize = textWrapper.t_text.fontSize * 0.72f;
                textWrapper.t_text.enableWordWrapping = false;
                textWrapper.paddingY = 6;
                textWrapper.t_text.ForceMeshUpdate(false, false);
                textWrapper.Refresh();
            }

            saveGo.transform.SetParent(menuColumn, false);
            saveGo.transform.localScale = playBtn.transform.localScale;
            button.SetInteractable(true);
            return button;
        }

        private static void OnSaveSlotsButtonClicked()
        {
            if (!saveSlotService.CanSwitchSlots())
            {
                return;
            }

            SaveSlotsPanel.Show();
        }

        /// <summary>Restores the button text, which otherwise disappears.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(MainMenu.GoToMenu))]
        public static void GoToMenu_Postfix()
        {
            if (Plugin.Instance.PlayTogetherButton != null)
            {
                var textWrapper = Plugin.Instance.PlayTogetherButton.GetComponent<ButtonTextWrapper>();
                textWrapper.t_text.text = OmniBonk.Helpers.ModVersionLabel.Name;
            }

            RefreshSaveSlotsButtonLabel();
        }
    }
}
