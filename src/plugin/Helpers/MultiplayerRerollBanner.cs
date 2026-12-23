using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OmniBonk.Helpers
{
    /// <summary>
    /// Top overlay banner shown when a player attempts to use quick-reset / reroll (R) in multiplayer.
    /// Uses a procedural 32x32 pixel-art wagging finger texture so TMP never renders a missing-glyph box.
    /// </summary>
    public static class MultiplayerRerollBanner
    {
        private const float TotalDuration = 2.4f;
        private const float FadeInDuration = 0.12f;
        private const float FadeOutDuration = 0.35f;
        private const float PopDuration = 0.14f;
        private const float SfxCooldown = 0.4f;
        private const int IconSize = 32;

        private static readonly string[] FingerPixelArt =
        {
            "................................",
            "............OOOO................",
            "...........OHOONO...............",
            "...........OHSSNO...............",
            "...........OHSSSO...............",
            "...........OSSSSO...............",
            "...........OSSDDO...............",
            "...........OHSSSO...............",
            "...........OHSSSO...............",
            "...........OSSSSO...............",
            "...........OSSDDO...............",
            "...........OHSSSO...............",
            "...........OHSSSO.OOO...........",
            "...........OSSSSOOHSHO..........",
            "...........OSSSDOSDSDO..........",
            ".......OOOOOSSSSOHSHO.OOO.......",
            "......OHSSSOSSSSOSDSOOHSHO......",
            "......OHSDDOSSSSOSSSSOSDSO......",
            "......OSSSSOSSSSOSSSDOSDSO......",
            "......OSSSDOSDSDOSSSSOSSSDO.....",
            "......OSSSSSSSSDSSSSSOSSSSO.....",
            "......OSSSSSSSSSSSSSSDSSSSO.....",
            "......OSSSSSSSSSSSSSSDSSDO......",
            ".......OSSSSSSSSSSSSSSSDDO......",
            ".......ODSSSSSSSSSSSSSDDO.......",
            "........ODSSSSSSSSSSSDDO........",
            ".........OOBBBBBBBBBBOO.........",
            "........OOWWWWWWWWWWWKOO........",
            "........OWCCCCCCCCCCCKKO........",
            "........OWCCCCCCCCCCCKKO........",
            "........OKCCCCCCCCKKKKOO........",
            ".........OOOOOOOOOOOOOO........."
        };

        private static GameObject bannerRoot;
        private static RectTransform panelRect;
        private static CanvasGroup canvasGroup;
        private static RawImage fingerImage;
        private static RectTransform fingerRect;
        private static Texture2D fingerTexture;
        private static TextMeshProUGUI bannerText;

        private static bool isVisible;
        private static float elapsed;
        private static float lastSfxTime = -10f;

        public static void Show()
        {
            try
            {
                EnsureBannerCreated();
                if (bannerRoot == null)
                {
                    return;
                }

                if (bannerText != null && bannerText.font == null)
                {
                    UiFontHelper.ApplyGameFont(bannerText);
                }

                elapsed = 0f;
                isVisible = true;
                if (!bannerRoot.activeSelf)
                {
                    bannerRoot.SetActive(true);
                }

                ApplyVisuals(0f);
                TryPlayUiSfx();
            }
            catch
            {
                // Overlay feedback must never interrupt gameplay patches.
            }
        }

        public static void Tick()
        {
            if (!isVisible)
            {
                return;
            }

            try
            {
                if (bannerRoot == null || canvasGroup == null || panelRect == null || fingerRect == null)
                {
                    Hide();
                    return;
                }

                var dt = Time.unscaledDeltaTime;
                if (dt > 0f)
                {
                    elapsed += dt;
                }

                if (elapsed >= TotalDuration)
                {
                    Hide();
                    return;
                }

                ApplyVisuals(elapsed);
            }
            catch
            {
                Hide();
            }
        }

        public static void Hide()
        {
            isVisible = false;
            elapsed = 0f;

            try
            {
                if (canvasGroup != null)
                {
                    canvasGroup.alpha = 0f;
                }

                if (fingerRect != null)
                {
                    fingerRect.localRotation = Quaternion.identity;
                }

                if (panelRect != null)
                {
                    panelRect.localScale = Vector3.one;
                }

                if (bannerRoot != null && bannerRoot.activeSelf)
                {
                    bannerRoot.SetActive(false);
                }
            }
            catch
            {
                // Ignore Unity teardown races.
            }
        }

        private static void ApplyVisuals(float t)
        {
            if (canvasGroup != null)
            {
                float alpha;
                if (t < FadeInDuration)
                {
                    alpha = Mathf.Clamp01(t / FadeInDuration);
                }
                else if (t > TotalDuration - FadeOutDuration)
                {
                    alpha = Mathf.Clamp01((TotalDuration - t) / FadeOutDuration);
                }
                else
                {
                    alpha = 1f;
                }

                canvasGroup.alpha = alpha;
            }

            if (fingerRect != null)
            {
                fingerRect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * 16f) * 24f);
            }

            if (panelRect != null)
            {
                var scale = 1f;
                if (t < PopDuration)
                {
                    var p = Mathf.Clamp01(t / PopDuration);
                    scale = p < 0.65f
                        ? Mathf.Lerp(0.90f, 1.04f, p / 0.65f)
                        : Mathf.Lerp(1.04f, 1.00f, (p - 0.65f) / 0.35f);
                }

                panelRect.localScale = new Vector3(scale, scale, 1f);
            }
        }

        private static void EnsureBannerCreated()
        {
            if (bannerRoot != null)
            {
                if (fingerImage != null && fingerTexture == null)
                {
                    fingerTexture = BuildFingerTexture();
                    fingerImage.texture = fingerTexture;
                }
                return;
            }

            bannerRoot = new GameObject("OmniBonk_RerollBlockedBanner");
            bannerRoot.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(bannerRoot);

            var canvas = bannerRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5050;

            var scaler = bannerRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            var borderGo = new GameObject("BannerPanel");
            borderGo.transform.SetParent(bannerRoot.transform, false);
            panelRect = borderGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.24f, 0.82f);
            panelRect.anchorMax = new Vector2(0.76f, 0.895f);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            panelRect.pivot = new Vector2(0.5f, 0.5f);

            canvasGroup = borderGo.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0f;
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;

            var borderImage = borderGo.AddComponent<Image>();
            borderImage.color = new Color(0.92f, 0.34f, 0.22f, 0.88f);
            borderImage.raycastTarget = false;

            var fillGo = new GameObject("BannerFill");
            fillGo.transform.SetParent(borderGo.transform, false);
            var fillRect = fillGo.AddComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = new Vector2(2f, 2f);
            fillRect.offsetMax = new Vector2(-2f, -2f);

            var bgImage = fillGo.AddComponent<Image>();
            bgImage.color = new Color(0.14f, 0.05f, 0.06f, 0.92f);
            bgImage.raycastTarget = false;

            var iconGo = new GameObject("WaggingFinger");
            iconGo.transform.SetParent(fillGo.transform, false);
            fingerRect = iconGo.AddComponent<RectTransform>();
            fingerRect.anchorMin = new Vector2(0f, 0.5f);
            fingerRect.anchorMax = new Vector2(0f, 0.5f);
            fingerRect.pivot = new Vector2(0.5f, 0.15f);
            fingerRect.sizeDelta = new Vector2(52f, 52f);
            fingerRect.anchoredPosition = new Vector2(50f, -18f);

            fingerTexture = BuildFingerTexture();
            fingerImage = iconGo.AddComponent<RawImage>();
            fingerImage.texture = fingerTexture;
            fingerImage.color = Color.white;
            fingerImage.raycastTarget = false;

            var textGo = new GameObject("BannerText");
            textGo.transform.SetParent(fillGo.transform, false);
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(88f, 6f);
            textRect.offsetMax = new Vector2(-28f, -6f);

            bannerText = textGo.AddComponent<TextMeshProUGUI>();
            UiFontHelper.ApplyGameFont(bannerText);
            bannerText.text = "В мультиплеере использовать её нельзя";
            bannerText.fontSize = 24f;
            bannerText.enableAutoSizing = true;
            bannerText.fontSizeMin = 16f;
            bannerText.fontSizeMax = 24f;
            bannerText.fontStyle = FontStyles.Bold;
            bannerText.alignment = TextAlignmentOptions.Center;
            bannerText.color = new Color(1f, 0.95f, 0.88f, 1f);
            bannerText.enableWordWrapping = false;
            bannerText.raycastTarget = false;

            bannerRoot.SetActive(false);
        }

        private static Texture2D BuildFingerTexture()
        {
            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;

            var transparent = new Color(0f, 0f, 0f, 0f);
            var outline = new Color(0.11f, 0.06f, 0.05f, 1f);
            var skin = new Color(0.96f, 0.76f, 0.58f, 1f);
            var skinHighlight = new Color(1.00f, 0.87f, 0.72f, 1f);
            var skinShadow = new Color(0.80f, 0.56f, 0.39f, 1f);
            var nail = new Color(1.00f, 0.94f, 0.90f, 1f);
            var shirtRim = new Color(0.95f, 0.93f, 0.90f, 1f);
            var cuff = new Color(0.76f, 0.22f, 0.20f, 1f);
            var cuffHighlight = new Color(0.92f, 0.40f, 0.28f, 1f);
            var cuffShadow = new Color(0.48f, 0.12f, 0.12f, 1f);

            for (var row = 0; row < IconSize; row++)
            {
                var line = FingerPixelArt[row];
                var y = IconSize - 1 - row;
                for (var x = 0; x < IconSize; x++)
                {
                    var color = line[x] switch
                    {
                        'O' => outline,
                        'S' => skin,
                        'H' => skinHighlight,
                        'D' => skinShadow,
                        'N' => nail,
                        'B' => shirtRim,
                        'C' => cuff,
                        'W' => cuffHighlight,
                        'K' => cuffShadow,
                        _ => transparent
                    };
                    tex.SetPixel(x, y, color);
                }
            }

            tex.Apply(false, false);
            return tex;
        }

        private static void TryPlayUiSfx()
        {
            try
            {
                var now = Time.unscaledTime;
                if (now - lastSfxTime < SfxCooldown)
                {
                    return;
                }

                var audio = AudioManager.Instance;
                var sounds = audio?.uiSelect?.sounds;
                if (audio != null && sounds != null && sounds.Length > 0 && sounds[0] != null)
                {
                    lastSfxTime = now;
                    audio.PlaySfx(sounds[0]);
                }
            }
            catch
            {
                // Ignore missing audio clip during teardown.
            }
        }
    }
}
