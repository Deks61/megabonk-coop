using System;
using System.IO;
using Assets.Scripts.Saves___Serialization.SaveFiles;
using BepInEx.Logging;
using OmniBonk.Common.Saves;
using OmniBonk.Configuration;
using OmniBonk.Patches;
using OmniBonk.Scripts.Modal;
using UnityEngine.SceneManagement;

namespace OmniBonk.Services
{
    public sealed class SaveSlotOperationResult
    {
        public bool Success { get; init; }
        public string Message { get; init; } = string.Empty;
        public int ActiveSlot { get; init; }
        public bool WillReloadMenu { get; init; }
    }

    public interface ISaveSlotService
    {
        int ActiveSlot { get; }
        bool CanSwitchSlots();
        SaveSlotSummary GetSummary(int slot);
        SaveSlotOperationResult SwitchSlot(int targetSlot);
        SaveSlotOperationResult CopyCurrentToSlot(int targetSlot);
        SaveSlotOperationResult ResetSlot(int slot);
        void NotifyMainMenuStarted();
    }

    internal sealed class SaveSlotService : ISaveSlotService
    {
        private const float ReloadGuardTimeoutSeconds = 6f;

        private readonly ISynchronizationService synchronizationService;
        private readonly ManualLogSource logger;

        private bool isReloadingMenu;
        private float reloadStartedAtRealtime;

        public SaveSlotService(ISynchronizationService synchronizationService, ManualLogSource logger)
        {
            this.synchronizationService = synchronizationService;
            this.logger = logger;
        }

        public int ActiveSlot => SaveSlotPaths.ClampSlot(ModConfig.ActiveSaveSlot?.Value ?? SaveSlotPaths.MinSlot);

        public void NotifyMainMenuStarted()
        {
            isReloadingMenu = false;
        }

        public bool CanSwitchSlots()
        {
            UpdateReloadGuard();

            if (isReloadingMenu)
            {
                return false;
            }

            if (synchronizationService == null
                || synchronizationService.HasNetplaySessionInitialized()
                || synchronizationService.IsLoadingNextLevel())
            {
                return false;
            }

            if (Plugin.Instance == null || Plugin.Instance.GetMainMenu() == null)
            {
                return false;
            }

            if (GameManager.Instance != null && GameManager.Instance.player != null)
            {
                return false;
            }

            if (SaveManager.Instance == null)
            {
                return false;
            }

            return !string.IsNullOrEmpty(GetSlot1ProgressionPath());
        }

        public SaveSlotSummary GetSummary(int slot)
        {
            var clamped = SaveSlotPaths.ClampSlot(slot);
            var slot1ProgressionPath = GetSlot1ProgressionPath();
            if (string.IsNullOrEmpty(slot1ProgressionPath))
            {
                return new SaveSlotSummary
                {
                    Slot = clamped,
                    StatusLabel = "Пустой"
                };
            }

            try
            {
                return SaveSlotPaths.GetSlotSummary(slot1ProgressionPath, clamped);
            }
            catch (Exception ex)
            {
                logger.LogWarning($"[save-slots] Failed to read summary for slot {clamped}: {ex.GetType().Name}: {ex.Message}");
                return new SaveSlotSummary
                {
                    Slot = clamped,
                    StatusLabel = "Ошибка чтения"
                };
            }
        }

        public SaveSlotOperationResult SwitchSlot(int targetSlot)
        {
            var target = SaveSlotPaths.ClampSlot(targetSlot);
            var current = ActiveSlot;

            if (!CanSwitchSlots())
            {
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = "Переключение слотов доступно только в главном меню вне кооп-сессии."
                };
            }

            if (target == current)
            {
                return new SaveSlotOperationResult
                {
                    Success = true,
                    ActiveSlot = current,
                    Message = $"Уже активен {SaveSlotPaths.GetSlotDisplayName(current)}."
                };
            }

            var saveManager = SaveManager.Instance;
            var slot1ProgressionPath = GetSlot1ProgressionPath();
            if (saveManager == null || string.IsNullOrEmpty(slot1ProgressionPath))
            {
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = "Менеджер сохранений ещё не готов."
                };
            }

            var switchedConfig = false;
            try
            {
                if (SaveManager.loaded && !saveManager.usingNoSave)
                {
                    try
                    {
                        saveManager.SaveProgression();
                        saveManager.SaveStats();
                    }
                    catch (Exception saveEx)
                    {
                        logger.LogWarning($"[save-slots] Could not save slot {current} before switching: {saveEx.GetType().Name}: {saveEx.Message}");
                    }
                }

                ModConfig.ActiveSaveSlot.Value = target;
                ModConfig.Save();
                switchedConfig = true;

                EnsureSlotDirectoryExists(slot1ProgressionPath, target);
                ReloadActiveSlotData(saveManager, slot1ProgressionPath, target);

                MainMenuPatches.RefreshSaveSlotsButtonLabel();
                logger.LogInfo($"[save-slots] Switched active save slot from {current} to {target}.");

                SaveSlotsPanel.CloseIfOpen();
                ReloadMainMenuScene();

                return new SaveSlotOperationResult
                {
                    Success = true,
                    ActiveSlot = target,
                    WillReloadMenu = true,
                    Message = $"Выбран {SaveSlotPaths.GetSlotDisplayName(target)}. Обновляем меню..."
                };
            }
            catch (Exception ex)
            {
                if (switchedConfig)
                {
                    try
                    {
                        ModConfig.ActiveSaveSlot.Value = current;
                        ModConfig.Save();
                    }
                    catch (Exception rollbackEx)
                    {
                        logger.LogWarning($"[save-slots] Failed to roll back ActiveSaveSlot to {current}: {rollbackEx.GetType().Name}: {rollbackEx.Message}");
                    }
                }

                logger.LogError($"[save-slots] SwitchSlot({target}) failed: {ex.GetType().Name}: {ex.Message}");
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = ActiveSlot,
                    Message = $"Не удалось переключить слот: {ex.Message}"
                };
            }
        }

        public SaveSlotOperationResult CopyCurrentToSlot(int targetSlot)
        {
            var current = ActiveSlot;
            var target = SaveSlotPaths.ClampSlot(targetSlot);

            if (!CanSwitchSlots())
            {
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = "Копирование слотов доступно только в главном меню вне кооп-сессии."
                };
            }

            if (target == current)
            {
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = "Выберите другой слот для копирования."
                };
            }

            var saveManager = SaveManager.Instance;
            var slot1ProgressionPath = GetSlot1ProgressionPath();
            if (saveManager == null || string.IsNullOrEmpty(slot1ProgressionPath))
            {
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = "Менеджер сохранений ещё не готов."
                };
            }

            try
            {
                if (SaveManager.loaded && !saveManager.usingNoSave)
                {
                    try
                    {
                        saveManager.SaveProgression();
                        saveManager.SaveStats();
                    }
                    catch (Exception saveEx)
                    {
                        logger.LogWarning($"[save-slots] Could not flush slot {current} before copy: {saveEx.GetType().Name}: {saveEx.Message}");
                    }
                }

                if (target == SaveSlotPaths.MinSlot)
                {
                    var backupDir = SaveSlotPaths.BackupSlot(slot1ProgressionPath, SaveSlotPaths.MinSlot);
                    if (!string.IsNullOrEmpty(backupDir))
                    {
                        logger.LogInfo("[save-slots] Created safety backup for slot 1 before overwrite.");
                    }
                }

                var copied = SaveSlotPaths.CopySlot(slot1ProgressionPath, current, target);
                if (copied <= 0)
                {
                    return new SaveSlotOperationResult
                    {
                        Success = false,
                        ActiveSlot = current,
                        Message = "Текущий слот пуст — нечего копировать."
                    };
                }

                logger.LogInfo($"[save-slots] Copied {copied} file(s) from slot {current} to slot {target}.");
                var extra = target == SaveSlotPaths.MinSlot ? " (старый Слот 1 сохранён в резервную копию)" : string.Empty;
                return new SaveSlotOperationResult
                {
                    Success = true,
                    ActiveSlot = current,
                    Message = $"Скопировано из «{SaveSlotPaths.GetSlotDisplayName(current)}» в «{SaveSlotPaths.GetSlotDisplayName(target)}»{extra}."
                };
            }
            catch (Exception ex)
            {
                logger.LogError($"[save-slots] CopyCurrentToSlot({target}) failed: {ex.GetType().Name}: {ex.Message}");
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = $"Не удалось скопировать слот: {ex.Message}"
                };
            }
        }

        public SaveSlotOperationResult ResetSlot(int slot)
        {
            var target = SaveSlotPaths.ClampSlot(slot);
            var current = ActiveSlot;

            if (!CanSwitchSlots())
            {
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = "Сброс слотов доступен только в главном меню вне кооп-сессии."
                };
            }

            var saveManager = SaveManager.Instance;
            var slot1ProgressionPath = GetSlot1ProgressionPath();
            if (saveManager == null || string.IsNullOrEmpty(slot1ProgressionPath))
            {
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = "Менеджер сохранений ещё не готов."
                };
            }

            try
            {
                var backupDir = SaveSlotPaths.ResetSlot(slot1ProgressionPath, target);
                var hadBackup = !string.IsNullOrEmpty(backupDir);
                if (hadBackup)
                {
                    logger.LogInfo("[save-slots] Created timestamped backup before resetting slot 1.");
                }
                else
                {
                    logger.LogInfo($"[save-slots] Reset save slot {target}.");
                }

                if (target == current)
                {
                    EnsureSlotDirectoryExists(slot1ProgressionPath, target);
                    ReloadActiveSlotData(saveManager, slot1ProgressionPath, target);
                    MainMenuPatches.RefreshSaveSlotsButtonLabel();
                    SaveSlotsPanel.CloseIfOpen();
                    ReloadMainMenuScene();

                    return new SaveSlotOperationResult
                    {
                        Success = true,
                        ActiveSlot = current,
                        WillReloadMenu = true,
                        Message = hadBackup
                            ? "Слот 1 сброшен (создана резервная копия). Обновляем меню..."
                            : $"{SaveSlotPaths.GetSlotDisplayName(target)} сброшен. Обновляем меню..."
                    };
                }

                return new SaveSlotOperationResult
                {
                    Success = true,
                    ActiveSlot = current,
                    Message = hadBackup
                        ? "Слот 1 сброшен. Создана резервная копия в OmniBonkSlots\\_backups."
                        : $"{SaveSlotPaths.GetSlotDisplayName(target)} сброшен."
                };
            }
            catch (Exception ex)
            {
                logger.LogError($"[save-slots] ResetSlot({target}) failed: {ex.GetType().Name}: {ex.Message}");
                return new SaveSlotOperationResult
                {
                    Success = false,
                    ActiveSlot = current,
                    Message = $"Не удалось сбросить слот: {ex.Message}"
                };
            }
        }

        private string GetSlot1ProgressionPath()
        {
            try
            {
                var cloudFolder = SaveManager.GetCloudFolder();
                var steamId = SaveManager.steamIdSave;
                if (string.IsNullOrWhiteSpace(cloudFolder) || steamId == 0)
                {
                    return string.Empty;
                }

                var progressionFile = string.IsNullOrWhiteSpace(SaveManager.progressionName)
                    ? SaveSlotPaths.ProgressionFileName
                    : SaveManager.progressionName;

                return Path.Combine(cloudFolder, steamId.ToString(), progressionFile);
            }
            catch (Exception ex)
            {
                logger.LogWarning($"[save-slots] Could not resolve slot 1 path: {ex.GetType().Name}: {ex.Message}");
                return string.Empty;
            }
        }

        private static void EnsureSlotDirectoryExists(string slot1ProgressionPath, int slot)
        {
            if (slot <= SaveSlotPaths.MinSlot)
            {
                return;
            }

            var slotDir = SaveSlotPaths.GetSlotDirectory(slot1ProgressionPath, slot);
            if (!string.IsNullOrEmpty(slotDir))
            {
                Directory.CreateDirectory(slotDir);
            }
        }

        private void ReloadActiveSlotData(SaveManager saveManager, string slot1ProgressionPath, int targetSlot)
        {
            var summary = SaveSlotPaths.GetSlotSummary(slot1ProgressionPath, targetSlot);
            var targetDir = SaveSlotPaths.GetSlotDirectory(slot1ProgressionPath, targetSlot);
            var hasAnySaveFile = summary.Exists
                || (!string.IsNullOrEmpty(targetDir)
                    && (File.Exists(Path.Combine(targetDir, SaveSlotPaths.ProgressionFileName + ".bak"))
                        || File.Exists(Path.Combine(targetDir, SaveSlotPaths.StatsFileName + ".bak"))));

            var previousProgression = saveManager.progression;
            var previousStats = saveManager.stats;

            if (!hasAnySaveFile)
            {
                // Avoid carrying over the previous slot's in-memory save if the game creates a fresh file.
                saveManager.progression = null;
                saveManager.stats = null;
            }

            SaveManager.loaded = false;
            saveManager.usingNoSave = false;

            try
            {
                saveManager.Load(false);
            }
            catch (Exception loadEx)
            {
                logger.LogWarning($"[save-slots] SaveManager.Load(false) threw for slot {targetSlot}: {loadEx.GetType().Name}: {loadEx.Message}");
                if (!hasAnySaveFile)
                {
                    saveManager.progression = null;
                    saveManager.stats = null;
                }
                else
                {
                    saveManager.progression = previousProgression;
                    saveManager.stats = previousStats;
                    throw;
                }
            }

            var createdFresh = false;
            if (!SaveManager.loaded || saveManager.progression == null)
            {
                var freshProgression = new ProgressionSaveFile();
                freshProgression.Init();
                saveManager.progression = freshProgression;
                createdFresh = true;
            }

            if (!SaveManager.loaded || saveManager.stats == null)
            {
                var freshStats = new StatsSaveFile();
                freshStats.Init();
                saveManager.stats = freshStats;
                createdFresh = true;
            }

            if (createdFresh)
            {
                SaveManager.loaded = true;
                try
                {
                    saveManager.SaveProgression();
                    saveManager.SaveStats();
                }
                catch (Exception saveEx)
                {
                    logger.LogWarning($"[save-slots] Could not persist fresh slot {targetSlot}: {saveEx.GetType().Name}: {saveEx.Message}");
                }

                try
                {
                    SaveManager.A_SavesLoaded?.Invoke();
                }
                catch (Exception evtEx)
                {
                    logger.LogWarning($"[save-slots] A_SavesLoaded threw after fresh init: {evtEx.GetType().Name}: {evtEx.Message}");
                }
            }
        }

        private void ReloadMainMenuScene()
        {
            isReloadingMenu = true;
            reloadStartedAtRealtime = UnityEngine.Time.realtimeSinceStartup;

            try
            {
                var transition = TransitionUI.Instance;
                if (transition != null && !transition.isTransitioning)
                {
                    transition.LoadMenu();
                    return;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning($"[save-slots] TransitionUI.LoadMenu failed, falling back to SceneManager: {ex.GetType().Name}: {ex.Message}");
            }

            try
            {
                var sceneName = TransitionUI.Instance != null && !string.IsNullOrWhiteSpace(TransitionUI.Instance.sceneMainMenuName)
                    ? TransitionUI.Instance.sceneMainMenuName
                    : "MainMenu";
                SceneManager.LoadScene(sceneName);
            }
            catch (Exception ex)
            {
                isReloadingMenu = false;
                logger.LogError($"[save-slots] SceneManager.LoadScene failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void UpdateReloadGuard()
        {
            if (isReloadingMenu
                && UnityEngine.Time.realtimeSinceStartup - reloadStartedAtRealtime > ReloadGuardTimeoutSeconds)
            {
                isReloadingMenu = false;
            }
        }
    }
}
