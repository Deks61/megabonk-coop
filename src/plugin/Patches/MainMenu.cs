using HarmonyLib;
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

        private static bool hasCheckedChangelog = false;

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

            var localize = go.GetComponentInChildren<UnityEngine.Localization.Components.LocalizeStringEvent>();
            if (localize != null)
            {
                UnityEngine.Object.DestroyImmediate(localize);
            }

            var customButton = go.AddComponent<PlayTogetherButton>();
            style.ApplyTo(customButton);
            customButton.SetMainMenu(__instance);

            var menuColumn = playBtn.transform.parent;
            go.transform.SetParent(menuColumn, false);
            go.transform.localScale = playBtn.transform.localScale;
            go.transform.SetSiblingIndex(playBtn.transform.GetSiblingIndex() + 1);

            var textWrapper = go.GetComponent<ButtonTextWrapper>();
            RefreshPlayTogetherButtonLabel(textWrapper);

            if (textWrapper != null && textWrapper.t_text != null)
            {
                var version = new UnityEngine.GameObject("VersionText");
                var versionRect = version.AddComponent<UnityEngine.RectTransform>();
                var versionParent = textWrapper.rect != null ? textWrapper.rect.transform : go.transform;
                version.transform.SetParent(versionParent, false);
                versionRect.anchorMin = new UnityEngine.Vector2(0f, 0f);
                versionRect.anchorMax = new UnityEngine.Vector2(1f, 0f);
                versionRect.pivot = new UnityEngine.Vector2(0.5f, 0f);
                versionRect.anchoredPosition = new UnityEngine.Vector2(0f, 2f);
                versionRect.sizeDelta = new UnityEngine.Vector2(0f, 18f);
                versionRect.localScale = UnityEngine.Vector3.one;

                var tmpText = textWrapper.t_text;
                var versionTmp = version.AddComponent<TMPro.TextMeshProUGUI>();
                versionTmp.font = tmpText.font;
                versionTmp.fontSharedMaterial = tmpText.fontSharedMaterial;
                versionTmp.fontSize = tmpText.fontSize * 0.36f;
                versionTmp.alignment = TMPro.TextAlignmentOptions.Bottom;
                versionTmp.enableWordWrapping = false;
                versionTmp.color = tmpText.color;
                versionTmp.raycastTarget = false;
            }

            var menuColumnRect = menuColumn != null ? menuColumn.GetComponent<UnityEngine.RectTransform>() : null;
            if (menuColumnRect != null)
            {
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(menuColumnRect);
            }

            Plugin.Instance.PlayTogetherButton = customButton;
            Plugin.Instance.SetMainMenu(__instance);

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

        private static void RefreshPlayTogetherButtonLabel(ButtonTextWrapper textWrapper)
        {
            if (textWrapper == null || textWrapper.t_text == null)
            {
                return;
            }

            textWrapper.offsetLeftX = 0f;
            textWrapper.yOffsetRatio = 0f;
            textWrapper.t_text.alignment = TMPro.TextAlignmentOptions.Center;
            textWrapper.t_text.enableWordWrapping = false;
            textWrapper.t_text.text = OmniBonk.Helpers.ModVersionLabel.Name;

            var textRect = textWrapper.t_text.rectTransform;
            if (textRect != null)
            {
                var preferred = textWrapper.t_text.GetPreferredValues(textWrapper.t_text.text);
                if (preferred.x > 0f && preferred.y > 0f)
                {
                    textRect.sizeDelta = new UnityEngine.Vector2(preferred.x, preferred.y);
                }
            }

            textWrapper.t_text.ForceMeshUpdate(false, false);
            textWrapper.Refresh();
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

        /// <summary>Restores the button text, which otherwise disappears.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(MainMenu.GoToMenu))]
        public static void GoToMenu_Postfix()
        {
            if (Plugin.Instance.PlayTogetherButton != null)
            {
                var textWrapper = Plugin.Instance.PlayTogetherButton.GetComponent<ButtonTextWrapper>();
                RefreshPlayTogetherButtonLabel(textWrapper);
            }
        }
    }
}
