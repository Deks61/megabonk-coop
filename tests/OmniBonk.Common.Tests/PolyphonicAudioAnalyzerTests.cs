using System;
using System.Linq;
using OmniBonk.Common.Audio8Bit;

namespace OmniBonk.Common.Tests
{
    public class PolyphonicAudioAnalyzerTests
    {
        [Fact]
        public void Analyze_DetectsBassLeadHarmony_A2_A4_E5()
        {
            const int sr = PolyphonicAudioAnalyzer.AnalysisSampleRate;
            const double duration = 1.2;
            int totalSamples = (int)(sr * duration);
            var samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / sr;
                // A2 (110 Hz, MIDI 45) + A4 (440 Hz, MIDI 69) + E5 (659.25 Hz, MIDI 76)
                samples[i] =
                    (0.45f * MathF.Sin((float)(2.0 * Math.PI * 110.0 * t))) +
                    (0.32f * MathF.Sin((float)(2.0 * Math.PI * 440.0 * t))) +
                    (0.28f * MathF.Sin((float)(2.0 * Math.PI * 659.25 * t)));
            }

            ChiptuneScore score = PolyphonicAudioAnalyzer.Analyze(new AudioBuffer(samples, sr));

            Assert.Contains(score.TriangleBass, n => n.MidiNote == 45);
            var upperNotes = score.Pulse1.Select(n => n.MidiNote)
                .Concat(score.Pulse2.Select(n => n.MidiNote))
                .Distinct()
                .ToList();

            Assert.Contains(69, upperNotes);
            Assert.Contains(76, upperNotes);
        }

        [Fact]
        public void Analyze_DetectsKickAndHiHatOnsets()
        {
            const int sr = PolyphonicAudioAnalyzer.AnalysisSampleRate;
            const double duration = 2.0;
            int totalSamples = (int)(sr * duration);
            var samples = new float[totalSamples];
            var rng = new Random(12345);

            // Kick hits at 0.3s, 0.9s, 1.5s
            foreach (double hit in new[] { 0.30, 0.90, 1.50 })
            {
                int start = (int)(hit * sr);
                int len = (int)(0.10 * sr);
                float phase = 0f;
                for (int i = 0; i < len && start + i < totalSamples; i++)
                {
                    double t = (double)i / sr;
                    float freq = 50f + 90f * MathF.Exp((float)(-t / 0.025));
                    float env = MathF.Exp((float)(-t / 0.04));
                    samples[start + i] += MathF.Sin(2f * MathF.PI * phase) * env * 0.9f;
                    phase += freq / sr;
                }
            }

            // HiHat bursts at 0.6s, 1.2s, 1.8s (high-pass noise difference)
            foreach (double hit in new[] { 0.60, 1.20, 1.80 })
            {
                int start = (int)(hit * sr);
                int len = (int)(0.05 * sr);
                float prev = 0f;
                for (int i = 0; i < len && start + i < totalSamples; i++)
                {
                    double t = (double)i / sr;
                    float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                    float hp = n - prev;
                    prev = n;
                    float env = MathF.Exp((float)(-t / 0.015));
                    samples[start + i] += hp * env * 0.45f;
                }
            }

            ChiptuneScore score = PolyphonicAudioAnalyzer.Analyze(new AudioBuffer(samples, sr));

            Assert.True(score.Drums.Count(d => d.Kind == ChiptuneDrumKind.Kick) >= 2,
                $"Expected at least 2 kick hits, got {score.Drums.Count(d => d.Kind == ChiptuneDrumKind.Kick)}.");
            Assert.True(score.Drums.Count(d => d.Kind == ChiptuneDrumKind.HiHat || d.Kind == ChiptuneDrumKind.Snare) >= 2,
                $"Expected at least 2 hi-hat/snare hits, got {score.Drums.Count(d => d.Kind != ChiptuneDrumKind.Kick)}.");
        }

        [Fact]
        public void Analyze_Silence_ProducesEmptyScore()
        {
            var silence = new AudioBuffer(new float[PolyphonicAudioAnalyzer.AnalysisSampleRate], PolyphonicAudioAnalyzer.AnalysisSampleRate);
            ChiptuneScore score = PolyphonicAudioAnalyzer.Analyze(silence);

            Assert.Empty(score.Pulse1);
            Assert.Empty(score.Pulse2);
            Assert.Empty(score.TriangleBass);
            Assert.Empty(score.Drums);
        }
    }
}
