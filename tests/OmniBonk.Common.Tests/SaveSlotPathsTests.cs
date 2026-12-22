using System;
using System.IO;
using OmniBonk.Common.Saves;
using Xunit;

namespace OmniBonk.Common.Tests
{
    public sealed class SaveSlotPathsTests : IDisposable
    {
        private readonly string tempRoot;
        private readonly string slot1ProgressionPath;

        public SaveSlotPathsTests()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "OmniBonkSaveSlotTests_" + Guid.NewGuid().ToString("N"));
            var slot1Dir = Path.Combine(tempRoot, "Saves", SaveSlotPaths.CloudFolderName, "123456789");
            Directory.CreateDirectory(slot1Dir);
            slot1ProgressionPath = Path.Combine(slot1Dir, SaveSlotPaths.ProgressionFileName);
        }

        public void Dispose()
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Theory]
        [InlineData(-5, 1)]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(3, 3)]
        [InlineData(5, 5)]
        [InlineData(99, 5)]
        public void ClampSlot_BoundsToValidRange(int input, int expected)
        {
            Assert.Equal(expected, SaveSlotPaths.ClampSlot(input));
        }

        [Fact]
        public void RedirectSaveFilePath_Slot1_ReturnsOriginalPathUnchanged()
        {
            var original = @"D:\GameSaves\Saves\CloudDir\100001\progression.json";
            Assert.Equal(original, SaveSlotPaths.RedirectSaveFilePath(original, 1));
            Assert.Equal(original, SaveSlotPaths.RedirectSaveFilePath(original, 0));
        }

        [Theory]
        [InlineData(2, @"D:\GameSaves\Saves\OmniBonkSlots\Slot2\100001\progression.json")]
        [InlineData(5, @"D:\GameSaves\Saves\OmniBonkSlots\Slot5\100001\progression.json")]
        public void RedirectSaveFilePath_Slots2To5_IsolatesOutsideCloudDir(int slot, string expected)
        {
            var original = @"D:\GameSaves\Saves\CloudDir\100001\progression.json";
            var redirected = SaveSlotPaths.RedirectSaveFilePath(original, slot);
            Assert.Equal(expected, redirected);
            Assert.DoesNotContain("CloudDir", redirected, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void RedirectSaveFilePath_HandlesDifferentCloudDirCasingAndForwardSlashes()
        {
            var original = "/home/player/Saves/clouddir/100001/stats.json";
            var redirected = SaveSlotPaths.RedirectSaveFilePath(original, 3);
            Assert.Equal("/home/player/Saves/OmniBonkSlots/Slot3/100001/stats.json", redirected);
        }

        [Fact]
        public void RedirectSaveFilePath_IsIdempotentForAlreadyRedirectedSlot()
        {
            var slot2 = @"D:\GameSaves\Saves\OmniBonkSlots\Slot2\100001\progression.json";
            var slot4 = SaveSlotPaths.RedirectSaveFilePath(slot2, 4);
            Assert.Equal(@"D:\GameSaves\Saves\OmniBonkSlots\Slot4\100001\progression.json", slot4);
        }

        [Theory]
        [InlineData(@"D:\GameSaves\Saves\LocalDir\config.json")]
        [InlineData(@"D:\GameSaves\Saves\CloudDir\100001\config.json")]
        [InlineData(@"D:\GameSaves\Saves\CloudDir\100001\controller_config.json")]
        [InlineData(@"D:\GameSaves\Saves\LocalDir\100001\controller_config.json")]
        public void RedirectSaveFilePath_NeverRedirectsSharedConfigOrControllerFiles(string original)
        {
            for (var slot = SaveSlotPaths.MinSlot; slot <= SaveSlotPaths.MaxSlot; slot++)
            {
                Assert.Equal(original, SaveSlotPaths.RedirectSaveFilePath(original, slot));
            }
        }

        [Fact]
        public void GetSlotSummary_ReportsEmptyAndExistingSlotsWithFormattedDate()
        {
            var empty = SaveSlotPaths.GetSlotSummary(slot1ProgressionPath, 2);
            Assert.False(empty.Exists);
            Assert.Equal("Пустой", empty.StatusLabel);
            Assert.Equal("Слот 2", empty.DisplayName);

            File.WriteAllText(slot1ProgressionPath, "{\"silver\":10}");
            var expectedUtc = new DateTime(2026, 12, 22, 18, 30, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(slot1ProgressionPath, expectedUtc);

            var main = SaveSlotPaths.GetSlotSummary(slot1ProgressionPath, 1);
            Assert.True(main.Exists);
            Assert.True(main.HasProgression);
            Assert.False(main.HasStats);
            Assert.True(main.IsMainSlot);
            Assert.Equal("Слот 1 (Основной)", main.DisplayName);
            Assert.StartsWith("Есть сейв • ", main.StatusLabel);
            Assert.Equal("Активен", main.FormatStatusLabel(isActive: true));
        }

        [Fact]
        public void CopySlot_CopiesProgressionStatsAndBackups_AndRemovesStaleFiles()
        {
            var slot1Dir = SaveSlotPaths.GetSlotDirectory(slot1ProgressionPath, 1);
            var slot2Dir = SaveSlotPaths.GetSlotDirectory(slot1ProgressionPath, 2);
            Directory.CreateDirectory(slot2Dir);

            File.WriteAllText(Path.Combine(slot1Dir, "progression.json"), "prog-1");
            File.WriteAllText(Path.Combine(slot1Dir, "progression.json.bak"), "prog-bak-1");
            File.WriteAllText(Path.Combine(slot1Dir, "stats.json"), "stats-1");
            // Stale .bak in target slot should be removed after copy.
            File.WriteAllText(Path.Combine(slot2Dir, "stats.json.bak"), "stale");

            var copied = SaveSlotPaths.CopySlot(slot1ProgressionPath, 1, 2);

            Assert.Equal(3, copied);
            Assert.Equal("prog-1", File.ReadAllText(Path.Combine(slot2Dir, "progression.json")));
            Assert.Equal("prog-bak-1", File.ReadAllText(Path.Combine(slot2Dir, "progression.json.bak")));
            Assert.Equal("stats-1", File.ReadAllText(Path.Combine(slot2Dir, "stats.json")));
            Assert.False(File.Exists(Path.Combine(slot2Dir, "stats.json.bak")));
        }

        [Fact]
        public void ResetSlot_Slot1_CreatesTimestampedBackupBeforeDeleting()
        {
            var slot1Dir = SaveSlotPaths.GetSlotDirectory(slot1ProgressionPath, 1);
            File.WriteAllText(Path.Combine(slot1Dir, "progression.json"), "main-prog");
            File.WriteAllText(Path.Combine(slot1Dir, "progression.json.bak"), "main-prog-bak");
            File.WriteAllText(Path.Combine(slot1Dir, "stats.json"), "main-stats");
            File.WriteAllText(Path.Combine(slot1Dir, "stats.json.bak"), "main-stats-bak");

            var fixedUtc = new DateTime(2026, 12, 22, 20, 15, 30, DateTimeKind.Utc);
            var backupDir = SaveSlotPaths.ResetSlot(slot1ProgressionPath, 1, fixedUtc);

            Assert.NotNull(backupDir);
            Assert.EndsWith(Path.Combine(SaveSlotPaths.SlotsFolderName, SaveSlotPaths.BackupsFolderName, "slot1_20261222-201530"), backupDir!);
            Assert.True(Directory.Exists(backupDir));
            Assert.Equal("main-prog", File.ReadAllText(Path.Combine(backupDir, "progression.json")));
            Assert.Equal("main-prog-bak", File.ReadAllText(Path.Combine(backupDir, "progression.json.bak")));
            Assert.Equal("main-stats", File.ReadAllText(Path.Combine(backupDir, "stats.json")));
            Assert.Equal("main-stats-bak", File.ReadAllText(Path.Combine(backupDir, "stats.json.bak")));

            Assert.False(File.Exists(Path.Combine(slot1Dir, "progression.json")));
            Assert.False(File.Exists(Path.Combine(slot1Dir, "progression.json.bak")));
            Assert.False(File.Exists(Path.Combine(slot1Dir, "stats.json")));
            Assert.False(File.Exists(Path.Combine(slot1Dir, "stats.json.bak")));
        }

        [Fact]
        public void ResetSlot_Slot2_DeletesWithoutBackup()
        {
            var slot2Dir = SaveSlotPaths.GetSlotDirectory(slot1ProgressionPath, 2);
            Directory.CreateDirectory(slot2Dir);
            File.WriteAllText(Path.Combine(slot2Dir, "progression.json"), "alt-prog");
            File.WriteAllText(Path.Combine(slot2Dir, "stats.json"), "alt-stats");

            var backupDir = SaveSlotPaths.ResetSlot(slot1ProgressionPath, 2);

            Assert.Null(backupDir);
            Assert.False(File.Exists(Path.Combine(slot2Dir, "progression.json")));
            Assert.False(File.Exists(Path.Combine(slot2Dir, "stats.json")));
        }
    }
}
