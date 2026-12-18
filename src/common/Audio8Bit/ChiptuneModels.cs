using System;
using System.Collections.Generic;

namespace OmniBonk.Common.Audio8Bit
{
    public enum ChiptunePreset
    {
        NesClassic = 0,
        GameBoyWarm = 1,
        Hybrid8Bit = 2
    }

    public enum ChiptuneDrumKind
    {
        Kick = 0,
        Snare = 1,
        HiHat = 2
    }

    public sealed class AudioBuffer
    {
        public AudioBuffer(float[] monoSamples, int sampleRate)
        {
            MonoSamples = monoSamples ?? throw new ArgumentNullException(nameof(monoSamples));
            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be positive.");
            }

            SampleRate = sampleRate;
        }

        public float[] MonoSamples { get; }

        public int SampleRate { get; }

        public double DurationSeconds => SampleRate > 0 ? (double)MonoSamples.Length / SampleRate : 0.0;

        public AudioBuffer Resample(int targetSampleRate)
        {
            if (targetSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(targetSampleRate), "Target sample rate must be positive.");
            }

            if (targetSampleRate == SampleRate || MonoSamples.Length == 0)
            {
                var copy = new float[MonoSamples.Length];
                Array.Copy(MonoSamples, copy, MonoSamples.Length);
                return new AudioBuffer(copy, targetSampleRate);
            }

            double ratio = (double)SampleRate / targetSampleRate;
            int outLength = Math.Max(1, (int)Math.Round(MonoSamples.Length / ratio));
            var output = new float[outLength];

            if (ratio > 1.0)
            {
                // Downsampling: average over the source window to reduce aliasing before resampling.
                for (int i = 0; i < outLength; i++)
                {
                    double start = i * ratio;
                    double end = (i + 1) * ratio;
                    int idxStart = (int)Math.Floor(start);
                    int idxEnd = Math.Min(MonoSamples.Length, (int)Math.Ceiling(end));
                    if (idxStart >= MonoSamples.Length)
                    {
                        output[i] = MonoSamples[MonoSamples.Length - 1];
                        continue;
                    }

                    double sum = 0.0;
                    double weightSum = 0.0;
                    for (int j = idxStart; j < idxEnd; j++)
                    {
                        double wStart = Math.Max(start, j);
                        double wEnd = Math.Min(end, j + 1);
                        double w = wEnd - wStart;
                        if (w > 0.0)
                        {
                            sum += MonoSamples[j] * w;
                            weightSum += w;
                        }
                    }

                    output[i] = weightSum > 0.0 ? (float)(sum / weightSum) : 0f;
                }
            }
            else
            {
                // Upsampling: linear interpolation.
                for (int i = 0; i < outLength; i++)
                {
                    double srcPos = i * ratio;
                    int idx0 = (int)Math.Floor(srcPos);
                    if (idx0 >= MonoSamples.Length - 1)
                    {
                        output[i] = MonoSamples[MonoSamples.Length - 1];
                        continue;
                    }

                    float frac = (float)(srcPos - idx0);
                    float s0 = MonoSamples[idx0];
                    float s1 = MonoSamples[idx0 + 1];
                    output[i] = s0 + (s1 - s0) * frac;
                }
            }

            return new AudioBuffer(output, targetSampleRate);
        }
    }

    public readonly struct ChiptuneNoteEvent
    {
        public ChiptuneNoteEvent(double startSec, double durationSec, int midiNote, float velocity)
        {
            StartSec = startSec;
            DurationSec = durationSec;
            MidiNote = midiNote;
            Velocity = velocity;
        }

        public double StartSec { get; }

        public double DurationSec { get; }

        public int MidiNote { get; }

        public float Velocity { get; }

        public double EndSec => StartSec + DurationSec;
    }

    public readonly struct ChiptuneDrumEvent
    {
        public ChiptuneDrumEvent(double timeSec, ChiptuneDrumKind kind, float velocity)
        {
            TimeSec = timeSec;
            Kind = kind;
            Velocity = velocity;
        }

        public double TimeSec { get; }

        public ChiptuneDrumKind Kind { get; }

        public float Velocity { get; }
    }

    public sealed class ChiptuneScore
    {
        public ChiptuneScore()
        {
            Pulse1 = new List<ChiptuneNoteEvent>();
            Pulse2 = new List<ChiptuneNoteEvent>();
            TriangleBass = new List<ChiptuneNoteEvent>();
            Drums = new List<ChiptuneDrumEvent>();
        }

        public List<ChiptuneNoteEvent> Pulse1 { get; }

        public List<ChiptuneNoteEvent> Pulse2 { get; }

        public List<ChiptuneNoteEvent> TriangleBass { get; }

        public List<ChiptuneDrumEvent> Drums { get; }

        public double DurationSeconds { get; set; }
    }

    public sealed class CustomMusicManifest
    {
        public int SchemaVersion { get; set; } = 1;

        public bool CustomMusicOnly { get; set; }

        public ChiptunePreset DefaultPreset { get; set; } = ChiptunePreset.NesClassic;

        public List<CustomTrackEntry> Tracks { get; set; } = new List<CustomTrackEntry>();
    }

    public sealed class CustomTrackEntry
    {
        public string Id { get; set; } = string.Empty;

        public string SourceFileName { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public ChiptunePreset Preset { get; set; } = ChiptunePreset.NesClassic;

        public string SourceSha256 { get; set; } = string.Empty;

        public string CachedWavFileName { get; set; } = string.Empty;

        public double DurationSeconds { get; set; }

        public bool Enabled { get; set; } = true;
    }

    public static class ChiptunePresetExtensions
    {
        public static string ToCacheToken(this ChiptunePreset preset)
        {
            return preset switch
            {
                ChiptunePreset.NesClassic => "nesclassic",
                ChiptunePreset.GameBoyWarm => "gameboywarm",
                ChiptunePreset.Hybrid8Bit => "hybrid8bit",
                _ => "nesclassic"
            };
        }

        public static string ToDisplayName(this ChiptunePreset preset)
        {
            return preset switch
            {
                ChiptunePreset.NesClassic => "NES Classic",
                ChiptunePreset.GameBoyWarm => "GameBoy Warm",
                ChiptunePreset.Hybrid8Bit => "8-Bit Hybrid",
                _ => "NES Classic"
            };
        }
    }
}
