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
        public async Task Reconcile_Convert_CacheHit_PresetChange_And_OrphanCleanup()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "OmniBonk_MusicLib_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var service = new CustomMusicLibraryService(tempDir);
                string wavPath = Path.Combine(tempDir, "hero_theme.wav");
                WriteSyntheticWav(wavPath, durationSeconds: 0.6);

                // Drop an orphan cache file to verify cleanup.
                Directory.CreateDirectory(service.CacheDirectory);
                string orphanPath = Path.Combine(service.CacheDirectory, "deadbeef0000_nesclassic.wav");
                File.WriteAllBytes(orphanPath, new byte[128]);

                CustomMusicManifest manifest = service.ReconcileManifest();
                Assert.Single(manifest.Tracks);
                Assert.False(File.Exists(orphanPath));

                var entry = manifest.Tracks[0];
                Assert.Equal("hero_theme.wav", entry.SourceFileName);
                Assert.Equal("hero theme", entry.DisplayName);
                Assert.Matches(Sha256HexRegex, entry.SourceSha256);
                Assert.Equal(ChiptunePreset.NesClassic, entry.Preset);
                Assert.True(entry.Enabled);

                // First conversion generates cache WAV.
                string cacheNes = await service.EnsureConvertedAsync(entry);
                Assert.True(File.Exists(cacheNes));
                Assert.EndsWith("_nesclassic.wav", cacheNes, StringComparison.OrdinalIgnoreCase);
                Assert.True(entry.DurationSeconds > 0.4);
                DateTime firstWrite = File.GetLastWriteTimeUtc(cacheNes);

                // Second call is a cache hit (no rewrite).
                string cacheHit = await service.EnsureConvertedAsync(entry);
                Assert.Equal(cacheNes, cacheHit);
                Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(cacheHit));

                // Preserve CustomMusicOnly & per-track Enabled across reconcile.
                manifest.CustomMusicOnly = true;
                manifest.DefaultPreset = ChiptunePreset.GameBoyWarm;
                entry.Preset = ChiptunePreset.GameBoyWarm;
                entry.Enabled = false;
                service.SaveManifest(manifest);

                CustomMusicManifest reloaded = service.ReconcileManifest();
                Assert.True(reloaded.CustomMusicOnly);
                Assert.Equal(ChiptunePreset.GameBoyWarm, reloaded.DefaultPreset);
                Assert.Single(reloaded.Tracks);
                Assert.Equal(ChiptunePreset.GameBoyWarm, reloaded.Tracks[0].Preset);
                Assert.False(reloaded.Tracks[0].Enabled);
                Assert.False(File.Exists(cacheNes)); // Old preset cache cleaned up as orphan.

                // Convert under new preset.
                string cacheGb = await service.EnsureConvertedAsync(reloaded.Tracks[0]);
                Assert.True(File.Exists(cacheGb));
                Assert.EndsWith("_gameboywarm.wav", cacheGb, StringComparison.OrdinalIgnoreCase);

                // Deleting the source file removes entry & cleans cache on next reconcile.
                File.Delete(wavPath);
                CustomMusicManifest afterDelete = service.ReconcileManifest();
                Assert.Empty(afterDelete.Tracks);
                Assert.False(File.Exists(cacheGb));
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                }
            }
        }

        [Fact]
        public void ConvertFileToChiptuneWav_SupportsMidiInput()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "OmniBonk_MidiConv_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string midiPath = Path.Combine(tempDir, "tiny.mid");
                byte[] midi =
                {
                    (byte)'M', (byte)'T', (byte)'h', (byte)'d', 0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0,
                    (byte)'M', (byte)'T', (byte)'r', (byte)'k', 0, 0, 0, 19,
                    0x00, 0x90, 69, 100,
                    0x83, 0x60, 0x80, 69, 0,
                    0x00, 0x90, 45, 100,
                    0x83, 0x60, 0x80, 45, 0,
                    0x00, 0xFF, 0x2F, 0x00
                };
                // Fix MTrk chunk length accurately.
                midi[21] = (byte)(midi.Length - 22);
                File.WriteAllBytes(midiPath, midi);

                string outWav = Path.Combine(tempDir, "tiny_8bit.wav");
                double duration = CustomMusicLibraryService.ConvertFileToChiptuneWav(midiPath, outWav, ChiptunePreset.NesClassic);

                Assert.True(File.Exists(outWav));
                Assert.InRange(duration, 0.9, 1.2);
                float[] samples = WavAudioCodec.ReadStereoFloatSamples(outWav, out int sr, out int ch);
                Assert.Equal(44100, sr);
                Assert.Equal(2, ch);
                Assert.True(samples.Length > 44100);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                }
            }
        }

        private static void WriteSyntheticWav(string path, double durationSeconds)
        {
            const int sr = 44100;
            int frames = (int)(sr * durationSeconds);
            var stereo = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                double t = (double)i / sr;
                float s = (0.4f * MathF.Sin((float)(2.0 * Math.PI * 110.0 * t))) +
                          (0.3f * MathF.Sin((float)(2.0 * Math.PI * 440.0 * t)));
                stereo[i * 2] = s;
                stereo[i * 2 + 1] = s;
            }

            WavAudioCodec.WriteStereoPcm16(path, stereo, sr);
        }
    }
}
