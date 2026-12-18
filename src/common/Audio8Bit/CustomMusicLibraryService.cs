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
            lock (_manifestLock)
            {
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
                    return manifest;
                }
                catch
                {
                    // Treat corrupted manifest as empty so reconciliation rebuilds it safely.
                    return new CustomMusicManifest();
                }
            }
        }

        public void SaveManifest(CustomMusicManifest manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            lock (_manifestLock)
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
        }

        public CustomMusicManifest ReconcileManifest()
        {
            lock (_manifestLock)
            {
                EnsureDirectoriesExist();

                var manifest = LoadManifest();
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

                    if (existingByFileName.TryGetValue(fileName, out var existing))
                    {
                        bool hashChanged = !string.Equals(existing.SourceSha256, sha256, StringComparison.OrdinalIgnoreCase);
                        bool cacheChanged = !string.Equals(existing.CachedWavFileName, expectedCache, StringComparison.OrdinalIgnoreCase);

                        existing.Id = string.IsNullOrWhiteSpace(existing.Id) ? BuildTrackId(fileName, sha256) : existing.Id;
                        existing.SourceFileName = fileName;
                        existing.DisplayName = string.IsNullOrWhiteSpace(existing.DisplayName) ? DeriveDisplayName(fileName) : existing.DisplayName;
                        existing.SourceSha256 = sha256;
                        existing.CachedWavFileName = expectedCache;
                        if (hashChanged || cacheChanged)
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
                CleanupOrphanCacheFiles(expectedCacheNames);
                SaveManifest(manifest);
                return manifest;
            }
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

        public string EnsureConverted(CustomTrackEntry entry, CancellationToken ct = default)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            EnsureDirectoriesExist();
            string sourcePath = Path.Combine(LibraryDirectory, entry.SourceFileName);
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException($"Source audio file not found: {sourcePath}", sourcePath);
            }

            string currentSha = ComputeFileSha256Hex(sourcePath);
            entry.SourceSha256 = currentSha;

            string cacheFileName = BuildCacheFileName(currentSha);
            entry.CachedWavFileName = cacheFileName;
            string cachePath = Path.Combine(CacheDirectory, cacheFileName);

            if (IsValidCachedWav(cachePath))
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

            lock (_manifestLock)
            {
                var manifest = LoadManifest();
                var target = manifest.Tracks.FirstOrDefault(t =>
                    string.Equals(t.SourceFileName, entry.SourceFileName, StringComparison.OrdinalIgnoreCase));
                if (target != null)
                {
                    target.SourceSha256 = entry.SourceSha256;
                    target.CachedWavFileName = entry.CachedWavFileName;
                    target.DurationSeconds = entry.DurationSeconds;
                    SaveManifest(manifest);
                }
            }

            return cachePath;
        }

        public Task<string> EnsureConvertedAsync(CustomTrackEntry entry, CancellationToken ct = default)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            return Task.Run(() => EnsureConverted(entry, ct), ct);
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
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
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
                return WavAudioCodec.ReadStereoResampled(filePath, targetSampleRate);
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

        private void CleanupOrphanCacheFiles(HashSet<string> expectedCacheNames)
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

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Ignore deletion failure for locked/in-use files.
            }
        }
    }
}
