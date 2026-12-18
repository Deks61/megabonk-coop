using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using OmniBonk.Common.Audio8Bit;

namespace OmniBonk.Common.Tests
{
    public class CustomMusicLibraryServiceTests
    {
        private static readonly Regex Sha256HexRegex = new Regex("^[0-9a-f]{64}$", RegexOptions.Compiled);

        [Fact]
        public async Task Reconcile_Convert_CacheHit_And_OrphanCleanup()
        {
            string tempDir = CreateTempDir();
            try
            {
                var service = new CustomMusicLibraryService(tempDir);
                string wavPath = Path.Combine(tempDir, "hero_theme.wav");
                WriteSyntheticStereoWav(wavPath, durationSeconds: 0.6);

                // Drop old v1.4.0 / orphan cache files to verify cleanup.
                Directory.CreateDirectory(service.CacheDirectory);
                string[] orphans =
                {
                    Path.Combine(service.CacheDirectory, "deadbeef0000_nes.wav"),
                    Path.Combine(service.CacheDirectory, "deadbeef0000_gb.wav"),
                    Path.Combine(service.CacheDirectory, "deadbeef0000_hybrid.wav"),
                    Path.Combine(service.CacheDirectory, "deadbeef0000_nesclassic.wav")
                };
                foreach (string orphan in orphans)
                {
                    File.WriteAllBytes(orphan, new byte[128]);
                }

                CustomMusicManifest manifest = service.ReconcileManifest();
                Assert.Single(manifest.Tracks);
                foreach (string orphan in orphans)
                {
                    Assert.False(File.Exists(orphan));
                }

                var entry = manifest.Tracks[0];
                Assert.Equal("hero_theme.wav", entry.SourceFileName);
                Assert.Equal("hero theme", entry.DisplayName);
                Assert.Matches(Sha256HexRegex, entry.SourceSha256);
                Assert.EndsWith("_orig.wav", entry.CachedWavFileName, StringComparison.OrdinalIgnoreCase);
                Assert.True(entry.Enabled);

                // First conversion generates <sha12>_orig.wav cache.
                string cacheOrig = await service.EnsureConvertedAsync(entry);
                Assert.True(File.Exists(cacheOrig));
                Assert.EndsWith("_orig.wav", cacheOrig, StringComparison.OrdinalIgnoreCase);
                Assert.InRange(entry.DurationSeconds, 0.55, 0.65);
                DateTime firstWrite = File.GetLastWriteTimeUtc(cacheOrig);

                // Verify decoded cache is 44100 Hz stereo.
                float[] cachedSamples = WavAudioCodec.ReadStereoFloatSamples(cacheOrig, out int sr, out int ch);
                Assert.Equal(44100, sr);
                Assert.Equal(2, ch);
                Assert.True(cachedSamples.Length > 44100);

                // Second call is a cache hit (no rewrite).
                string cacheHit = await service.EnsureConvertedAsync(entry);
                Assert.Equal(cacheOrig, cacheHit);
                Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(cacheHit));

                // Preserve CustomMusicOnly & per-track Enabled across reconcile.
                manifest.CustomMusicOnly = true;
                entry.Enabled = false;
                service.SaveManifest(manifest);

                CustomMusicManifest reloaded = service.ReconcileManifest();
                Assert.True(reloaded.CustomMusicOnly);
                Assert.Single(reloaded.Tracks);
                Assert.False(reloaded.Tracks[0].Enabled);
                Assert.True(File.Exists(cacheOrig));

                // Deleting the source file removes entry & cleans cache on next reconcile.
                File.Delete(wavPath);
                CustomMusicManifest afterDelete = service.ReconcileManifest();
                Assert.Empty(afterDelete.Tracks);
                Assert.False(File.Exists(cacheOrig));
            }
            finally
            {
                CleanupDir(tempDir);
            }
        }

        [Fact]
        public void ReconcileManifest_ReadsLegacyV140ManifestWithPreset_And_CleansOldCache()
        {
            string tempDir = CreateTempDir();
            try
            {
                var service = new CustomMusicLibraryService(tempDir);
                service.EnsureDirectoriesExist();

                string wavPath = Path.Combine(tempDir, "boss_battle.wav");
                WriteSyntheticStereoWav(wavPath, durationSeconds: 0.4);
                string sha = CustomMusicLibraryService.ComputeFileSha256Hex(wavPath);
                string sha12 = sha.Substring(0, 12);

                string oldNesCache = Path.Combine(service.CacheDirectory, $"{sha12}_nes.wav");
                string oldHybridCache = Path.Combine(service.CacheDirectory, $"{sha12}_hybrid8bit.wav");
                File.WriteAllBytes(oldNesCache, new byte[256]);
                File.WriteAllBytes(oldHybridCache, new byte[256]);

                string legacyManifestJson = $$"""
                {
                  "SchemaVersion": 1,
                  "CustomMusicOnly": true,
                  "DefaultPreset": "GameBoyWarm",
                  "Tracks": [
                    {
                      "Id": "boss_battle_{{sha.Substring(0, 8)}}",
                      "SourceFileName": "boss_battle.wav",
                      "DisplayName": "My Boss Track",
                      "Preset": "Hybrid8Bit",
                      "SourceSha256": "{{sha}}",
                      "CachedWavFileName": "{{sha12}}_hybrid8bit.wav",
                      "DurationSeconds": 99.9,
                      "Enabled": false
                    }
                  ]
                }
                """;
                File.WriteAllText(service.ManifestPath, legacyManifestJson);

                CustomMusicManifest reconciled = service.ReconcileManifest();
                Assert.True(reconciled.CustomMusicOnly);
                Assert.Single(reconciled.Tracks);

                var entry = reconciled.Tracks[0];
                Assert.Equal("My Boss Track", entry.DisplayName);
                Assert.False(entry.Enabled);
                Assert.Equal($"{sha12}_orig.wav", entry.CachedWavFileName);
                Assert.Equal(0.0, entry.DurationSeconds);

                Assert.False(File.Exists(oldNesCache));
                Assert.False(File.Exists(oldHybridCache));
            }
            finally
            {
                CleanupDir(tempDir);
            }
        }

        [Fact]
        public void SupportedExtensions_ExcludesMidi_IncludesAudioFormats()
        {
            Assert.True(CustomMusicLibraryService.IsSupportedAudioFile("track.mp3"));
            Assert.True(CustomMusicLibraryService.IsSupportedAudioFile("track.wav"));
            Assert.True(CustomMusicLibraryService.IsSupportedAudioFile("track.ogg"));
            Assert.True(CustomMusicLibraryService.IsSupportedAudioFile("track.flac"));
            Assert.True(CustomMusicLibraryService.IsSupportedAudioFile("track.m4a"));
            Assert.True(CustomMusicLibraryService.IsSupportedAudioFile("track.aac"));
            Assert.True(CustomMusicLibraryService.IsSupportedAudioFile("track.wma"));

            Assert.False(CustomMusicLibraryService.IsSupportedAudioFile("song.mid"));
            Assert.False(CustomMusicLibraryService.IsSupportedAudioFile("song.midi"));

            string tempDir = CreateTempDir();
            try
            {
                var service = new CustomMusicLibraryService(tempDir);
                File.WriteAllBytes(Path.Combine(tempDir, "ignored.mid"), new byte[] { 0x4D, 0x54, 0x68, 0x64 });
                CustomMusicManifest manifest = service.ReconcileManifest();
                Assert.Empty(manifest.Tracks);
            }
            finally
            {
                CleanupDir(tempDir);
            }
        }

        [Fact]
        public void ConvertFileToOriginalWav_ProducesNormalizedStereo44100WithLoopFade()
        {
            string tempDir = CreateTempDir();
            try
            {
                string srcPath = Path.Combine(tempDir, "quiet_mono_22k.wav");
                const int srcRate = 22050;
                const int srcFrames = srcRate; // 1 second
                var mono22k = new float[srcFrames];
                for (int i = 0; i < srcFrames; i++)
                {
                    // Quiet 0.04 amplitude mono signal; written as 1-channel PCM16 via custom helper.
                    mono22k[i] = 0.04f * MathF.Sin(2f * MathF.PI * 440f * i / srcRate);
                }

                WriteMonoPcm16Wav(srcPath, mono22k, srcRate);

                string outWav = Path.Combine(tempDir, "out_orig.wav");
                double duration = CustomMusicLibraryService.ConvertFileToOriginalWav(srcPath, outWav);

                Assert.True(File.Exists(outWav));
                Assert.InRange(duration, 0.98, 1.02);

                float[] decoded = WavAudioCodec.ReadStereoFloatSamples(outWav, out int sr, out int ch);
                Assert.Equal(44100, sr);
                Assert.Equal(2, ch);
                int outFrames = decoded.Length / 2;
                Assert.InRange(outFrames, 44095, 44105);

                // Seamless loop fade-in / fade-out edges should be near zero.
                Assert.InRange(MathF.Abs(decoded[0]), 0f, 0.001f);
                Assert.InRange(MathF.Abs(decoded[(outFrames - 1) * 2]), 0f, 0.001f);

                // Steady-state section should be boosted toward -14 dBFS RMS (~0.1995) and peak <= 0.95.
                double sumSq = 0.0;
                int start = (int)(0.10 * sr) * 2;
                int end = (int)(0.85 * sr) * 2;
                for (int i = start; i < end; i++)
                {
                    Assert.InRange(MathF.Abs(decoded[i]), 0f, WavAudioCodec.MaxAllowedPeak);
                    sumSq += decoded[i] * decoded[i];
                }

                double rms = Math.Sqrt(sumSq / (end - start));
                double targetRms = Math.Pow(10.0, -14.0 / 20.0);
                Assert.InRange(rms, targetRms * 0.85, targetRms * 1.15);
            }
            finally
            {
                CleanupDir(tempDir);
            }
        }

        private static void WriteSyntheticStereoWav(string path, double durationSeconds)
        {
            const int sr = 44100;
            int frames = (int)(sr * durationSeconds);
            var stereo = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                double t = (double)i / sr;
                stereo[i * 2] = 0.4f * MathF.Sin((float)(2.0 * Math.PI * 110.0 * t));
                stereo[i * 2 + 1] = 0.3f * MathF.Sin((float)(2.0 * Math.PI * 440.0 * t));
            }

            WavAudioCodec.WriteStereoPcm16(path, stereo, sr);
        }

        private static void WriteMonoPcm16Wav(string path, float[] mono, int sampleRate)
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);
            int dataSize = mono.Length * 2;

            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataSize);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((ushort)1);
            bw.Write((ushort)1);
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((ushort)2);
            bw.Write((ushort)16);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(dataSize);

            foreach (float s in mono)
            {
                short pcm = (short)Math.Clamp((int)Math.Round(s * 32767f), short.MinValue, short.MaxValue);
                bw.Write(pcm);
            }
        }

        private static string CreateTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "OmniBonk_MusicLib_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void CleanupDir(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            catch
            {
            }
        }
    }
}
