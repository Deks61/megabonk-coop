using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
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
            ".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".wma", ".mid", ".midi"
        };

        private static readonly JsonSerializerOptions ManifestJsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: true) }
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

                    if (existingByFileName.TryGetValue(fileName, out var existing))
                    {
                        string expectedCache = BuildCacheFileName(sha256, existing.Preset);
                        bool hashChanged = !string.Equals(existing.SourceSha256, sha256, StringComparison.OrdinalIgnoreCase);

                        existing.Id = string.IsNullOrWhiteSpace(existing.Id) ? BuildTrackId(fileName, sha256) : existing.Id;
                        existing.SourceFileName = fileName;
                        existing.DisplayName = string.IsNullOrWhiteSpace(existing.DisplayName) ? DeriveDisplayName(fileName) : existing.DisplayName;
                        existing.SourceSha256 = sha256;
                        existing.CachedWavFileName = expectedCache;
                        if (hashChanged)
                        {
                            existing.DurationSeconds = 0.0;
                        }

                        reconciledTracks.Add(existing);
                        expectedCacheNames.Add(expectedCache);
                    }
                    else
                    {
                        ChiptunePreset preset = manifest.DefaultPreset;
                        string cacheName = BuildCacheFileName(sha256, preset);
                        var entry = new CustomTrackEntry
                        {
                            Id = BuildTrackId(fileName, sha256),
                            SourceFileName = fileName,
                            DisplayName = DeriveDisplayName(fileName),
                            Preset = preset,
                            SourceSha256 = sha256,
                            CachedWavFileName = cacheName,
                            DurationSeconds = 0.0,
                            Enabled = true
                        };

                        reconciledTracks.Add(entry);
                        expectedCacheNames.Add(cacheName);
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

            string fileName = BuildCacheFileName(entry.SourceSha256, entry.Preset);
            entry.CachedWavFileName = fileName;
            return Path.Combine(CacheDirectory, fileName);
        }

        public string GetCacheFilePath(string sourceSha256, ChiptunePreset preset)
        {
            return Path.Combine(CacheDirectory, BuildCacheFileName(sourceSha256, preset));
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

            string cacheFileName = BuildCacheFileName(currentSha, entry.Preset);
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
            double duration = ConvertFileToChiptuneWav(sourcePath, cachePath, entry.Preset, ct);
            entry.DurationSeconds = duration;

            lock (_manifestLock)
            {
                var manifest = LoadManifest();
                var target = manifest.Tracks.FirstOrDefault(t =>
                    string.Equals(t.SourceFileName, entry.SourceFileName, StringComparison.OrdinalIgnoreCase));
                if (target != null)
                {
                    target.SourceSha256 = entry.SourceSha256;
                    target.Preset = entry.Preset;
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

        public static string BuildCacheFileName(string sourceSha256, ChiptunePreset preset)
        {
            if (string.IsNullOrWhiteSpace(sourceSha256))
            {
                throw new ArgumentException("SHA-256 hash cannot be null or whitespace.", nameof(sourceSha256));
            }

            string normalized = sourceSha256.Trim().ToLowerInvariant();
            string sha12 = normalized.Length >= 12 ? normalized.Substring(0, 12) : normalized;
            return $"{sha12}_{preset.ToCacheToken()}.wav";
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

        public static AudioBuffer DecodeToMono(string filePath, int targetSampleRate = PolyphonicAudioAnalyzer.AnalysisSampleRate)
        {
            string ext = Path.GetExtension(filePath);
            if (string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase))
            {
                return WavAudioCodec.ReadMono(filePath, targetSampleRate);
            }

            return MediaFoundationDecoder.DecodeToMono(filePath, targetSampleRate);
        }

        public static double ConvertFileToChiptuneWav(
            string sourcePath,
            string destinationWavPath,
            ChiptunePreset preset,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("Source path cannot be null or whitespace.", nameof(sourcePath));
            }

            if (string.IsNullOrWhiteSpace(destinationWavPath))
            {
                throw new ArgumentException("Destination WAV path cannot be null or whitespace.", nameof(destinationWavPath));
            }

            ct.ThrowIfCancellationRequested();
            string ext = Path.GetExtension(sourcePath);

            ChiptuneScore score;
            AudioBuffer? originalForHybrid = null;

            if (string.Equals(ext, ".mid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".midi", StringComparison.OrdinalIgnoreCase))
            {
                score = MidiFileParser.ParseFile(sourcePath);
            }
            else
            {
                AudioBuffer analysisBuffer = DecodeToMono(sourcePath, PolyphonicAudioAnalyzer.AnalysisSampleRate);
                ct.ThrowIfCancellationRequested();
                score = PolyphonicAudioAnalyzer.Analyze(analysisBuffer);
                if (preset == ChiptunePreset.Hybrid8Bit)
                {
                    originalForHybrid = analysisBuffer;
                }
            }

            ct.ThrowIfCancellationRequested();
            float[] stereo = ChiptuneSynthesizer.SynthesizeStereo(
                score,
                preset,
                originalSource: originalForHybrid,
                sampleRate: ChiptuneSynthesizer.OutputSampleRate);

            ct.ThrowIfCancellationRequested();
            WavAudioCodec.WriteStereoPcm16(destinationWavPath, stereo, ChiptuneSynthesizer.OutputSampleRate);

            return (double)(stereo.Length / 2) / ChiptuneSynthesizer.OutputSampleRate;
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
