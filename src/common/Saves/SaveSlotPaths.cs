using System;
using System.Globalization;
using System.IO;

namespace OmniBonk.Common.Saves
{
    public sealed class SaveSlotSummary
    {
        public int Slot { get; init; }
        public bool IsMainSlot => Slot == SaveSlotPaths.MinSlot;
        public bool HasProgression { get; init; }
        public bool HasStats { get; init; }
        public bool Exists => HasProgression || HasStats;
        public DateTime? LastWriteUtc { get; init; }
        public string DisplayName => SaveSlotPaths.GetSlotDisplayName(Slot);
        public string StatusLabel { get; init; } = "Пустой";

        public string FormatStatusLabel(bool isActive)
        {
            if (isActive)
            {
                return "Активен";
            }

            return StatusLabel;
        }
    }

    public static class SaveSlotPaths
    {
        public const int MinSlot = 1;
        public const int MaxSlot = 5;
        public const string SlotsFolderName = "OmniBonkSlots";
        public const string BackupsFolderName = "_backups";
        public const string CloudFolderName = "CloudDir";
        public const string LocalFolderName = "LocalDir";
        public const string ProgressionFileName = "progression.json";
        public const string StatsFileName = "stats.json";
        public const string ConfigFileName = "config.json";
        public const string ControllersFileName = "controller_config.json";

        private static readonly string[] SlotFileNames =
        {
            ProgressionFileName,
            ProgressionFileName + ".bak",
            StatsFileName,
            StatsFileName + ".bak"
        };

        public static int ClampSlot(int slot)
        {
            if (slot < MinSlot)
            {
                return MinSlot;
            }

            if (slot > MaxSlot)
            {
                return MaxSlot;
            }

            return slot;
        }

        public static string GetSlotFolderName(int slot) => $"Slot{ClampSlot(slot)}";

        public static string GetSlotDisplayName(int slot)
        {
            var clamped = ClampSlot(slot);
            return clamped == MinSlot ? "Слот 1 (Основной)" : $"Слот {clamped}";
        }

        public static string RedirectSaveFilePath(string originalPath, int slot)
        {
            if (string.IsNullOrWhiteSpace(originalPath))
            {
                return originalPath;
            }

            var clamped = ClampSlot(slot);
            if (clamped == MinSlot)
            {
                return originalPath;
            }

            if (IsSharedSettingsFile(originalPath) || ContainsPathSegment(originalPath, LocalFolderName))
            {
                return originalPath;
            }

            var slotFolder = GetSlotFolderName(clamped);

            if (TryReplaceSegment(originalPath, CloudFolderName, slotFolder, insertSlotsFolder: true, out var redirected))
            {
                return redirected;
            }

            if (TryReplaceExistingSlotSegment(originalPath, slotFolder, out var replacedSlot))
            {
                return replacedSlot;
            }

            // Fallback when a path has neither CloudDir nor LocalDir (for example, a custom test save folder).
            return BuildFallbackRedirectPath(originalPath, slotFolder);
        }

        public static string GetSlotDirectory(string slot1ProgressionPath, int slot)
        {
            if (string.IsNullOrWhiteSpace(slot1ProgressionPath))
            {
                return string.Empty;
            }

            var redirected = RedirectSaveFilePath(slot1ProgressionPath, slot);
            return Path.GetDirectoryName(redirected) ?? string.Empty;
        }

        public static string GetSlotsRootDirectory(string slot1ProgressionPath)
        {
            if (string.IsNullOrWhiteSpace(slot1ProgressionPath))
            {
                return string.Empty;
            }

            if (TryFindLastSegment(slot1ProgressionPath, CloudFolderName, out var segStart, out _, out var sep))
            {
                var prefix = slot1ProgressionPath.Substring(0, segStart);
                return prefix + SlotsFolderName;
            }

            var slot1Dir = Path.GetDirectoryName(slot1ProgressionPath);
            if (string.IsNullOrEmpty(slot1Dir))
            {
                return SlotsFolderName;
            }

            var savesParent = Path.GetDirectoryName(slot1Dir);
            if (string.IsNullOrEmpty(savesParent))
            {
                return Path.Combine(slot1Dir, SlotsFolderName);
            }

            return Path.Combine(savesParent, SlotsFolderName);
        }

        public static SaveSlotSummary GetSlotSummary(string slot1ProgressionPath, int slot)
        {
            var clamped = ClampSlot(slot);
            var dir = GetSlotDirectory(slot1ProgressionPath, clamped);

            var hasProgression = false;
            var hasStats = false;
            DateTime? latestUtc = null;

            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                var progPath = Path.Combine(dir, ProgressionFileName);
                var statsPath = Path.Combine(dir, StatsFileName);

                if (File.Exists(progPath))
                {
                    hasProgression = true;
                    var writeUtc = File.GetLastWriteTimeUtc(progPath);
                    if (!latestUtc.HasValue || writeUtc > latestUtc.Value)
                    {
                        latestUtc = writeUtc;
                    }
                }

                if (File.Exists(statsPath))
                {
                    hasStats = true;
                    var writeUtc = File.GetLastWriteTimeUtc(statsPath);
                    if (!latestUtc.HasValue || writeUtc > latestUtc.Value)
                    {
                        latestUtc = writeUtc;
                    }
                }
            }

            var exists = hasProgression || hasStats;
            var statusLabel = exists
                ? (latestUtc.HasValue
                    ? $"Есть сейв • {latestUtc.Value.ToLocalTime().ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)}"
                    : "Есть сейв")
                : "Пустой";

            return new SaveSlotSummary
            {
                Slot = clamped,
                HasProgression = hasProgression,
                HasStats = hasStats,
                LastWriteUtc = latestUtc,
                StatusLabel = statusLabel
            };
        }

        public static int CopySlot(string slot1ProgressionPath, int fromSlot, int toSlot)
        {
            var sourceSlot = ClampSlot(fromSlot);
            var targetSlot = ClampSlot(toSlot);
            if (sourceSlot == targetSlot)
            {
                return 0;
            }

            var sourceDir = GetSlotDirectory(slot1ProgressionPath, sourceSlot);
            var targetDir = GetSlotDirectory(slot1ProgressionPath, targetSlot);
            if (string.IsNullOrEmpty(sourceDir) || string.IsNullOrEmpty(targetDir))
            {
                return 0;
            }

            Directory.CreateDirectory(targetDir);

            var copied = 0;
            for (var i = 0; i < SlotFileNames.Length; i++)
            {
                var fileName = SlotFileNames[i];
                var src = Path.Combine(sourceDir, fileName);
                var dst = Path.Combine(targetDir, fileName);

                if (File.Exists(src))
                {
                    File.Copy(src, dst, overwrite: true);
                    copied++;
                }
            }

            // Avoid leaving stale files from a previous save in the target slot if at least one file was copied.
            if (copied > 0)
            {
                for (var i = 0; i < SlotFileNames.Length; i++)
                {
                    var fileName = SlotFileNames[i];
                    var src = Path.Combine(sourceDir, fileName);
                    var dst = Path.Combine(targetDir, fileName);

                    if (!File.Exists(src) && File.Exists(dst))
                    {
                        File.Delete(dst);
                    }
                }
            }

            return copied;
        }

        public static string? BackupSlot(string slot1ProgressionPath, int slot, DateTime? utcNow = null)
        {
            var clamped = ClampSlot(slot);
            var slotDir = GetSlotDirectory(slot1ProgressionPath, clamped);
            if (string.IsNullOrEmpty(slotDir) || !Directory.Exists(slotDir))
            {
                return null;
            }

            var hasAnyFile = false;
            for (var i = 0; i < SlotFileNames.Length; i++)
            {
                if (File.Exists(Path.Combine(slotDir, SlotFileNames[i])))
                {
                    hasAnyFile = true;
                    break;
                }
            }

            if (!hasAnyFile)
            {
                return null;
            }

            var slotsRoot = GetSlotsRootDirectory(slot1ProgressionPath);
            var timestamp = (utcNow ?? DateTime.UtcNow).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var baseBackupDir = Path.Combine(slotsRoot, BackupsFolderName, $"slot{clamped}_{timestamp}");
            var backupDir = baseBackupDir;
            var suffix = 1;
            while (Directory.Exists(backupDir))
            {
                backupDir = $"{baseBackupDir}-{suffix}";
                suffix++;
            }

            Directory.CreateDirectory(backupDir);

            for (var i = 0; i < SlotFileNames.Length; i++)
            {
                var fileName = SlotFileNames[i];
                var src = Path.Combine(slotDir, fileName);
                if (File.Exists(src))
                {
                    File.Copy(src, Path.Combine(backupDir, fileName), overwrite: true);
                }
            }

            return backupDir;
        }

        public static string? ResetSlot(string slot1ProgressionPath, int slot, DateTime? utcNow = null)
        {
            var clamped = ClampSlot(slot);
            string? backupDir = null;

            if (clamped == MinSlot)
            {
                backupDir = BackupSlot(slot1ProgressionPath, clamped, utcNow);
            }

            var slotDir = GetSlotDirectory(slot1ProgressionPath, clamped);
            if (!string.IsNullOrEmpty(slotDir) && Directory.Exists(slotDir))
            {
                for (var i = 0; i < SlotFileNames.Length; i++)
                {
                    var filePath = Path.Combine(slotDir, SlotFileNames[i]);
                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                    }
                }
            }

            return backupDir;
        }

        private static bool IsSharedSettingsFile(string path)
        {
            var fileName = ExtractFileName(path);
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            return fileName.Equals(ConfigFileName, StringComparison.OrdinalIgnoreCase)
                || fileName.Equals(ConfigFileName + ".bak", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals(ControllersFileName, StringComparison.OrdinalIgnoreCase)
                || fileName.Equals(ControllersFileName + ".bak", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractFileName(string path)
        {
            var lastSep = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
            return lastSep >= 0 ? path.Substring(lastSep + 1) : path;
        }

        private static bool ContainsPathSegment(string path, string segment)
        {
            return TryFindLastSegment(path, segment, out _, out _, out _);
        }

        private static bool TryReplaceSegment(
            string path,
            string segment,
            string slotFolder,
            bool insertSlotsFolder,
            out string result)
        {
            if (!TryFindLastSegment(path, segment, out var segStart, out var segEnd, out var sep))
            {
                result = path;
                return false;
            }

            var replacement = insertSlotsFolder
                ? $"{SlotsFolderName}{sep}{slotFolder}"
                : slotFolder;

            result = path.Substring(0, segStart) + replacement + path.Substring(segEnd);
            return true;
        }

        private static bool TryReplaceExistingSlotSegment(string path, string slotFolder, out string result)
        {
            if (!TryFindLastSegment(path, SlotsFolderName, out _, out var segEnd, out var sep))
            {
                result = path;
                return false;
            }

            if (segEnd >= path.Length || !IsSeparator(path[segEnd]))
            {
                result = path;
                return false;
            }

            var slotStart = segEnd + 1;
            var slotEnd = slotStart;
            while (slotEnd < path.Length && !IsSeparator(path[slotEnd]))
            {
                slotEnd++;
            }

            var existing = path.Substring(slotStart, slotEnd - slotStart);
            if (!existing.StartsWith("Slot", StringComparison.OrdinalIgnoreCase))
            {
                result = path;
                return false;
            }

            result = path.Substring(0, slotStart) + slotFolder + path.Substring(slotEnd);
            return true;
        }

        private static bool TryFindLastSegment(
            string path,
            string targetSegment,
            out int startIndex,
            out int endIndex,
            out char separator)
        {
            startIndex = -1;
            endIndex = -1;
            separator = Path.DirectorySeparatorChar;

            var pos = 0;
            while (pos < path.Length)
            {
                while (pos < path.Length && IsSeparator(path[pos]))
                {
                    pos++;
                }

                if (pos >= path.Length)
                {
                    break;
                }

                var segStart = pos;
                while (pos < path.Length && !IsSeparator(path[pos]))
                {
                    pos++;
                }

                var segEnd = pos;
                var segLen = segEnd - segStart;
                if (segLen == targetSegment.Length
                    && string.Compare(path, segStart, targetSegment, 0, segLen, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    startIndex = segStart;
                    endIndex = segEnd;
                    if (segEnd < path.Length)
                    {
                        separator = path[segEnd];
                    }
                    else if (segStart > 0)
                    {
                        separator = path[segStart - 1];
                    }
                }
            }

            return startIndex >= 0;
        }

        private static string BuildFallbackRedirectPath(string originalPath, string slotFolder)
        {
            var sep = originalPath.Contains('\\') ? '\\' : (originalPath.Contains('/') ? '/' : Path.DirectorySeparatorChar);
            var fileName = ExtractFileName(originalPath);
            var lastSep = Math.Max(originalPath.LastIndexOf('\\'), originalPath.LastIndexOf('/'));
            if (lastSep < 0)
            {
                return $"{SlotsFolderName}{sep}{slotFolder}{sep}{fileName}";
            }

            var parentDir = originalPath.Substring(0, lastSep);
            var prevSep = Math.Max(parentDir.LastIndexOf('\\'), parentDir.LastIndexOf('/'));
            if (prevSep < 0)
            {
                return $"{parentDir}{sep}{SlotsFolderName}{sep}{slotFolder}{sep}{fileName}";
            }

            var rootDir = parentDir.Substring(0, prevSep);
            var idSegment = parentDir.Substring(prevSep + 1);
            return $"{rootDir}{sep}{SlotsFolderName}{sep}{slotFolder}{sep}{idSegment}{sep}{fileName}";
        }

        private static bool IsSeparator(char c) => c == '\\' || c == '/';
    }
}
