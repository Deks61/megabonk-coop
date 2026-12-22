using System;
using Il2CppInterop.Runtime.Attributes;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Saves;
using OmniBonk.Helpers;
using OmniBonk.Scripts.Button;
using OmniBonk.Services;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace OmniBonk.Scripts.Modal
{
    internal class SaveSlotsPanel : ModalBase
    {
        private const int OverlaySortingOrder = 1005;
        private const int SlotCount = SaveSlotPaths.MaxSlot;

        private static readonly Color PanelBorderColor = new Color(0.28f, 0.23f, 0.18f, 1f);
        private static readonly Color RowDefaultColor = new Color(0.16f, 0.14f, 0.12f, 0.96f);
        private static readonly Color RowSelectedColor = new Color(0.28f, 0.23f, 0.16f, 1f);
        private static readonly Color RowActiveAccentColor = new Color(0.20f, 0.34f, 0.22f, 0.98f);
        private static readonly Color StatusOkColor = new Color(0.55f, 0.93f, 0.65f, 1f);
        private static readonly Color StatusErrorColor = new Color(1f, 0.52f, 0.45f, 1f);
        private static readonly Color StatusWarnColor = new Color(1f, 0.78f, 0.38f, 1f);

        private ISaveSlotService saveSlotService;
        private GameObject overlayCanvasObj;
        private TextMeshProUGUI titleLabel;
        private TextMeshProUGUI subtitleLabel;
        private TextMeshProUGUI confirmTextLabel;
        private GameObject normalActionsRow;
        private GameObject confirmActionsRow;

        private Image[] rowBackgrounds;
        private Image[] rowBorders;
        private TextMeshProUGUI[] rowNameLabels;
        private TextMeshProUGUI[] rowStatusLabels;

        private CustomButton selectButton;
        private CustomButton copyButton;
        private CustomButton resetButton;
        private CustomButton closeButton;
        private CustomButton confirmResetButton;
        private CustomButton cancelResetButton;

        private UnityEngine.UI.Button selectFallbackButton;
        private UnityEngine.UI.Button copyFallbackButton;
        private UnityEngine.UI.Button resetFallbackButton;

        private int selectedSlot = SaveSlotPaths.MinSlot;
        private int pendingResetSlot;
        private bool wasEscapeHeld;

        internal static SaveSlotsPanel Current { get; private set; }

        protected override Vector2 PanelSize => new Vector2(820f, 670f);
        protected override Vector2 StatusTextSize => new Vector2(740f, 44f);
        protected override float StatusTextFontSize => 19f;
        protected override Color PanelBackgroundColor => new Color(0.11f, 0.09f, 0.08f, 0.98f);
        protected override Color BlockerColor => new Color(0f, 0f, 0f, 0.72f);

        public void Awake()
        {
            Current = this;
            saveSlotService = Plugin.Services.GetRequiredService<ISaveSlotService>();
            selectedSlot = saveSlotService.ActiveSlot;
        }

        protected override void CreateUI()
        {
            overlayCanvasObj = new GameObject("OmniBonkSaveSlotsCanvas");
            var canvas = overlayCanvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = OverlaySortingOrder;

            var scaler = overlayCanvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            overlayCanvasObj.AddComponent<GraphicRaycaster>();

            CreateBlocker(overlayCanvasObj);
            CreatePanel(overlayCanvasObj);
            CreateStatusText();

            if (statusText != null)
            {
                var statusRect = statusText.rectTransform;
                if (statusRect != null)
                {
                    statusRect.anchorMin = new Vector2(0.5f, 0f);
                    statusRect.anchorMax = new Vector2(0.5f, 0f);
                    statusRect.pivot = new Vector2(0.5f, 0f);
                    statusRect.anchoredPosition = new Vector2(0f, 150f);
                    statusRect.sizeDelta = StatusTextSize;
                }

                UiFontHelper.ApplyGameFont(statusText);
                statusText.enableWordWrapping = true;
                statusText.color = StatusWarnColor;
                statusText.text = string.Empty;
            }

            OnUICreated();
        }

        protected override void OnUICreated()
        {
            if (panel == null)
            {
                return;
            }

            var borderImg = panel.GetComponent<Image>();
            if (borderImg != null)
            {
                borderImg.color = PanelBorderColor;
            }

            var fill = new GameObject("Fill");
            fill.transform.SetParent(panel.transform, false);
            var fillRect = fill.AddComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = new Vector2(3f, 3f);
            fillRect.offsetMax = new Vector2(-3f, -3f);
            var fillImg = fill.AddComponent<Image>();
            fillImg.color = PanelBackgroundColor;
            fill.transform.SetAsFirstSibling();

            titleLabel = CreateLabel(
                panel.transform,
                "Title",
                new Vector2(0.05f, 0.90f),
                new Vector2(0.95f, 0.97f),
                32f,
                FontStyles.Bold,
                new Color(1f, 0.78f, 0.38f),
                TextAlignmentOptions.Center);
            titleLabel.text = "Слоты сохранений";

            subtitleLabel = CreateLabel(
                panel.transform,
                "Subtitle",
                new Vector2(0.05f, 0.83f),
                new Vector2(0.95f, 0.90f),
                17f,
                FontStyles.Normal,
                new Color(0.82f, 0.78f, 0.72f),
                TextAlignmentOptions.Center);
            subtitleLabel.enableWordWrapping = true;
            subtitleLabel.text = "Слот 1 синхронизируется со Steam Cloud. Слоты 2–5 изолированы; графика и управление общие.";

            BuildSlotRows();
            BuildActionAreas();
            RefreshSlots();
        }

        [HideFromIl2Cpp]
        private void BuildSlotRows()
        {
            rowBackgrounds = new Image[SlotCount];
            rowBorders = new Image[SlotCount];
            rowNameLabels = new TextMeshProUGUI[SlotCount];
            rowStatusLabels = new TextMeshProUGUI[SlotCount];

            const float startTopY = -124f;
            const float rowHeight = 60f;
            const float rowGap = 10f;
            const float rowWidth = 740f;

            for (var i = 0; i < SlotCount; i++)
            {
                var slot = i + 1;
                var rowGo = new GameObject($"SlotRow_{slot}");
                rowGo.transform.SetParent(panel.transform, false);

                var rowRect = rowGo.AddComponent<RectTransform>();
                rowRect.anchorMin = new Vector2(0.5f, 1f);
                rowRect.anchorMax = new Vector2(0.5f, 1f);
                rowRect.pivot = new Vector2(0.5f, 1f);
                rowRect.anchoredPosition = new Vector2(0f, startTopY - i * (rowHeight + rowGap));
                rowRect.sizeDelta = new Vector2(rowWidth, rowHeight);

                var borderImg = rowGo.AddComponent<Image>();
                borderImg.color = new Color(0.30f, 0.25f, 0.20f, 0.9f);
                rowBorders[i] = borderImg;

                var innerGo = new GameObject("Inner");
                innerGo.transform.SetParent(rowGo.transform, false);
                var innerRect = innerGo.AddComponent<RectTransform>();
                innerRect.anchorMin = Vector2.zero;
                innerRect.anchorMax = Vector2.one;
                innerRect.offsetMin = new Vector2(2f, 2f);
                innerRect.offsetMax = new Vector2(-2f, -2f);

                var bgImg = innerGo.AddComponent<Image>();
                bgImg.color = RowDefaultColor;
                rowBackgrounds[i] = bgImg;

                var btn = innerGo.AddComponent<UnityEngine.UI.Button>();
                btn.targetGraphic = bgImg;
                WireSlotButton(btn, slot);

                var nameLabel = CreateLabel(
                    innerGo.transform,
                    "SlotName",
                    new Vector2(0.04f, 0.08f),
                    new Vector2(0.56f, 0.92f),
                    24f,
                    FontStyles.Bold,
                    Color.white,
                    TextAlignmentOptions.Left);
                nameLabel.text = SaveSlotPaths.GetSlotDisplayName(slot);
                rowNameLabels[i] = nameLabel;

                var statusLabel = CreateLabel(
                    innerGo.transform,
                    "SlotStatus",
                    new Vector2(0.56f, 0.08f),
                    new Vector2(0.96f, 0.92f),
                    20f,
                    FontStyles.Normal,
                    new Color(0.82f, 0.82f, 0.82f),
                    TextAlignmentOptions.Right);
                rowStatusLabels[i] = statusLabel;
            }
        }

        [HideFromIl2Cpp]
        private void WireSlotButton(UnityEngine.UI.Button button, int slot)
        {
            if (button == null)
            {
                return;
            }

            switch (slot)
            {
                case 1:
                    button.onClick.AddListener((UnityEngine.Events.UnityAction)SelectSlot1);
                    break;
                case 2:
                    button.onClick.AddListener((UnityEngine.Events.UnityAction)SelectSlot2);
                    break;
                case 3:
                    button.onClick.AddListener((UnityEngine.Events.UnityAction)SelectSlot3);
                    break;
                case 4:
                    button.onClick.AddListener((UnityEngine.Events.UnityAction)SelectSlot4);
                    break;
                case 5:
                    button.onClick.AddListener((UnityEngine.Events.UnityAction)SelectSlot5);
                    break;
            }
        }

        private void SelectSlot1() => SelectSlot(1);
        private void SelectSlot2() => SelectSlot(2);
        private void SelectSlot3() => SelectSlot(3);
        private void SelectSlot4() => SelectSlot(4);
        private void SelectSlot5() => SelectSlot(5);

        private void SelectSlot(int slot)
        {
            PlaySelectSfx();
            selectedSlot = SaveSlotPaths.ClampSlot(slot);
            pendingResetSlot = 0;
            SetFeedback(string.Empty, StatusWarnColor);
            RefreshSlots();
        }

        [HideFromIl2Cpp]
        private void BuildActionAreas()
        {
            normalActionsRow = new GameObject("NormalActions");
            normalActionsRow.transform.SetParent(panel.transform, false);
            var normalRect = normalActionsRow.AddComponent<RectTransform>();
            normalRect.anchorMin = new Vector2(0.5f, 0f);
            normalRect.anchorMax = new Vector2(0.5f, 0f);
            normalRect.pivot = new Vector2(0.5f, 0f);
            normalRect.anchoredPosition = new Vector2(0f, 84f);
            normalRect.sizeDelta = new Vector2(760f, 56f);

            selectButton = CreateActionButton(
                normalActionsRow.transform,
                "SelectSlotButton",
                "Выбрать",
                new Vector2(-265f, 0f),
                new Vector2(205f, 50f),
                21f,
                OnSelectClicked,
                out selectFallbackButton);

            copyButton = CreateActionButton(
                normalActionsRow.transform,
                "CopySlotButton",
                "Копировать текущий сюда",
                new Vector2(18f, 0f),
                new Vector2(320f, 50f),
                19f,
                OnCopyClicked,
                out copyFallbackButton);

            resetButton = CreateActionButton(
                normalActionsRow.transform,
                "ResetSlotButton",
                "Сбросить",
                new Vector2(283f, 0f),
                new Vector2(175f, 50f),
                21f,
                OnResetClicked,
                out resetFallbackButton);

            confirmActionsRow = new GameObject("ConfirmResetActions");
            confirmActionsRow.transform.SetParent(panel.transform, false);
            var confirmRect = confirmActionsRow.AddComponent<RectTransform>();
            confirmRect.anchorMin = new Vector2(0.5f, 0f);
            confirmRect.anchorMax = new Vector2(0.5f, 0f);
            confirmRect.pivot = new Vector2(0.5f, 0f);
            confirmRect.anchoredPosition = new Vector2(0f, 84f);
            confirmRect.sizeDelta = new Vector2(760f, 56f);

            confirmTextLabel = CreateLabel(
                confirmActionsRow.transform,
                "ConfirmText",
                new Vector2(0f, 0f),
                new Vector2(0.52f, 1f),
                16f,
                FontStyles.Bold,
                StatusWarnColor,
                TextAlignmentOptions.MidlineLeft);
            confirmTextLabel.enableWordWrapping = true;

            confirmResetButton = CreateActionButton(
                confirmActionsRow.transform,
                "ConfirmResetButton",
                "Да, сбросить",
                new Vector2(128f, 0f),
                new Vector2(190f, 50f),
                20f,
                OnConfirmResetClicked,
                out _);

            cancelResetButton = CreateActionButton(
                confirmActionsRow.transform,
                "CancelResetButton",
                "Отмена",
                new Vector2(308f, 0f),
                new Vector2(144f, 50f),
                20f,
                OnCancelResetClicked,
                out _);

            confirmActionsRow.SetActive(false);

            closeButton = CreateActionButton(
                panel.transform,
                "CloseSaveSlotsButton",
                "Закрыть",
                new Vector2(0f, 20f),
                new Vector2(220f, 48f),
                22f,
                OnCloseClicked,
                out _);
        }

        [HideFromIl2Cpp]
        private void RefreshSlots()
        {
            if (saveSlotService == null || rowNameLabels == null)
            {
                return;
            }

            var activeSlot = saveSlotService.ActiveSlot;
            var canEdit = saveSlotService.CanSwitchSlots();

            for (var i = 0; i < SlotCount; i++)
            {
                var slot = i + 1;
                var summary = saveSlotService.GetSummary(slot);
                var isActive = slot == activeSlot;
                var isSelected = slot == selectedSlot;

                if (rowBackgrounds[i] != null)
                {
                    rowBackgrounds[i].color = isSelected
                        ? RowSelectedColor
                        : (isActive ? RowActiveAccentColor : RowDefaultColor);
                }

                if (rowBorders[i] != null)
                {
                    rowBorders[i].color = isSelected
                        ? new Color(1f, 0.78f, 0.35f, 1f)
                        : (isActive ? new Color(0.42f, 0.85f, 0.52f, 0.95f) : new Color(0.30f, 0.25f, 0.20f, 0.85f));
                }

                if (rowNameLabels[i] != null)
                {
                    rowNameLabels[i].text = isActive
                        ? $"{summary.DisplayName}  ★"
                        : summary.DisplayName;
                }

                if (rowStatusLabels[i] != null)
                {
                    rowStatusLabels[i].text = summary.FormatStatusLabel(isActive);
                    rowStatusLabels[i].color = isActive
                        ? StatusOkColor
                        : (summary.Exists ? new Color(0.95f, 0.92f, 0.84f) : new Color(0.62f, 0.60f, 0.58f));
                }
            }

            var isConfirming = pendingResetSlot > 0;
            if (normalActionsRow != null)
            {
                normalActionsRow.SetActive(!isConfirming);
            }

            if (confirmActionsRow != null)
            {
                confirmActionsRow.SetActive(isConfirming);
            }

            if (isConfirming && confirmTextLabel != null)
            {
                var targetName = SaveSlotPaths.GetSlotDisplayName(pendingResetSlot);
                confirmTextLabel.text = pendingResetSlot == SaveSlotPaths.MinSlot
                    ? $"Точно сбросить {targetName}? Автобэкап создастся в _backups."
                    : $"Точно сбросить {targetName}? Файлы слота будут удалены.";
            }

            var canSelectOrCopy = canEdit && selectedSlot != activeSlot;
            SetActionInteractable(selectButton, selectFallbackButton, canSelectOrCopy);
            SetActionInteractable(copyButton, copyFallbackButton, canSelectOrCopy);
            SetActionInteractable(resetButton, resetFallbackButton, canEdit);
        }

        [HideFromIl2Cpp]
        private static void SetActionInteractable(CustomButton customButton, UnityEngine.UI.Button fallbackButton, bool interactable)
        {
            if (customButton != null)
            {
                customButton.SetInteractable(interactable);
            }

            if (fallbackButton != null)
            {
                fallbackButton.interactable = interactable;
            }
        }

        private void OnSelectClicked()
        {
            PlaySelectSfx();
            var result = saveSlotService.SwitchSlot(selectedSlot);
            SetFeedback(result.Message, result.Success ? StatusOkColor : StatusErrorColor);
            if (!result.WillReloadMenu)
            {
                RefreshSlots();
            }
        }

        private void OnCopyClicked()
        {
            PlaySelectSfx();
            var result = saveSlotService.CopyCurrentToSlot(selectedSlot);
            SetFeedback(result.Message, result.Success ? StatusOkColor : StatusErrorColor);
            RefreshSlots();
        }

        private void OnResetClicked()
        {
            PlaySelectSfx();
            if (!saveSlotService.CanSwitchSlots())
            {
                SetFeedback("Сброс слотов доступен только в главном меню вне кооп-сессии.", StatusErrorColor);
                return;
            }

            pendingResetSlot = selectedSlot;
            SetFeedback(string.Empty, StatusWarnColor);
            RefreshSlots();
        }

        private void OnConfirmResetClicked()
        {
            PlaySelectSfx();
            var slotToReset = pendingResetSlot > 0 ? pendingResetSlot : selectedSlot;
            pendingResetSlot = 0;

            var result = saveSlotService.ResetSlot(slotToReset);
            SetFeedback(result.Message, result.Success ? StatusOkColor : StatusErrorColor);
            if (!result.WillReloadMenu)
            {
                RefreshSlots();
            }
        }

        private void OnCancelResetClicked()
        {
            PlaySelectSfx();
            pendingResetSlot = 0;
            SetFeedback("Сброс отменён.", StatusWarnColor);
            RefreshSlots();
        }

        private void OnCloseClicked()
        {
            PlaySelectSfx();
            CloseModal();
        }

        [HideFromIl2Cpp]
        private void SetFeedback(string message, Color color)
        {
            if (statusText != null)
            {
                statusText.color = color;
            }

            SetStatusText(message ?? string.Empty);
        }

        protected override void Update()
        {
            base.Update();

            if (closeButton != null)
            {
                closeButton.SetInteractable(true);
            }

            if (pendingResetSlot > 0)
            {
                if (confirmResetButton != null)
                {
                    confirmResetButton.SetInteractable(true);
                }

                if (cancelResetButton != null)
                {
                    cancelResetButton.SetInteractable(true);
                }
            }
            else if (saveSlotService != null)
            {
                var canEdit = saveSlotService.CanSwitchSlots();
                var canSelectOrCopy = canEdit && selectedSlot != saveSlotService.ActiveSlot;
                SetActionInteractable(selectButton, selectFallbackButton, canSelectOrCopy);
                SetActionInteractable(copyButton, copyFallbackButton, canSelectOrCopy);
                SetActionInteractable(resetButton, resetFallbackButton, canEdit);
            }

            var escHeld = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt(
                (BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)KeyCode.Escape);
            if (escHeld && !wasEscapeHeld)
            {
                if (pendingResetSlot > 0)
                {
                    OnCancelResetClicked();
                }
                else
                {
                    OnCloseClicked();
                }
            }

            wasEscapeHeld = escHeld;
        }

        [HideFromIl2Cpp]
        private static TextMeshProUGUI CreateLabel(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            float fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions alignment)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var tmp = go.AddComponent<TextMeshProUGUI>();
            UiFontHelper.ApplyGameFont(tmp);
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            return tmp;
        }

        [HideFromIl2Cpp]
        private static CustomButton CreateActionButton(
            Transform parent,
            string name,
            string label,
            Vector2 anchoredPos,
            Vector2 size,
            float fontSize,
            Action onClick,
            out UnityEngine.UI.Button fallbackButton)
        {
            fallbackButton = null;

            var mainMenu = Plugin.Instance?.GetMainMenu();
            if (mainMenu == null || mainMenu.btnPlay == null)
            {
                fallbackButton = CreateFallbackButton(parent, name, label, anchoredPos, size, fontSize, onClick);
                return null;
            }

            var buttonObj = Instantiate(mainMenu.btnPlay.gameObject);
            buttonObj.name = name;
            buttonObj.transform.SetParent(parent, false);

            var style = ButtonStyle.CaptureAndRemove(buttonObj);

            var unityButton = buttonObj.GetComponentInChildren<UnityEngine.UI.Button>();
            if (unityButton != null)
            {
                unityButton.onClick.RemoveAllListeners();
                for (var i = unityButton.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                {
                    unityButton.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                }
            }

            var localize = buttonObj.GetComponentInChildren<LocalizeStringEvent>();
            if (localize != null)
            {
                DestroyImmediate(localize);
            }

            var customButton = buttonObj.AddComponent<CustomButton>();
            style.ApplyTo(customButton);
            customButton.SetOnClickAction(onClick);

            var wrapper = buttonObj.GetComponent<ButtonTextWrapper>();
            if (wrapper != null && wrapper.t_text != null)
            {
                UiFontHelper.ApplyGameFont(wrapper.t_text);
                wrapper.t_text.text = label;
                wrapper.t_text.fontSize = fontSize;
                wrapper.t_text.enableWordWrapping = false;
                wrapper.paddingY = 6;
                var textRect = wrapper.t_text.rectTransform;
                if (textRect != null)
                {
                    textRect.sizeDelta = new Vector2(size.x - 18f, size.y - 12f);
                }

                wrapper.t_text.ForceMeshUpdate(false, false);
                wrapper.Refresh();
            }

            var rect = buttonObj.GetComponent<RectTransform>();
            if (rect != null)
            {
                rect.anchorMin = new Vector2(0.5f, 0f);
                rect.anchorMax = new Vector2(0.5f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.anchoredPosition = anchoredPos;
                rect.sizeDelta = size;
            }

            customButton.SetInteractable(true);
            return customButton;
        }

        [HideFromIl2Cpp]
        private static UnityEngine.UI.Button CreateFallbackButton(
            Transform parent,
            string name,
            string label,
            Vector2 anchoredPos,
            Vector2 size,
            float fontSize,
            Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            var bg = go.AddComponent<Image>();
            bg.color = new Color(0.24f, 0.20f, 0.16f, 1f);

            var btn = go.AddComponent<UnityEngine.UI.Button>();
            btn.targetGraphic = bg;
            if (onClick != null)
            {
                btn.onClick.AddListener((UnityEngine.Events.UnityAction)(() => onClick()));
            }

            var labelObj = new GameObject("Label");
            labelObj.transform.SetParent(go.transform, false);
            var labelRect = labelObj.AddComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;

            var tmp = labelObj.AddComponent<TextMeshProUGUI>();
            UiFontHelper.ApplyGameFont(tmp);
            tmp.text = label;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            return btn;
        }

        private static void PlaySelectSfx()
        {
            try
            {
                var audio = AudioManager.Instance;
                if (audio != null && audio.uiSelect != null && audio.uiSelect.sounds.Count > 0)
                {
                    audio.PlaySfx(audio.uiSelect.sounds[0]);
                }
            }
            catch
            {
                // Ignore SFX errors during teardown.
            }
        }

        public override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
            {
                Current = null;
            }

            if (overlayCanvasObj != null)
            {
                Destroy(overlayCanvasObj);
                overlayCanvasObj = null;
            }

            base.OnDestroy();
        }

        public static void Show()
        {
            if (Current != null)
            {
                Current.RefreshSlots();
                return;
            }

            var go = new GameObject("SaveSlotsPanel");
            go.AddComponent<SaveSlotsPanel>();
        }

        public static void CloseIfOpen()
        {
            if (Current != null)
            {
                Current.CloseModal();
            }
        }
    }
}
