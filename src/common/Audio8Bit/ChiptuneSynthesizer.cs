using System;
using System.Collections.Generic;

namespace OmniBonk.Common.Audio8Bit
{
    public static class ChiptuneSynthesizer
    {
        public const int OutputSampleRate = 44100;
        public const float MaxAllowedPeak = 0.95f;
        private const float TargetRmsDb = -14.0f;
        private const float SoftLimiterKnee = 0.82f;
        private const double LoopFadeInSeconds = 0.020;
        private const double LoopFadeOutSeconds = 0.080;

        // Authentic 32-step 4-bit NES Ricoh 2A03 triangle waveform table.
        private static readonly float[] NesTriangleTable = BuildNesTriangleTable();

        public static float[] SynthesizeStereo(
            ChiptuneScore score,
            ChiptunePreset preset,
            AudioBuffer? originalSource = null,
            int sampleRate = OutputSampleRate)
        {
            if (score == null)
            {
                throw new ArgumentNullException(nameof(score));
            }

            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be positive.");
            }

            double duration = score.DurationSeconds;
            if (originalSource != null && originalSource.DurationSeconds > duration)
            {
                duration = originalSource.DurationSeconds;
            }

            int totalFrames = Math.Max(1, (int)Math.Ceiling(duration * sampleRate));
            var stereo = new float[totalFrames * 2];

            // Configure preset oscillator parameters.
            float pulse1Duty;
            float pulse2Duty;
            bool enableArpeggio = preset == ChiptunePreset.GameBoyWarm;
            bool enableWarmLowPass = preset == ChiptunePreset.GameBoyWarm;
            bool enableHybridBlend = preset == ChiptunePreset.Hybrid8Bit && originalSource != null && originalSource.MonoSamples.Length > 0;

            switch (preset)
            {
                case ChiptunePreset.GameBoyWarm:
                    pulse1Duty = 0.50f;
                    pulse2Duty = 0.25f;
                    break;
                case ChiptunePreset.Hybrid8Bit:
                    pulse1Duty = 0.25f;
                    pulse2Duty = 0.125f;
                    break;
                default:
                    pulse1Duty = 0.25f;
                    pulse2Duty = 0.125f;
                    break;
            }

            // Render channels into stereo buffer.
            if (enableArpeggio)
            {
                RenderPulseWithGameBoyArpeggio(stereo, totalFrames, sampleRate, score.Pulse1, score.Pulse2, pulse1Duty, pulse2Duty);
            }
            else
            {
                RenderPulseChannel(stereo, totalFrames, sampleRate, score.Pulse1, pulse1Duty, pan: -0.18f, gain: 0.30f);
                RenderPulseChannel(stereo, totalFrames, sampleRate, score.Pulse2, pulse2Duty, pan: 0.18f, gain: 0.23f);
            }

            RenderTriangleBassChannel(stereo, totalFrames, sampleRate, score.TriangleBass, gain: 0.42f);
            RenderDrumsChannel(stereo, totalFrames, sampleRate, score.Drums, gain: 0.52f);

            if (enableWarmLowPass)
            {
                ApplyOnePoleLowPassStereo(stereo, sampleRate, cutoffHz: 6500f);
            }

            if (enableHybridBlend && originalSource != null)
            {
                float[] retroLayer = BuildHybridRetroLayer(originalSource, totalFrames, sampleRate);
                const float synthWeight = 0.68f;
                const float retroWeight = 0.32f;
                for (int i = 0; i < totalFrames; i++)
                {
                    float r = retroLayer[i];
                    stereo[i * 2] = (stereo[i * 2] * synthWeight) + (r * retroWeight);
                    stereo[i * 2 + 1] = (stereo[i * 2 + 1] * synthWeight) + (r * retroWeight);
                }
            }

            NormalizeAndLimit(stereo);
            ApplyLoopFades(stereo, totalFrames, sampleRate);
            return stereo;
        }

        private static void RenderPulseChannel(
            float[] stereo,
            int totalFrames,
            int sampleRate,
            List<ChiptuneNoteEvent> notes,
            float duty,
            float pan,
            float gain)
        {
            float leftGain = gain * MathF.Sqrt(0.5f * (1f - pan));
            float rightGain = gain * MathF.Sqrt(0.5f * (1f + pan));

            foreach (var note in notes)
            {
                if (note.DurationSec <= 0.0)
                {
                    continue;
                }

                int startFrame = Math.Clamp((int)Math.Round(note.StartSec * sampleRate), 0, totalFrames);
                int endFrame = Math.Clamp((int)Math.Round(note.EndSec * sampleRate), startFrame, totalFrames);
                int len = endFrame - startFrame;
                if (len <= 0)
                {
                    continue;
                }

                float baseFreq = MidiToFrequency(note.MidiNote);
                float attackFrames = Math.Max(1f, 0.003f * sampleRate);
                float releaseFrames = Math.Max(1f, 0.015f * sampleRate);
                bool vibrato = note.DurationSec > 0.35;
                float phase = 0f;

                for (int i = 0; i < len; i++)
                {
                    float freq = baseFreq;
                    if (vibrato)
                    {
                        double t = (double)i / sampleRate;
                        float vibEnv = (float)Math.Clamp((t - 0.08) / 0.12, 0.0, 1.0);
                        float semitoneShift = MathF.Sin((float)(2.0 * Math.PI * 5.5 * t)) * 0.16f * vibEnv;
                        freq = baseFreq * MathF.Pow(2f, semitoneShift / 12f);
                    }

                    float env = 1f;
                    if (i < attackFrames)
                    {
                        env = i / attackFrames;
                    }
                    else if (len - i < releaseFrames)
                    {
                        env = (len - i) / releaseFrames;
                    }

                    float sample = (phase < duty ? 1f : -1f) * env * note.Velocity;
                    phase += freq / sampleRate;
                    if (phase >= 1f)
                    {
                        phase -= MathF.Floor(phase);
                    }

                    int idx = (startFrame + i) * 2;
                    stereo[idx] += sample * leftGain;
                    stereo[idx + 1] += sample * rightGain;
                }
            }
        }

        private static void RenderPulseWithGameBoyArpeggio(
            float[] stereo,
            int totalFrames,
            int sampleRate,
            List<ChiptuneNoteEvent> pulse1,
            List<ChiptuneNoteEvent> pulse2,
            float pulse1Duty,
            float pulse2Duty)
        {
            // First render pulse2 softly on the right for warmth.
            RenderPulseChannel(stereo, totalFrames, sampleRate, pulse2, pulse2Duty, pan: 0.22f, gain: 0.15f);

            // Render pulse1 with classic 15 Hz GameBoy arpeggio between active Pulse1 & Pulse2 notes.
            float leftGain = 0.30f * MathF.Sqrt(0.5f * (1f + 0.16f));
            float rightGain = 0.30f * MathF.Sqrt(0.5f * (1f - 0.16f));
            double arpPeriod = 1.0 / 15.0;

            int p2Cursor = 0;
            foreach (var note in pulse1)
            {
                if (note.DurationSec <= 0.0)
                {
                    continue;
                }

                int startFrame = Math.Clamp((int)Math.Round(note.StartSec * sampleRate), 0, totalFrames);
                int endFrame = Math.Clamp((int)Math.Round(note.EndSec * sampleRate), startFrame, totalFrames);
                int len = endFrame - startFrame;
                if (len <= 0)
                {
                    continue;
                }

                float attackFrames = Math.Max(1f, 0.004f * sampleRate);
                float releaseFrames = Math.Max(1f, 0.020f * sampleRate);
                bool vibrato = note.DurationSec > 0.35;
                float phase = 0f;

                for (int i = 0; i < len; i++)
                {
                    double tSec = (double)(startFrame + i) / sampleRate;
                    while (p2Cursor < pulse2.Count && pulse2[p2Cursor].EndSec <= tSec)
                    {
                        p2Cursor++;
                    }

                    int activeMidi = note.MidiNote;
                    if (p2Cursor < pulse2.Count)
                    {
                        var h = pulse2[p2Cursor];
                        if (h.StartSec <= tSec && h.EndSec > tSec && h.MidiNote != note.MidiNote)
                        {
                            int step = (int)(tSec / arpPeriod) & 1;
                            if (step == 1)
                            {
                                activeMidi = h.MidiNote;
                            }
                        }
                    }

                    float freq = MidiToFrequency(activeMidi);
                    if (vibrato)
                    {
                        double localT = (double)i / sampleRate;
                        float vibEnv = (float)Math.Clamp((localT - 0.10) / 0.14, 0.0, 1.0);
                        freq *= MathF.Pow(2f, (MathF.Sin((float)(2.0 * Math.PI * 5.2 * localT)) * 0.12f * vibEnv) / 12f);
                    }

                    float env = 1f;
                    if (i < attackFrames) env = i / attackFrames;
                    else if (len - i < releaseFrames) env = (len - i) / releaseFrames;

                    float sample = (phase < pulse1Duty ? 1f : -1f) * env * note.Velocity;
                    phase += freq / sampleRate;
                    if (phase >= 1f) phase -= MathF.Floor(phase);

                    int idx = (startFrame + i) * 2;
                    stereo[idx] += sample * leftGain;
                    stereo[idx + 1] += sample * rightGain;
                }
            }
        }

        private static void RenderTriangleBassChannel(
            float[] stereo,
            int totalFrames,
            int sampleRate,
            List<ChiptuneNoteEvent> notes,
            float gain)
        {
            float sideGain = gain * MathF.Sqrt(0.5f);
            foreach (var note in notes)
            {
                if (note.DurationSec <= 0.0)
                {
                    continue;
                }

                int startFrame = Math.Clamp((int)Math.Round(note.StartSec * sampleRate), 0, totalFrames);
                int endFrame = Math.Clamp((int)Math.Round(note.EndSec * sampleRate), startFrame, totalFrames);
                int len = endFrame - startFrame;
                if (len <= 0)
                {
                    continue;
                }

                float freq = MidiToFrequency(note.MidiNote);
                float antiClick = Math.Max(1f, 0.002f * sampleRate);
                float phase = 0f;

                for (int i = 0; i < len; i++)
                {
                    int step = ((int)(phase * 32f)) & 31;
                    float env = 1f;
                    if (i < antiClick) env = i / antiClick;
                    else if (len - i < antiClick) env = (len - i) / antiClick;

                    float sample = NesTriangleTable[step] * env * note.Velocity * sideGain;
                    phase += freq / sampleRate;
                    if (phase >= 1f) phase -= MathF.Floor(phase);

                    int idx = (startFrame + i) * 2;
                    stereo[idx] += sample;
                    stereo[idx + 1] += sample;
                }
            }
        }

        private static void RenderDrumsChannel(
            float[] stereo,
            int totalFrames,
            int sampleRate,
            List<ChiptuneDrumEvent> drums,
            float gain)
        {
            float sideGain = gain * MathF.Sqrt(0.5f);
            ushort lfsr = 0x7FFF; // Deterministic 15-bit NES LFSR seed.

            foreach (var drum in drums)
            {
                int startFrame = (int)Math.Round(drum.TimeSec * sampleRate);
                if (startFrame < 0 || startFrame >= totalFrames)
                {
                    continue;
                }

                switch (drum.Kind)
                {
                    case ChiptuneDrumKind.Kick:
                    {
                        int kickLen = Math.Min(totalFrames - startFrame, (int)(0.110 * sampleRate));
                        float phase = 0f;
                        for (int i = 0; i < kickLen; i++)
                        {
                            double t = (double)i / sampleRate;
                            float sweep = MathF.Exp((float)(-t / 0.024));
                            float freq = 44f + ((155f - 44f) * sweep);
                            float amp = MathF.Exp((float)(-t / 0.055));
                            float click = i < 24 ? (1f - i / 24f) * 0.25f : 0f;
                            float sample = (MathF.Sin(2f * MathF.PI * phase) + click) * amp * drum.Velocity * sideGain * 1.15f;
                            phase += freq / sampleRate;

                            int idx = (startFrame + i) * 2;
                            stereo[idx] += sample;
                            stereo[idx + 1] += sample;
                        }
                        break;
                    }
                    case ChiptuneDrumKind.Snare:
                    {
                        int snareLen = Math.Min(totalFrames - startFrame, (int)(0.115 * sampleRate));
                        float bodyPhase = 0f;
                        int hold = Math.Max(1, sampleRate / 11025);
                        float heldNoise = 0f;
                        for (int i = 0; i < snareLen; i++)
                        {
                            double t = (double)i / sampleRate;
                            if (i % hold == 0)
                            {
                                heldNoise = StepLfsrNoise(ref lfsr);
                            }

                            float noiseAmp = MathF.Exp((float)(-t / 0.055));
                            float bodyAmp = MathF.Exp((float)(-t / 0.028));
                            float bodyFreq = 110f + (70f * bodyAmp);
                            float body = MathF.Sin(2f * MathF.PI * bodyPhase) * bodyAmp * 0.42f;
                            bodyPhase += bodyFreq / sampleRate;

                            float sample = ((heldNoise * noiseAmp * 0.65f) + body) * drum.Velocity * sideGain;
                            int idx = (startFrame + i) * 2;
                            stereo[idx] += sample;
                            stereo[idx + 1] += sample;
                        }
                        break;
                    }
                    case ChiptuneDrumKind.HiHat:
                    {
                        int hatLen = Math.Min(totalFrames - startFrame, (int)(0.042 * sampleRate));
                        int hold = Math.Max(1, sampleRate / 22050);
                        float heldNoise = 0f;
                        for (int i = 0; i < hatLen; i++)
                        {
                            double t = (double)i / sampleRate;
                            if (i % hold == 0)
                            {
                                heldNoise = StepLfsrNoise(ref lfsr);
                            }

                            float amp = MathF.Exp((float)(-t / 0.015));
                            float sample = heldNoise * amp * drum.Velocity * sideGain * 0.42f;
                            int idx = (startFrame + i) * 2;
                            stereo[idx] += sample;
                            stereo[idx + 1] += sample;
                        }
                        break;
                    }
                }
            }
        }

        private static float[] BuildHybridRetroLayer(AudioBuffer source, int totalFrames, int sampleRate)
        {
            AudioBuffer resampled = source.SampleRate == sampleRate
                ? source
                : source.Resample(sampleRate);

            var layer = new float[totalFrames];
            int copyCount = Math.Min(totalFrames, resampled.MonoSamples.Length);
            Array.Copy(resampled.MonoSamples, layer, copyCount);

            // Band-pass 250-5500 Hz (1-pole HPF + 1-pole LPF).
            float hpRc = 1f / (2f * MathF.PI * 250f);
            float dt = 1f / sampleRate;
            float hpAlpha = hpRc / (hpRc + dt);

            float lpRc = 1f / (2f * MathF.PI * 5500f);
            float lpAlpha = dt / (lpRc + dt);

            float prevIn = 0f;
            float hpState = 0f;
            float lpState = 0f;
            for (int i = 0; i < totalFrames; i++)
            {
                float x = float.IsFinite(layer[i]) ? layer[i] : 0f;
                hpState = hpAlpha * (hpState + x - prevIn);
                prevIn = x;
                lpState += lpAlpha * (hpState - lpState);
                layer[i] = lpState;
            }

            // Sample-and-hold to 11025 Hz + 6-bit quantization.
            int holdFactor = Math.Max(1, (int)Math.Round(sampleRate / 11025.0));
            float held = 0f;
            const float quantScale = 31f; // 6-bit signed quantization (-31..31 -> ~64 levels).
            for (int i = 0; i < totalFrames; i++)
            {
                if (i % holdFactor == 0)
                {
                    float clamped = Math.Clamp(layer[i], -1f, 1f);
                    held = MathF.Round(clamped * quantScale) / quantScale;
                }

                layer[i] = held;
            }

            return layer;
        }

        private static void ApplyOnePoleLowPassStereo(float[] stereo, int sampleRate, float cutoffHz)
        {
            float dt = 1f / sampleRate;
            float rc = 1f / (2f * MathF.PI * cutoffHz);
            float alpha = dt / (rc + dt);

            float leftState = 0f;
            float rightState = 0f;
            int frames = stereo.Length / 2;
            for (int i = 0; i < frames; i++)
            {
                leftState += alpha * (stereo[i * 2] - leftState);
                rightState += alpha * (stereo[i * 2 + 1] - rightState);
                stereo[i * 2] = leftState;
                stereo[i * 2 + 1] = rightState;
            }
        }

        private static void NormalizeAndLimit(float[] stereo)
        {
            double sumSq = 0.0;
            for (int i = 0; i < stereo.Length; i++)
            {
                float s = stereo[i];
                if (!float.IsFinite(s))
                {
                    stereo[i] = 0f;
                    continue;
                }

                sumSq += s * s;
            }

            double rms = Math.Sqrt(sumSq / Math.Max(1, stereo.Length));
            if (rms <= 1e-6)
            {
                return;
            }

            float targetRms = MathF.Pow(10f, TargetRmsDb / 20f); // ~0.1995 (-14 dBFS)
            float gain = (float)Math.Min(12.0, targetRms / rms);

            for (int i = 0; i < stereo.Length; i++)
            {
                float scaled = stereo[i] * gain;
                float abs = MathF.Abs(scaled);
                if (abs > SoftLimiterKnee)
                {
                    float sign = scaled < 0f ? -1f : 1f;
                    float excess = (abs - SoftLimiterKnee) / (MaxAllowedPeak - SoftLimiterKnee);
                    float limited = SoftLimiterKnee + (MaxAllowedPeak - SoftLimiterKnee) * MathF.Tanh(excess);
                    scaled = sign * Math.Min(limited, MaxAllowedPeak);
                }

                stereo[i] = Math.Clamp(scaled, -MaxAllowedPeak, MaxAllowedPeak);
            }
        }

        private static void ApplyLoopFades(float[] stereo, int totalFrames, int sampleRate)
        {
            if (totalFrames <= 1)
            {
                return;
            }

            int maxFade = totalFrames / 2;
            int fadeIn = Math.Min(maxFade, Math.Max(1, (int)Math.Round(LoopFadeInSeconds * sampleRate)));
            int fadeOut = Math.Min(maxFade, Math.Max(1, (int)Math.Round(LoopFadeOutSeconds * sampleRate)));

            for (int i = 0; i < fadeIn; i++)
            {
                float g = (float)i / fadeIn;
                stereo[i * 2] *= g;
                stereo[i * 2 + 1] *= g;
            }

            for (int i = 0; i < fadeOut; i++)
            {
                int frame = totalFrames - 1 - i;
                float g = (float)i / fadeOut;
                stereo[frame * 2] *= g;
                stereo[frame * 2 + 1] *= g;
            }
        }

        private static float StepLfsrNoise(ref ushort lfsr)
        {
            int bit = ((lfsr & 1) ^ ((lfsr >> 1) & 1)) & 1;
            lfsr = (ushort)((lfsr >> 1) | (bit << 14));
            if (lfsr == 0)
            {
                lfsr = 0x7FFF;
            }

            return (lfsr & 1) == 0 ? -1f : 1f;
        }

        private static float[] BuildNesTriangleTable()
        {
            var table = new float[32];
            for (int i = 0; i < 16; i++)
            {
                int level = 15 - i;
                table[i] = (level / 7.5f) - 1f;
            }

            for (int i = 0; i < 16; i++)
            {
                int level = i;
                table[16 + i] = (level / 7.5f) - 1f;
            }

            return table;
        }

        private static float MidiToFrequency(int midi)
        {
            return 440f * MathF.Pow(2f, (midi - 69) / 12f);
        }
    }
}
