using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Stats;
using OmniBonk.Helpers;
using OmniBonk.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OmniBonk.Scripts.Modal
{
    internal class TeamRunSummaryPanel : MonoBehaviour
    {
        private ITeamRunStatsTrackerService teamRunStatsTrackerService;
        private ISynchronizationService synchronizationService;

        private GameObject overlayRoot;
        private GameObject panelContainer;
        private GameObject hintPill;
        private TextMeshProUGUI headerText;
        private TextMeshProUGUI mvpBannerText;
        private TextMeshProUGUI hintPillText;
        private Transform rowsParent;
        private readonly List<GameObject> spawnedRows = new();

        private RectTransform restartTeamBtnRect;
        private Image restartTeamBtnBg;
        private GameObject restartTeamBtnGo;
        private bool usingProceduralRestartFallback;
        private bool quickRestartTriggered;
        private bool wasFallbackKeyHeld;
        private TMP_FontAsset fontAsset;
        private Material fontMaterial;
        private bool isSummaryVisible = true;
        private bool wasTabPressed;
        private bool isUiBuilt;
        private TeamRunSummaryBroadcast pendingBroadcast;

        private void Awake()
        {
            teamRunStatsTrackerService = Plugin.Services.GetService<ITeamRunStatsTrackerService>();
            synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
            EventManager.SubscribeTeamRunSummaryBroadcastEvents(OnTeamRunSummaryReceived);
        }

        private void Start()
        {
            EnsureUiBuilt();

            var latest = pendingBroadcast ?? teamRunStatsTrackerService?.LatestSummary;
            if (latest != null)
            {
                Populate(latest);
            }
        }

        private void OnDestroy()
        {
            EventManager.UnsubscribeTeamRunSummaryBroadcastEvents(OnTeamRunSummaryReceived);
            if (overlayRoot != null)
            {
                Destroy(overlayRoot);
                overlayRoot = null;
            }
        }

        private void Update()
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionInitialized())
            {
                return;
            }

            if (!isUiBuilt)
            {
                return;
            }

            var tabHeld = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)KeyCode.Tab);
            if (tabHeld && !wasTabPressed)
            {
                ToggleVisibility();
            }
            wasTabPressed = tabHeld;

            UpdateProceduralRestartFallback();
        }

        internal void SetFontSource(TextMeshProUGUI sample)
        {
            if (sample != null && sample.font != null)
            {
                fontAsset = sample.font;
                fontMaterial = sample.fontSharedMaterial;
            }
        }

        private void OnTeamRunSummaryReceived(TeamRunSummaryBroadcast summary)
        {
            if (summary == null)
            {
                return;
            }

            pendingBroadcast = summary;
            teamRunStatsTrackerService?.SetLatestSummary(summary);

            if (isUiBuilt)
            {
                Populate(summary);
            }
        }

        private void ToggleVisibility()
        {
            isSummaryVisible = !isSummaryVisible;
            if (panelContainer != null)
            {
                panelContainer.SetActive(isSummaryVisible);
            }

            if (hintPillText != null)
            {
                hintPillText.text = isSummaryVisible
                    ? "[Tab] График оружия"
                    : "[Tab] Сводка команды (MVP)";
            }

            try
            {
                var audio = AudioManager.Instance;
                if (audio?.uiSelect?.sounds != null && audio.uiSelect.sounds.Length > 0)
                {
                    audio.PlaySfx(audio.uiSelect.sounds[0]);
                }
            }
            catch
            {
                // Ignore SFX errors during teardown.
            }
        }

        private void EnsureUiBuilt()
        {
            if (isUiBuilt)
            {
                return;
            }

            if (fontAsset == null)
            {
                var sample = GetComponentInChildren<TextMeshProUGUI>(true);
                SetFontSource(sample);
            }

            var parent = transform.parent != null ? transform.parent : transform;

            overlayRoot = new GameObject("TeamRunSummaryOverlay");
            overlayRoot.transform.SetParent(parent, false);
            var overlayLayout = overlayRoot.AddComponent<LayoutElement>();
            overlayLayout.ignoreLayout = true;

            var overlayRect = overlayRoot.AddComponent<RectTransform>();
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.offsetMin = Vector2.zero;
            overlayRect.offsetMax = Vector2.zero;
            overlayRoot.transform.SetAsLastSibling();

            // Main summary panel covering the stats area cleanly while leaving bottom/menu buttons accessible.
            panelContainer = new GameObject("TeamRunSummaryCard");
            panelContainer.transform.SetParent(overlayRoot.transform, false);

            var cardRect = panelContainer.AddComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.06f, 0.14f);
            cardRect.anchorMax = new Vector2(0.94f, 0.91f);
            cardRect.offsetMin = Vector2.zero;
            cardRect.offsetMax = Vector2.zero;

            var cardBg = panelContainer.AddComponent<Image>();
            cardBg.color = new Color(0.06f, 0.08f, 0.11f, 0.95f);

            // Header
            headerText = CreateText(
                panelContainer.transform,
                "Header",
                "ИТОГИ ЗАБЕГА КОМАНДЫ",
                32f,
                FontStyles.Bold,
                new Color(0.95f, 0.97f, 1f, 1f),
                TextAlignmentOptions.Center,
                new Vector2(0.03f, 0.87f),
                new Vector2(0.97f, 0.98f));

            // MVP Banner
            mvpBannerText = CreateText(
                panelContainer.transform,
                "MvpBanner",
                "Ожидание статистики команды от хоста...",
                22f,
                FontStyles.Bold,
                new Color(1f, 0.84f, 0.25f, 1f),
                TextAlignmentOptions.Center,
                new Vector2(0.03f, 0.79f),
                new Vector2(0.97f, 0.87f));

            // Table Header Row
            var headerRow = new GameObject("TableHeader");
            headerRow.transform.SetParent(panelContainer.transform, false);
            var headerRowRect = headerRow.AddComponent<RectTransform>();
            headerRowRect.anchorMin = new Vector2(0.02f, 0.71f);
            headerRowRect.anchorMax = new Vector2(0.98f, 0.78f);
            headerRowRect.offsetMin = Vector2.zero;
            headerRowRect.offsetMax = Vector2.zero;
            var headerBg = headerRow.AddComponent<Image>();
            headerBg.color = new Color(0.13f, 0.16f, 0.22f, 0.95f);

            BuildColumns(
                headerRow.transform,
                16f,
                FontStyles.Bold,
                new Color(0.75f, 0.82f, 0.92f, 1f),
                "Игрок",
                "Титул",
                "Урон",
                "Боссам",
                "Убийств",
                "Смертей",
                "Воскр.",
                "Сундуки/Алт.");

            // Rows Container
            var rowsContainer = new GameObject("Rows");
            rowsContainer.transform.SetParent(panelContainer.transform, false);
            var rowsRect = rowsContainer.AddComponent<RectTransform>();
            rowsRect.anchorMin = new Vector2(0.02f, 0.05f);
            rowsRect.anchorMax = new Vector2(0.98f, 0.70f);
            rowsRect.offsetMin = Vector2.zero;
            rowsRect.offsetMax = Vector2.zero;
            rowsParent = rowsContainer.transform;

            // Floating Tab hint pill at top-right so it remains visible even when panelContainer is toggled off
            hintPill = new GameObject("ToggleHintPill");
            hintPill.transform.SetParent(overlayRoot.transform, false);
            var hintRect = hintPill.AddComponent<RectTransform>();
            hintRect.anchorMin = new Vector2(0.74f, 0.92f);
            hintRect.anchorMax = new Vector2(0.98f, 0.98f);
            hintRect.offsetMin = Vector2.zero;
            hintRect.offsetMax = Vector2.zero;

            var hintBg = hintPill.AddComponent<Image>();
            hintBg.color = new Color(0.08f, 0.10f, 0.15f, 0.88f);
            hintBg.raycastTarget = false;

            hintPillText = CreateText(
                hintPill.transform,
                "HintText",
                "[Tab] График оружия",
                17f,
                FontStyles.Bold,
                new Color(0.82f, 0.90f, 1f, 1f),
                TextAlignmentOptions.Center,
                Vector2.zero,
                Vector2.one);

            panelContainer.SetActive(isSummaryVisible);
            BuildHostRestartButton();
            isUiBuilt = true;
        }

        private void BuildHostRestartButton()
        {
            if (!(synchronizationService?.IsServerMode() ?? false))
            {
                return;
            }

            var template = UiManager.Instance?.deathScreen?.restartBtn;
            if (template != null && template.GetComponent<MyButtonNormal>() != null)
            {
                var clone = Instantiate(template, overlayRoot.transform, false);
                clone.name = "B_TeamQuickRestart";
                clone.SetActive(true);

                var rect = clone.GetComponent<RectTransform>();
                if (rect != null)
                {
                    rect.anchorMin = new Vector2(0.36f, 0.03f);
                    rect.anchorMax = new Vector2(0.64f, 0.11f);
                    rect.offsetMin = Vector2.zero;
                    rect.offsetMax = Vector2.zero;
                }

                var unityBtn = clone.GetComponentInChildren<UnityEngine.UI.Button>();
                if (unityBtn != null)
                {
                    unityBtn.onClick.RemoveAllListeners();
                    for (int i = unityBtn.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                    {
                        unityBtn.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                    }
                }

                var localize = clone.GetComponentInChildren<UnityEngine.Localization.Components.LocalizeStringEvent>();
                if (localize != null)
                {
                    Destroy(localize);
                }

                var style = Helpers.ButtonStyle.CaptureAndRemove(clone);
                if (style.Captured)
                {
                    var customBtn = clone.AddComponent<Scripts.Button.CustomButton>();
                    style.ApplyTo(customBtn);
                    customBtn.SetOnClickAction(TriggerQuickRestartOnce);

                    var wrapper = clone.GetComponent<ButtonTextWrapper>();
                    if (wrapper != null && wrapper.t_text != null)
                    {
                        wrapper.t_text.text = "Заново всей командой";
                        wrapper.Refresh();
                    }
                    else
                    {
                        var tmp = clone.GetComponentInChildren<TextMeshProUGUI>();
                        if (tmp != null)
                        {
                            tmp.text = "Заново всей командой";
                        }
                    }

                    restartTeamBtnGo = clone;
                    var parentWindow = GetComponentInParent<Window>();
                    parentWindow?.FindAllButtonsInWindow();
                    return;
                }

                Destroy(clone);
            }

            // Fallback procedural button when DeathScreen.restartBtn is unavailable.
            usingProceduralRestartFallback = true;
            restartTeamBtnGo = new GameObject("B_TeamQuickRestart");
            restartTeamBtnGo.transform.SetParent(overlayRoot.transform, false);
            restartTeamBtnRect = restartTeamBtnGo.AddComponent<RectTransform>();
            restartTeamBtnRect.anchorMin = new Vector2(0.36f, 0.03f);
            restartTeamBtnRect.anchorMax = new Vector2(0.64f, 0.11f);
            restartTeamBtnRect.offsetMin = Vector2.zero;
            restartTeamBtnRect.offsetMax = Vector2.zero;

            restartTeamBtnBg = restartTeamBtnGo.AddComponent<Image>();
            restartTeamBtnBg.color = new Color(0.18f, 0.45f, 0.25f, 0.95f);

            var fallbackBtn = restartTeamBtnGo.AddComponent<UnityEngine.UI.Button>();
            fallbackBtn.targetGraphic = restartTeamBtnBg;
            try
            {
                fallbackBtn.onClick.AddListener((UnityEngine.Events.UnityAction)TriggerQuickRestartOnce);
            }
            catch
            {
                // Ignore delegate binding failures on teardown.
            }

            CreateText(
                restartTeamBtnGo.transform,
                "Label",
                "Заново всей командой",
                20f,
                FontStyles.Bold,
                Color.white,
                TextAlignmentOptions.Center,
                Vector2.zero,
                Vector2.one);
        }

        private void UpdateProceduralRestartFallback()
        {
            if (synchronizationService != null && synchronizationService.HasNetplaySessionInitialized())
            {
                wasFallbackKeyHeld = false;
                return;
            }

            if (!usingProceduralRestartFallback || restartTeamBtnGo == null || !restartTeamBtnGo.activeInHierarchy)
            {
                return;
            }

            var held = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)KeyCode.R);
            if (held && !wasFallbackKeyHeld)
            {
                TriggerQuickRestartOnce();
            }
            wasFallbackKeyHeld = held;
        }

        private void TriggerQuickRestartOnce()
        {
            if (quickRestartTriggered)
            {
                return;
            }

            quickRestartTriggered = true;
            Patches.MapControllerPatches.AllowNextTeamRestart = true;
            try
            {
                synchronizationService?.TriggerTeamQuickRestart();
            }
            finally
            {
                Patches.MapControllerPatches.AllowNextTeamRestart = false;
            }
        }

        private void Populate(TeamRunSummaryBroadcast summary)
        {
            if (summary == null || !isUiBuilt)
            {
                return;
            }

            var duration = FormatDuration(summary.RunDurationSeconds);
            var outcome = summary.IsVictory
                ? "<color=#4ADE80>ПОБЕДА КОМАНДЫ!</color>"
                : "<color=#F87171>ПОРАЖЕНИЕ</color>";
            headerText.text = $"{outcome}   <color=#CBD5E1>({duration})</color>";

            var rows = summary.Rows ?? new List<TeamPlayerRunSummaryRow>();
            TeamPlayerRunSummaryRow mvpRow = null;
            foreach (var r in rows)
            {
                if (r.ConnectionId == summary.MvpConnectionId || r.IsMvp)
                {
                    mvpRow = r;
                    break;
                }
            }

            if (mvpRow != null)
            {
                mvpBannerText.text =
                    $"★ MVP забега: <color=#FFFFFF>{mvpRow.PlayerName}</color>  " +
                    $"({FormatNumber(mvpRow.TotalDamage)} урона, {mvpRow.Kills} убийств)";
            }
            else
            {
                mvpBannerText.text = "Итоговая статистика команды";
            }

            foreach (var existing in spawnedRows)
            {
                if (existing != null)
                {
                    Destroy(existing);
                }
            }
            spawnedRows.Clear();

            if (rows.Count == 0)
            {
                return;
            }

            var slotCount = Math.Max(rows.Count, 4);
            var rowHeightFraction = 1f / slotCount;

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var rowObj = new GameObject($"SummaryRow_{row.ConnectionId}");
                rowObj.transform.SetParent(rowsParent, false);
                spawnedRows.Add(rowObj);

                var yMax = 1f - (i * rowHeightFraction);
                var yMin = yMax - (rowHeightFraction * 0.88f);

                var rowRect = rowObj.AddComponent<RectTransform>();
                rowRect.anchorMin = new Vector2(0f, Math.Max(0f, yMin));
                rowRect.anchorMax = new Vector2(1f, yMax);
                rowRect.offsetMin = Vector2.zero;
                rowRect.offsetMax = Vector2.zero;

                var rowBg = rowObj.AddComponent<Image>();
                rowBg.color = row.IsMvp
                    ? new Color(0.28f, 0.22f, 0.06f, 0.90f)
                    : new Color(0.11f, 0.13f, 0.18f, 0.88f);

                var nameLabel = row.IsMvp ? $"★ {row.PlayerName}" : row.PlayerName;
                var titleLabel = string.IsNullOrWhiteSpace(row.TitleText) ? "—" : row.TitleText;
                var titleColor = row.IsMvp ? "#FACC15" : "#38BDF8";
                var objStats = $"{row.ChestsOpened}/{row.ItemsCollected}/{row.ShrinesCompleted}";

                BuildColumns(
                    rowObj.transform,
                    18f,
                    row.IsMvp ? FontStyles.Bold : FontStyles.Normal,
                    Color.white,
                    nameLabel,
                    $"<color={titleColor}>{titleLabel}</color>",
                    FormatNumber(row.TotalDamage),
                    FormatNumber(row.BossDamage),
                    row.Kills.ToString(),
                    row.Deaths.ToString(),
                    row.RevivesPerformed.ToString(),
                    objStats);
            }
        }

        private void BuildColumns(
            Transform parent,
            float fontSize,
            FontStyles style,
            Color color,
            string colName,
            string colTitle,
            string colDamage,
            string colBossDmg,
            string colKills,
            string colDeaths,
            string colRevives,
            string colObjectives)
        {
            CreateColumnText(parent, "ColName", colName, fontSize, style, color, TextAlignmentOptions.Left, 0.01f, 0.20f);
            CreateColumnText(parent, "ColTitle", colTitle, fontSize, style, color, TextAlignmentOptions.Center, 0.20f, 0.39f);
            CreateColumnText(parent, "ColDmg", colDamage, fontSize, style, color, TextAlignmentOptions.Right, 0.39f, 0.51f);
            CreateColumnText(parent, "ColBoss", colBossDmg, fontSize, style, color, TextAlignmentOptions.Right, 0.51f, 0.63f);
            CreateColumnText(parent, "ColKills", colKills, fontSize, style, color, TextAlignmentOptions.Center, 0.63f, 0.72f);
            CreateColumnText(parent, "ColDeaths", colDeaths, fontSize, style, color, TextAlignmentOptions.Center, 0.72f, 0.80f);
            CreateColumnText(parent, "ColRevives", colRevives, fontSize, style, color, TextAlignmentOptions.Center, 0.80f, 0.88f);
            CreateColumnText(parent, "ColObj", colObjectives, fontSize, style, color, TextAlignmentOptions.Center, 0.88f, 0.99f);
        }

        private void CreateColumnText(
            Transform parent,
            string name,
            string text,
            float fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions alignment,
            float xMin,
            float xMax)
        {
            CreateText(
                parent,
                name,
                text,
                fontSize,
                style,
                color,
                alignment,
                new Vector2(xMin, 0.05f),
                new Vector2(xMax, 0.95f));
        }

        private TextMeshProUGUI CreateText(
            Transform parent,
            string name,
            string text,
            float fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions alignment,
            Vector2 anchorMin,
            Vector2 anchorMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = new Vector2(4f, 0f);
            rect.offsetMax = new Vector2(-4f, 0f);

            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (fontAsset != null)
            {
                tmp.font = fontAsset;
                tmp.fontSharedMaterial = fontMaterial;
            }

            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.richText = true;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static string FormatDuration(double totalSeconds)
        {
            var clamped = Math.Max(0, (int)Math.Round(totalSeconds));
            var mins = clamped / 60;
            var secs = clamped % 60;
            return $"{mins:D2}:{secs:D2}";
        }

        private static string FormatNumber(double value)
        {
            if (value >= 1_000_000.0)
            {
                return $"{value / 1_000_000.0:F2}M";
            }

            if (value >= 10_000.0)
            {
                return $"{value / 1_000.0:F1}K";
            }

            return $"{value:N0}";
        }
    }
}
