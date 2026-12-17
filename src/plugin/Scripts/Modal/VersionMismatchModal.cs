using OmniBonk.Helpers;
using OmniBonk.Scripts.Button;
using OmniBonk.Services;
using System;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace OmniBonk.Scripts.Modal
{
    internal class VersionMismatchModal : ModalBase
    {
        private const int OverlaySortingOrder = 1100;

        private GameObject overlayCanvasObj;
        private VersionMismatchInfo info;
        private CustomButton updateButton;
        private CustomButton closeButton;
        private TextMeshProUGUI titleLabel;
        private TextMeshProUGUI bodyLabel;
        private bool wasEscapeHeld;

        internal static VersionMismatchModal Current { get; private set; }

        protected override Vector2 PanelSize => new Vector2(780f, 500f);
        protected override Vector2 StatusTextSize => new Vector2(700f, 44f);
        protected override float StatusTextFontSize => 20f;
        protected override Color PanelBackgroundColor => new Color(0.11f, 0.09f, 0.08f, 0.98f);
        protected override Color BlockerColor => new Color(0f, 0f, 0f, 0.78f);

        public void Awake()
        {
            Current = this;
        }

        internal void SetInfo(VersionMismatchInfo mismatchInfo)
        {
            info = mismatchInfo;
            ApplyInfoToLabels();
        }

        protected override void CreateUI()
        {
            overlayCanvasObj = new GameObject("MTVersionMismatchCanvas");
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
                    statusRect.anchoredPosition = new Vector2(0f, 100f);
                    statusRect.sizeDelta = StatusTextSize;
                }

                ApplyGameFont(statusText);
                statusText.color = new Color(1f, 0.5f, 0.4f);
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
                borderImg.color = new Color(0.05f, 0.04f, 0.04f, 1f);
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
                "Title",
                new Vector2(0.05f, 0.80f),
                new Vector2(0.95f, 0.95f),
                32f,
                FontStyles.Bold,
                new Color(1f, 0.72f, 0.35f),
                TextAlignmentOptions.Center);

            bodyLabel = CreateLabel(
                "Body",
                new Vector2(0.07f, 0.25f),
                new Vector2(0.93f, 0.78f),
                22f,
                FontStyles.Normal,
                Color.white,
                TextAlignmentOptions.TopLeft);
            bodyLabel.enableWordWrapping = true;
            bodyLabel.richText = true;

            ApplyInfoToLabels();
            BuildButtons();
        }

        private TextMeshProUGUI CreateLabel(
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            float fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions alignment)
        {
            var go = new GameObject(name);
            go.transform.SetParent(panel.transform, false);

            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var tmp = go.AddComponent<TextMeshProUGUI>();
            ApplyGameFont(tmp);
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            return tmp;
        }

        private void ApplyInfoToLabels()
        {
            if (info == null)
            {
                return;
            }

            if (titleLabel != null)
            {
                titleLabel.text = info.HasModVersionMismatch
                    ? "Несовместимая версия мода"
                    : "Версия игры не совпадает";
            }

            if (bodyLabel != null)
            {
                var explanation = info.HasModVersionMismatch
                    ? "Версия OmniBonk отличается от версии хоста. Для совместной игры у всех участников должна стоять одна версия мода.\n\nНажмите «Обновить в LauncherMBC», чтобы запустить лаунчер, обновиться и переподключиться."
                    : "Версии мода совпадают, но отличаются версии самой игры Megabonk. Обновите игру в Steam до одной версии с хостом.";

                var modLineColor = info.HasModVersionMismatch ? "#FF7A7A" : "#86EFAC";
                var gameLineColor = info.HasGameVersionMismatch ? "#FF7A7A" : "#86EFAC";

                bodyLabel.text =
                    $"<b>Мод OmniBonk:</b>\n"
                    + $"  • У вас: <color={modLineColor}>{info.LocalModVersion}</color>    |    У хоста: <color={modLineColor}>{info.HostModVersion}</color>\n\n"
                    + $"<b>Игра Megabonk:</b>\n"
                    + $"  • У вас: <color={gameLineColor}>{info.LocalGameVersion}</color>    |    У хоста: <color={gameLineColor}>{info.HostGameVersion}</color>\n\n"
                    + explanation;
            }
        }

        private void BuildButtons()
        {
            if (info != null && info.HasModVersionMismatch)
            {
                updateButton = CreateActionButton(
                    "UpdateInLauncherButton",
                    "Обновить в LauncherMBC",
                    new Vector2(-175f, 26f),
                    new Vector2(320f, 56f),
                    24f,
                    OnUpdateClicked);

                closeButton = CreateActionButton(
                    "CloseMismatchButton",
                    "Закрыть",
                    new Vector2(185f, 26f),
                    new Vector2(210f, 56f),
                    26f,
                    OnCloseClicked);
            }
            else
            {
                closeButton = CreateActionButton(
                    "CloseMismatchButton",
                    "Закрыть",
                    new Vector2(0f, 26f),
                    new Vector2(240f, 56f),
                    26f,
                    OnCloseClicked);
            }
        }

        private CustomButton CreateActionButton(
            string name,
            string label,
            Vector2 anchoredPos,
            Vector2 size,
            float fontSize,
            Action onClick)
        {
            var mainMenu = Plugin.Instance?.GetMainMenu();
            if (mainMenu == null || mainMenu.btnPlay == null)
            {
                CreateFallbackButton(name, label, anchoredPos, size, fontSize, onClick);
                return null;
            }

            var buttonObj = Instantiate(mainMenu.btnPlay.gameObject);
            buttonObj.name = name;
            buttonObj.transform.SetParent(panel.transform, false);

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
                wrapper.t_text.text = label;
                wrapper.t_text.fontSize = fontSize;
                wrapper.paddingY = 6;
                var textRect = wrapper.t_text.rectTransform;
                if (textRect != null)
                {
                    textRect.sizeDelta = new Vector2(size.x - 24f, size.y - 12f);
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

        private void CreateFallbackButton(
            string name,
            string label,
            Vector2 anchoredPos,
            Vector2 size,
            float fontSize,
            Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(panel.transform, false);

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
            btn.onClick.AddListener((UnityEngine.Events.UnityAction)(() => onClick?.Invoke()));

            var labelObj = new GameObject("Label");
            labelObj.transform.SetParent(go.transform, false);
            var labelRect = labelObj.AddComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;

            var tmp = labelObj.AddComponent<TextMeshProUGUI>();
            ApplyGameFont(tmp);
            tmp.text = label;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
        }

        private static void ApplyGameFont(TextMeshProUGUI target)
        {
            if (target == null)
            {
                return;
            }

            var mainMenu = Plugin.Instance?.GetMainMenu();
            var source = mainMenu == null || mainMenu.btnPlay == null
                ? null
                : mainMenu.btnPlay.GetComponentInChildren<TextMeshProUGUI>();

            if (source != null && source.font != null)
            {
                target.font = source.font;
                target.fontSharedMaterial = source.fontSharedMaterial;
            }
        }

        protected override void Update()
        {
            base.Update();

            if (updateButton != null)
            {
                updateButton.SetInteractable(true);
            }

            if (closeButton != null)
            {
                closeButton.SetInteractable(true);
            }

            var escHeld = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt(
                (BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)KeyCode.Escape);
            if (escHeld && !wasEscapeHeld)
            {
                OnCloseClicked();
            }
            wasEscapeHeld = escHeld;
        }

        private void OnUpdateClicked()
        {
            PlaySelectSfx();

            var rejoinCode = info?.RejoinCode ?? string.Empty;
            var uri = string.IsNullOrEmpty(rejoinCode)
                ? "megabonkcoop://update"
                : $"megabonkcoop://update?rejoin={rejoinCode}";

            try
            {
                Plugin.Log.LogInfo($"[version-mismatch] Launching '{uri}' and quitting game.");
                Process.Start(new ProcessStartInfo
                {
                    FileName = uri,
                    UseShellExecute = true,
                });

                Application.Quit();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[version-mismatch] Failed to launch '{uri}': {ex.GetType().Name}: {ex.Message}");
                SetStatusText("Не удалось открыть LauncherMBC. Запустите лаунчер вручную.");
            }
        }

        private void OnCloseClicked()
        {
            PlaySelectSfx();
            CloseModal();
        }

        internal void CloseFromExternal()
        {
            CloseModal();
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

        public static void Show(VersionMismatchInfo mismatchInfo)
        {
            if (mismatchInfo == null)
            {
                return;
            }

            if (Current != null)
            {
                Current.SetInfo(mismatchInfo);
                return;
            }

            var go = new GameObject("VersionMismatchModal");
            var modal = go.AddComponent<VersionMismatchModal>();
            modal.SetInfo(mismatchInfo);
        }
    }
}
