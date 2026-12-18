using System;
using TMPro;
using UnityEngine;

namespace OmniBonk.Helpers
{
    public static class UiFontHelper
    {
        private static readonly object CacheLock = new();
        private static TMP_FontAsset cachedFont;
        private static Material cachedMaterial;

        public static void ApplyGameFont(TextMeshProUGUI label)
        {
            if (label == null)
            {
                return;
            }

            try
            {
                var (font, material) = GetCachedFont();
                if (font == null)
                {
                    return;
                }

                label.font = font;
                if (material != null)
                {
                    label.fontSharedMaterial = material;
                }
            }
            catch
            {
                // Font fallback must never break UI construction.
            }
        }

        private static (TMP_FontAsset Font, Material Material) GetCachedFont()
        {
            lock (CacheLock)
            {
                if (cachedFont != null)
                {
                    return (cachedFont, cachedMaterial);
                }

                var source = FindFontSource();
                if (source != null && source.font != null)
                {
                    cachedFont = source.font;
                    cachedMaterial = source.fontSharedMaterial;
                }

                return (cachedFont, cachedMaterial);
            }
        }

        private static TextMeshProUGUI FindFontSource()
        {
            try
            {
                var mainMenu = Plugin.Instance?.GetMainMenu();
                if (mainMenu != null && mainMenu.btnPlay != null)
                {
                    var playLabel = mainMenu.btnPlay.GetComponentInChildren<TextMeshProUGUI>();
                    if (playLabel != null && playLabel.font != null)
                    {
                        return playLabel;
                    }
                }
            }
            catch
            {
                // MainMenu may be torn down during scene transitions.
            }

            try
            {
                if (UiManager.Instance != null)
                {
                    var hudLabel = FindFirstValidLabel(UiManager.Instance.gameObject);
                    if (hudLabel != null)
                    {
                        return hudLabel;
                    }
                }
            }
            catch
            {
                // UiManager may not exist yet.
            }

            try
            {
                var canvasObj = GameObject.Find("Canvas");
                if (canvasObj != null)
                {
                    var canvasLabel = FindFirstValidLabel(canvasObj);
                    if (canvasLabel != null)
                    {
                        return canvasLabel;
                    }
                }
            }
            catch
            {
                // Ignore if Canvas is missing.
            }

            return null;
        }

        private static TextMeshProUGUI FindFirstValidLabel(GameObject root)
        {
            if (root == null)
            {
                return null;
            }

            var labels = root.RuntimeGetComponentsInChildren<TextMeshProUGUI>(true);
            for (var i = 0; i < labels.Length; i++)
            {
                var candidate = labels[i];
                if (candidate != null && candidate.font != null)
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
