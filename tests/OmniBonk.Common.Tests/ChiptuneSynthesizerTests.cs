using System;
using OmniBonk.Common.Audio8Bit;

namespace OmniBonk.Common.Tests
{
    public class ChiptuneSynthesizerTests
    {
        [Theory]
        [InlineData(ChiptunePreset.NesClassic)]
        [InlineData(ChiptunePreset.GameBoyWarm)]
        [InlineData(ChiptunePreset.Hybrid8Bit)]
        public void SynthesizeStereo_AllPresets_AreFiniteNormalizedAndLoopSafe(ChiptunePreset preset)
        {
            var score = BuildSampleScore();
            AudioBuffer source = BuildSourceAudio(1.5);

            float[] stereo = ChiptuneSynthesizer.SynthesizeStereo(score, preset, originalSource: source, sampleRate: 44100);

            Assert.NotEmpty(stereo);
            Assert.Equal(0, stereo.Length % 2);

            float peak = 0f;
            double sumSq = 0.0;
            for (int i = 0; i < stereo.Length; i++)
            {
                float s = stereo[i];
                Assert.True(float.IsFinite(s), $"Sample {i} is not finite for preset {preset}.");
                float abs = MathF.Abs(s);
                if (abs > peak) peak = abs;
                sumSq += s * s;
            }

            double rms = Math.Sqrt(sumSq / stereo.Length);
            Assert.True(rms > 0.05, $"Expected audible RMS energy for {preset}, got {rms:F4}.");
            Assert.True(peak <= ChiptuneSynthesizer.MaxAllowedPeak + 0.0001f,
                $"Expected peak <= {ChiptuneSynthesizer.MaxAllowedPeak}, got {peak:F4} for {preset}.");

            // Smooth loop edges: first and last stereo frames must be faded to zero.
            Assert.Equal(0f, stereo[0], precision: 4);
            Assert.Equal(0f, stereo[1], precision: 4);
            Assert.Equal(0f, stereo[stereo.Length - 2], precision: 4);
            Assert.Equal(0f, stereo[stereo.Length - 1], precision: 4);
        }

        [Fact]
        public void SynthesizeStereo_PresetsProduceDistinctWaveforms()
        {
            var score = BuildSampleScore();
            AudioBuffer source = BuildSourceAudio(1.5);

            float[] nes = ChiptuneSynthesizer.SynthesizeStereo(score, ChiptunePreset.NesClassic, source);
            float[] gb = ChiptuneSynthesizer.SynthesizeStereo(score, ChiptunePreset.GameBoyWarm, source);
            float[] hybrid = ChiptuneSynthesizer.SynthesizeStereo(score, ChiptunePreset.Hybrid8Bit, source);

            Assert.True(ComputeMeanAbsDiff(nes, gb) > 0.02, "NesClassic and GameBoyWarm should sound distinct.");
            Assert.True(ComputeMeanAbsDiff(nes, hybrid) > 0.02, "NesClassic and Hybrid8Bit should sound distinct.");
        }

        private static ChiptuneScore BuildSampleScore()
        {
            var score = new ChiptuneScore { DurationSeconds = 1.5 };
            score.Pulse1.Add(new ChiptuneNoteEvent(0.0, 0.7, 76, 0.9f));
            score.Pulse1.Add(new ChiptuneNoteEvent(0.7, 0.8, 79, 0.9f));
            score.Pulse2.Add(new ChiptuneNoteEvent(0.0, 0.7, 69, 0.75f));
            score.Pulse2.Add(new ChiptuneNoteEvent(0.7, 0.8, 72, 0.75f));
            score.TriangleBass.Add(new ChiptuneNoteEvent(0.0, 0.75, 45, 0.95f));
            score.TriangleBass.Add(new ChiptuneNoteEvent(0.75, 0.75, 48, 0.95f));
            score.Drums.Add(new ChiptuneDrumEvent(0.0, ChiptuneDrumKind.Kick, 1.0f));
            score.Drums.Add(new ChiptuneDrumEvent(0.375, ChiptuneDrumKind.HiHat, 0.7f));
            score.Drums.Add(new ChiptuneDrumEvent(0.75, ChiptuneDrumKind.Snare, 0.9f));
            score.Drums.Add(new ChiptuneDrumEvent(1.125, ChiptuneDrumKind.HiHat, 0.7f));
            return score;
        }

        private static AudioBuffer BuildSourceAudio(double durationSeconds)
        {
            const int sr = 22050;
            int n = (int)(sr * durationSeconds);
            var samples = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sr;
                samples[i] =
                    (0.4f * MathF.Sin((float)(2.0 * Math.PI * 330.0 * t))) +
                    (0.3f * MathF.Sin((float)(2.0 * Math.PI * 880.0 * t)));
            }

            return new AudioBuffer(samples, sr);
        }

        private static double ComputeMeanAbsDiff(float[] a, float[] b)
        {
            int len = Math.Min(a.Length, b.Length);
            double sum = 0.0;
            for (int i = 0; i < len; i++)
            {
                sum += Math.Abs(a[i] - b[i]);
            }

            return len > 0 ? sum / len : 0.0;
        }
    }
}
