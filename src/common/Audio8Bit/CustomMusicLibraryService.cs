using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OmniBonk.Common.Audio8Bit
{
    public sealed class CustomMusicLibraryService
    {
        public const string ManifestFileName = "manifest.json";
        public const string CacheFolderName = ".cache";
        public const string CrossProcessMutexName = @"Local\OmniBonk_CustomMusicLibrary";

        private static readonly TimeSpan MutexTimeout = TimeSpan.FromSeconds(30);

        private static readonly HashSet<string> SupportedExtensionsSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".wma"
        };

        private static readonly JsonSerializerOptions ManifestJsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private readonly object _manifestLock = new object();

        public CustomMusicLibraryService(string libraryDirectory)
        {
            if (string.IsNullOrWhiteSpace(libraryDirectory))
            {
                throw new ArgumentException("Library directory cannot be null or whitespace.", nameof(libraryDirectory));
            }

            LibraryDirectory = Path.GetFullPath(libraryDirectory);
            CacheDirectory = Path.Combine(LibraryDirectory, CacheFolderName);
            ManifestPath = Path.Combine(LibraryDirectory, ManifestFileName);
        }

        public string LibraryDirectory { get; }

        public string CacheDirectory { get; }

        public string ManifestPath { get; }

        public static IReadOnlyCollection<string> SupportedExtensions => SupportedExtensionsSet;

        public static bool IsSupportedAudioFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            string ext = Path.GetExtension(path);
            return !string.IsNullOrEmpty(ext) && SupportedExtensionsSet.Contains(ext);
        }

        public void EnsureDirectoriesExist()
        {
            Directory.CreateDirectory(LibraryDirectory);
            Directory.CreateDirectory(CacheDirectory);
        }

        public CustomMusicManifest LoadManifest()
        {
            return WithLibraryLock(() =>
            {
                var manifest = LoadManifestCore(out bool migrated);
                if (migrated && File.Exists(ManifestPath))
                {
                    SaveManifestCore(manifest);
                }

                return manifest;
            });
        }

        public void SaveManifest(CustomMusicManifest manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            WithLibraryLock(() => SaveManifestCore(manifest));
        }

        public CustomMusicManifest ReconcileManifest()
        {
            return WithLibraryLock(() =>
            {
                EnsureDirectoriesExist();

                var manifest = LoadManifestCore(out _);
                var existingByFileName = new Dictionary<string, CustomTrackEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var existing in manifest.Tracks)
                {
                    if (!string.IsNullOrWhiteSpace(existing.SourceFileName))
                    {
                        existingByFileName[existing.SourceFileName] = existing;
                    }
                }

                var discoveredFiles = Directory.EnumerateFiles(LibraryDirectory, "*", SearchOption.TopDirectoryOnly)
                    .Where(IsSupportedAudioFile)
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var reconciledTracks = new List<CustomTrackEntry>(discoveredFiles.Count);
                var expectedCacheNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string fullPath in discoveredFiles)
                {
                    string fileName = Path.GetFileName(fullPath);
                    string sha256 = ComputeFileSha256Hex(fullPath);
                    string expectedCache = BuildCacheFileName(sha256);
                    string expectedCachePath = Path.Combine(CacheDirectory, expectedCache);

                    if (existingByFileName.TryGetValue(fileName, out var existing))
                    {
                        bool hashChanged = !string.Equals(existing.SourceSha256, sha256, StringComparison.OrdinalIgnoreCase);
                        bool cacheChanged = !string.Equals(existing.CachedWavFileName, expectedCache, StringComparison.OrdinalIgnoreCase);
                        bool cacheMissing = !IsValidCachedWav(expectedCachePath);

                        existing.Id = string.IsNullOrWhiteSpace(existing.Id) ? BuildTrackId(fileName, sha256) : existing.Id;
                        existing.SourceFileName = fileName;
                        existing.DisplayName = string.IsNullOrWhiteSpace(existing.DisplayName) ? DeriveDisplayName(fileName) : existing.DisplayName;
                        existing.SourceSha256 = sha256;
                        existing.CachedWavFileName = expectedCache;
                        if (hashChanged || cacheChanged || cacheMissing)
                        {
                            existing.DurationSeconds = 0.0;
                        }

                        reconciledTracks.Add(existing);
                        expectedCacheNames.Add(expectedCache);
                    }
                    else
                    {
                        var entry = new CustomTrackEntry
                        {
                            Id = BuildTrackId(fileName, sha256),
                            SourceFileName = fileName,
                            DisplayName = DeriveDisplayName(fileName),
                            SourceSha256 = sha256,
                            CachedWavFileName = expectedCache,
                            DurationSeconds = 0.0,
                            Enabled = true
                        };

                        reconciledTracks.Add(entry);
                        expectedCacheNames.Add(expectedCache);
                    }
                }

                manifest.Tracks = reconciledTracks;
                CleanupOrphanCacheFilesCore(expectedCacheNames);
                SaveManifestCore(manifest);
                return manifest;
            });
        }

        public int ClearCache()
        {
            return WithLibraryLock(() =>
            {
                int deleted = 0;
                if (Directory.Exists(CacheDirectory))
                {
                    foreach (string file in Directory.EnumerateFiles(CacheDirectory, "*.wav", SearchOption.TopDirectoryOnly)
                        .Concat(Directory.EnumerateFiles(CacheDirectory, "*.tmp", SearchOption.TopDirectoryOnly)))
                    {
                        if (TryDeleteFile(file))
                        {
                            deleted++;
                        }
                    }
                }

                if (File.Exists(ManifestPath))
                {
                    var manifest = LoadManifestCore(out _);
                    foreach (var track in manifest.Tracks)
                    {
                        if (track != null)
                        {
                            track.DurationSeconds = 0.0;
                            if (!string.IsNullOrWhiteSpace(track.SourceSha256))
                            {
                                track.CachedWavFileName = BuildCacheFileName(track.SourceSha256);
                            }
                        }
                    }

                    SaveManifestCore(manifest);
                }

                return deleted;
            });
        }

        public string GetCacheFilePath(CustomTrackEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            if (string.IsNullOrWhiteSpace(entry.SourceSha256))
            {
                string sourcePath = Path.Combine(LibraryDirectory, entry.SourceFileName);
                entry.SourceSha256 = ComputeFileSha256Hex(sourcePath);
            }

            string fileName = BuildCacheFileName(entry.SourceSha256);
            entry.CachedWavFileName = fileName;
            return Path.Combine(CacheDirectory, fileName);
        }

        public string GetCacheFilePath(string sourceSha256)
        {
            return Path.Combine(CacheDirectory, BuildCacheFileName(sourceSha256));
        }

        public string EnsureConverted(CustomTrackEntry entry, CancellationToken ct = default, bool forceReconvert = false)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            EnsureDirectoriesExist();
            string sourcePath = Path.Combine(LibraryDirectory, entry.SourceFileName);
            string ioSourcePath = NormalizeIoPath(sourcePath);
            if (!File.Exists(ioSourcePath))
            {
                throw new FileNotFoundException($"Source audio file not found: {sourcePath}", sourcePath);
            }

            string currentSha = ComputeFileSha256Hex(sourcePath);
            entry.SourceSha256 = currentSha;

            string cacheFileName = BuildCacheFileName(currentSha);
            entry.CachedWavFileName = cacheFileName;
            string cachePath = Path.Combine(CacheDirectory, cacheFileName);

            if (!forceReconvert && IsValidCachedWav(cachePath))
            {
                if (entry.DurationSeconds <= 0.0)
                {
                    entry.DurationSeconds = TryProbeWavDurationSeconds(cachePath);
                }

                return cachePath;
            }

            ct.ThrowIfCancellationRequested();
            double duration = ConvertFileToOriginalWav(sourcePath, cachePath, ct);
            entry.DurationSeconds = duration;

            WithLibraryLock(() =>
            {
                var manifest = LoadManifestCore(out _);
                var target = manifest.Tracks.FirstOrDefault(t =>
                    string.Equals(t.SourceFileName, entry.SourceFileName, StringComparison.OrdinalIgnoreCase));
                if (target != null)
                {
                    target.SourceSha256 = entry.SourceSha256;
                    target.CachedWavFileName = entry.CachedWavFileName;
                    target.DurationSeconds = entry.DurationSeconds;
                    SaveManifestCore(manifest);
                }
            });

            return cachePath;
        }

        public Task<string> EnsureConvertedAsync(CustomTrackEntry entry, CancellationToken ct = default, bool forceReconvert = false)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            return Task.Run(() => EnsureConverted(entry, ct, forceReconvert), ct);
        }

        public static string BuildCacheFileName(string sourceSha256)
        {
            if (string.IsNullOrWhiteSpace(sourceSha256))
            {
                throw new ArgumentException("SHA-256 hash cannot be null or whitespace.", nameof(sourceSha256));
            }

            string normalized = sourceSha256.Trim().ToLowerInvariant();
            string sha12 = normalized.Length >= 12 ? normalized.Substring(0, 12) : normalized;
            return $"{sha12}_orig.wav";
        }

        public static string ComputeFileSha256Hex(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path cannot be null or whitespace.", nameof(filePath));
            }

            using var sha = SHA256.Create();
            using var fs = new FileStream(NormalizeIoPath(filePath), FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] hash = sha.ComputeHash(fs);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        public static string DeriveDisplayName(string fileName)
        {
            string name = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
            if (string.IsNullOrWhiteSpace(name))
            {
                return "Custom Track";
            }

            return name.Replace('_', ' ').Trim();
        }

        public static float[] DecodeToStereo(string filePath, int targetSampleRate = WavAudioCodec.CanonicalSampleRate)
        {
            string ext = Path.GetExtension(filePath);
            if (string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase))
            {
                return WavAudioCodec.ReadStereoResampled(NormalizeIoPath(filePath), targetSampleRate);
            }

            return MediaFoundationDecoder.DecodeToStereo(filePath, targetSampleRate);
        }

        public static double ConvertFileToOriginalWav(
            string sourcePath,
            string cacheWavPath,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("Source path cannot be null or whitespace.", nameof(sourcePath));
            }

            if (string.IsNullOrWhiteSpace(cacheWavPath))
            {
                throw new ArgumentException("Cache WAV path cannot be null or whitespace.", nameof(cacheWavPath));
            }

            ct.ThrowIfCancellationRequested();
            float[] stereo = DecodeToStereo(sourcePath, WavAudioCodec.CanonicalSampleRate);

            ct.ThrowIfCancellationRequested();
            WavAudioCodec.NormalizeAndLoopFade(stereo, WavAudioCodec.CanonicalSampleRate);

            ct.ThrowIfCancellationRequested();
            WavAudioCodec.WriteStereoPcm16(cacheWavPath, stereo, WavAudioCodec.CanonicalSampleRate);

            return (double)(stereo.Length / WavAudioCodec.CanonicalChannels) / WavAudioCodec.CanonicalSampleRate;
        }

        private CustomMusicManifest LoadManifestCore(out bool migrated)
        {
            migrated = false;
            if (!File.Exists(ManifestPath))
            {
                return new CustomMusicManifest();
            }

            try
            {
                string json = File.ReadAllText(ManifestPath);
                var manifest = JsonSerializer.Deserialize<CustomMusicManifest>(json, ManifestJsonOptions);
                if (manifest == null)
                {
                    return new CustomMusicManifest();
                }

                manifest.Tracks ??= new List<CustomTrackEntry>();
                migrated = MigrateManifestEntries(manifest);
                return manifest;
            }
            catch
            {
                // Treat corrupted manifest as empty so reconciliation rebuilds it safely.
                return new CustomMusicManifest();
            }
        }

        private bool MigrateManifestEntries(CustomMusicManifest manifest)
        {
            bool changed = false;
            foreach (var entry in manifest.Tracks)
            {
                if (entry == null)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(entry.SourceSha256))
                {
                    string expectedCache = BuildCacheFileName(entry.SourceSha256);
                    if (!string.Equals(entry.CachedWavFileName, expectedCache, StringComparison.OrdinalIgnoreCase))
                    {
                        entry.CachedWavFileName = expectedCache;
                        entry.DurationSeconds = 0.0;
                        changed = true;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(entry.CachedWavFileName)
                         && !entry.CachedWavFileName.EndsWith("_orig.wav", StringComparison.OrdinalIgnoreCase)
                         && !string.IsNullOrWhiteSpace(entry.SourceFileName))
                {
                    string sourcePath = Path.Combine(LibraryDirectory, entry.SourceFileName);
                    string ioSourcePath = NormalizeIoPath(sourcePath);
                    if (File.Exists(ioSourcePath))
                    {
                        entry.SourceSha256 = ComputeFileSha256Hex(sourcePath);
                        entry.CachedWavFileName = BuildCacheFileName(entry.SourceSha256);
                        entry.DurationSeconds = 0.0;
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private void SaveManifestCore(CustomMusicManifest manifest)
        {
            EnsureDirectoriesExist();
            manifest.SchemaVersion = 1;
            manifest.Tracks ??= new List<CustomTrackEntry>();

            string json = JsonSerializer.Serialize(manifest, ManifestJsonOptions);
            string tempPath = ManifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, ManifestPath, overwrite: true);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }

        private void WithLibraryLock(Action action)
        {
            WithLibraryLock<object?>(() =>
            {
                action();
                return null;
            });
        }

        private T WithLibraryLock<T>(Func<T> action)
        {
            lock (_manifestLock)
            {
                using var mutex = new Mutex(false, CrossProcessMutexName);
                bool acquired = false;
                try
                {
                    try
                    {
                        acquired = mutex.WaitOne(MutexTimeout);
                    }
                    catch (AbandonedMutexException)
                    {
                        acquired = true;
                    }

                    if (!acquired)
                    {
                        throw new TimeoutException(
                            $"Timed out waiting for custom music library lock '{CrossProcessMutexName}'.");
                    }

                    return action();
                }
                finally
                {
                    if (acquired)
                    {
                        try
                        {
                            mutex.ReleaseMutex();
                        }
                        catch
                        {
                            // Ignore release errors during teardown.
                        }
                    }
                }
            }
        }

        private void CleanupOrphanCacheFilesCore(HashSet<string> expectedCacheNames)
        {
            if (!Directory.Exists(CacheDirectory))
            {
                return;
            }

            foreach (string file in Directory.EnumerateFiles(CacheDirectory, "*.wav", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(file);
                if (!expectedCacheNames.Contains(fileName))
                {
                    TryDeleteFile(file);
                }
            }
        }

        private static string NormalizeIoPath(string filePath)
        {
            if (!OperatingSystem.IsWindows()
                || filePath.Length < MediaFoundationDecoder.LongPathThreshold
                || filePath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return filePath;
            }

            string fullPath = Path.GetFullPath(filePath);
            if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return fullPath;
            }

            if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return @"\\?\UNC\" + fullPath.Substring(2);
            }

            return @"\\?\" + fullPath;
        }

        private static bool IsValidCachedWav(string wavPath)
        {
            try
            {
                var info = new FileInfo(wavPath);
                return info.Exists && info.Length > 44;
            }
            catch
            {
                return false;
            }
        }

        private static double TryProbeWavDurationSeconds(string wavPath)
        {
            try
            {
                float[] samples = WavAudioCodec.ReadStereoFloatSamples(wavPath, out int sr, out int ch);
                return (sr > 0 && ch > 0) ? (double)samples.Length / (sr * ch) : 0.0;
            }
            catch
            {
                return 0.0;
            }
        }

        private static string BuildTrackId(string fileName, string sha256)
        {
            string sha8 = sha256.Length >= 8 ? sha256.Substring(0, 8) : sha256;
            string clean = Path.GetFileNameWithoutExtension(fileName)
                .ToLowerInvariant()
                .Replace(' ', '_');
            return $"{clean}_{sha8}";
        }

        private static bool TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    return true;
                }
            }
            catch
            {
                // Ignore deletion failure for locked/in-use files.
            }

            return false;
        }
    }
}
