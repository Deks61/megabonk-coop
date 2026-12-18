using System;
using System.Buffers.Binary;
using System.IO;

namespace OmniBonk.Common.Audio8Bit
{
    public static class WavAudioCodec
    {
        public const int CanonicalSampleRate = 44100;
        public const int CanonicalChannels = 2;
        public const float MaxAllowedPeak = 0.95f;

        private const float TargetRmsDb = -14.0f;
        private const float SoftLimiterKnee = 0.82f;
        private const double LoopFadeInSeconds = 0.020;
        private const double LoopFadeOutSeconds = 0.080;

        private const ushort FormatPcm = 1;
        private const ushort FormatIeeeFloat = 3;
        private const ushort FormatExtensible = 0xFFFE;

        private static readonly Guid SubTypePcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
        private static readonly Guid SubTypeIeeeFloat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        public static float[] ReadStereoResampled(string wavPath, int targetSampleRate = CanonicalSampleRate)
        {
            if (string.IsNullOrWhiteSpace(wavPath))
            {
                throw new ArgumentException("WAV path cannot be null or whitespace.", nameof(wavPath));
            }

            using var fs = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadStereoResampled(fs, targetSampleRate);
        }

        public static float[] ReadStereoResampled(Stream stream, int targetSampleRate = CanonicalSampleRate)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            if (targetSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(targetSampleRate), "Target sample rate must be positive.");
            }

            float[] raw = ReadInterleavedFloat(stream, out int sampleRate, out int channels);
            float[] stereo = ConvertToInterleavedStereo(raw, channels);
            return sampleRate == targetSampleRate
                ? stereo
                : ResampleStereo(stereo, sampleRate, targetSampleRate);
        }

        public static float[] ReadStereoFloatSamples(string wavPath, out int sampleRate, out int channels)
        {
            if (string.IsNullOrWhiteSpace(wavPath))
            {
                throw new ArgumentException("WAV path cannot be null or whitespace.", nameof(wavPath));
            }

            using var fs = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadInterleavedFloat(fs, out sampleRate, out channels);
        }

        public static float[] ReadInterleavedFloat(Stream stream, out int sampleRate, out int channels)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            using var reader = new BinaryReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
            Span<byte> header = stackalloc byte[12];
            if (reader.Read(header) < 12)
            {
                throw new InvalidDataException("WAV stream is too short to contain a RIFF header.");
            }

            if (header[0] != (byte)'R' || header[1] != (byte)'I' || header[2] != (byte)'F' || header[3] != (byte)'F')
            {
                throw new InvalidDataException("Missing RIFF signature in WAV stream.");
            }

            if (header[8] != (byte)'W' || header[9] != (byte)'A' || header[10] != (byte)'V' || header[11] != (byte)'E')
            {
                throw new InvalidDataException("Missing WAVE signature in WAV stream.");
            }

            bool hasFmt = false;
            ushort audioFormat = 0;
            ushort numChannels = 0;
            int fmtSampleRate = 0;
            ushort bitsPerSample = 0;
            byte[]? dataBytes = null;

            Span<byte> chunkHeader = stackalloc byte[8];
            while (reader.Read(chunkHeader) == 8)
            {
                uint chunkId = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.Slice(0, 4));
                uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.Slice(4, 4));

                if (chunkId == 0x20746D66u) // "fmt "
                {
                    if (chunkSize < 16)
                    {
                        throw new InvalidDataException($"WAV fmt chunk is too small: {chunkSize} bytes.");
                    }

                    byte[] fmt = ReadExactBytes(stream, (int)chunkSize);
                    audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(0, 2));
                    numChannels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(2, 2));
                    fmtSampleRate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(4, 4));
                    bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(14, 2));

                    if (audioFormat == FormatExtensible)
                    {
                        if (chunkSize < 40)
                        {
                            throw new InvalidDataException("WAVE_FORMAT_EXTENSIBLE fmt chunk is truncated.");
                        }

                        var subFormat = new Guid(fmt.AsSpan(24, 16));
                        if (subFormat == SubTypePcm)
                        {
                            audioFormat = FormatPcm;
                        }
                        else if (subFormat == SubTypeIeeeFloat)
                        {
                            audioFormat = FormatIeeeFloat;
                        }
                        else
                        {
                            throw new NotSupportedException($"Unsupported WAVE_FORMAT_EXTENSIBLE subformat: {subFormat}.");
                        }
                    }

                    hasFmt = true;
                }
                else if (chunkId == 0x61746164u) // "data"
                {
                    if (chunkSize > int.MaxValue)
                    {
                        throw new InvalidDataException("WAV data chunk exceeds maximum supported size.");
                    }

                    dataBytes = ReadExactBytes(stream, (int)chunkSize);
                }
                else
                {
                    SkipBytes(stream, chunkSize);
                }

                // RIFF chunks are word-aligned to even byte boundaries.
                if ((chunkSize & 1u) != 0)
                {
                    SkipBytes(stream, 1);
                }

                if (hasFmt && dataBytes != null)
                {
                    break;
                }
            }

            if (!hasFmt)
            {
                throw new InvalidDataException("WAV file is missing a 'fmt ' chunk.");
            }

            if (dataBytes == null)
            {
                throw new InvalidDataException("WAV file is missing a 'data' chunk.");
            }

            if (numChannels == 0)
            {
                throw new InvalidDataException("WAV file has zero channels.");
            }

            if (fmtSampleRate <= 0)
            {
                throw new InvalidDataException($"WAV file has invalid sample rate: {fmtSampleRate}.");
            }

            sampleRate = fmtSampleRate;
            channels = numChannels;

            return DecodeSamplesToFloat(dataBytes, audioFormat, bitsPerSample);
        }

        public static float[] ConvertToInterleavedStereo(ReadOnlySpan<float> rawSamples, int channels)
        {
            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), "Channel count must be positive.");
            }

            int frames = rawSamples.Length / channels;
            if (frames <= 0)
            {
                return Array.Empty<float>();
            }

            var stereo = new float[frames * CanonicalChannels];
            if (channels == 1)
            {
                for (int i = 0; i < frames; i++)
                {
                    float s = SanitizeSample(rawSamples[i]);
                    int outIdx = i * 2;
                    stereo[outIdx] = s;
                    stereo[outIdx + 1] = s;
                }
            }
            else if (channels == 2)
            {
                for (int i = 0; i < frames; i++)
                {
                    int idx = i * 2;
                    stereo[idx] = SanitizeSample(rawSamples[idx]);
                    stereo[idx + 1] = SanitizeSample(rawSamples[idx + 1]);
                }
            }
            else if (channels == 4)
            {
                for (int i = 0; i < frames; i++)
                {
                    int b = i * 4;
                    float l = 0.5f * (SanitizeSample(rawSamples[b]) + SanitizeSample(rawSamples[b + 2]));
                    float r = 0.5f * (SanitizeSample(rawSamples[b + 1]) + SanitizeSample(rawSamples[b + 3]));
                    int outIdx = i * 2;
                    stereo[outIdx] = l;
                    stereo[outIdx + 1] = r;
                }
            }
            else
            {
                const float centerWeight = 0.70710677f;
                const float lfeWeight = 0.35355338f;
                float norm = 1.0f / (1.0f + 0.5f * centerWeight * (channels - 2));

                for (int i = 0; i < frames; i++)
                {
                    int b = i * channels;
                    float l = SanitizeSample(rawSamples[b]);
                    float r = SanitizeSample(rawSamples[b + 1]);

                    float c = SanitizeSample(rawSamples[b + 2]) * centerWeight;
                    l += c;
                    r += c;

                    if (channels >= 4)
                    {
                        float lfe = SanitizeSample(rawSamples[b + 3]) * lfeWeight;
                        l += lfe;
                        r += lfe;
                    }

                    for (int ch = 4; ch < channels; ch++)
                    {
                        float extra = SanitizeSample(rawSamples[b + ch]) * centerWeight;
                        if ((ch & 1) == 0)
                        {
                            l += extra;
                        }
                        else
                        {
                            r += extra;
                        }
                    }

                    int outIdx = i * 2;
                    stereo[outIdx] = l * norm;
                    stereo[outIdx + 1] = r * norm;
                }
            }

            return stereo;
        }

        public static float[] ResampleStereo(
            ReadOnlySpan<float> interleavedStereo,
            int sourceSampleRate,
            int targetSampleRate = CanonicalSampleRate)
        {
            if (sourceSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceSampleRate), "Source sample rate must be positive.");
            }

            if (targetSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(targetSampleRate), "Target sample rate must be positive.");
            }

            int sourceFrames = interleavedStereo.Length / CanonicalChannels;
            if (sourceFrames == 0)
            {
                return Array.Empty<float>();
            }

            if (sourceSampleRate == targetSampleRate)
            {
                var copy = new float[sourceFrames * CanonicalChannels];
                interleavedStereo.Slice(0, copy.Length).CopyTo(copy);
                return copy;
            }

            double ratio = (double)sourceSampleRate / targetSampleRate;
            int outFrames = Math.Max(1, (int)Math.Round(sourceFrames / ratio));
            var output = new float[outFrames * CanonicalChannels];

            if (ratio > 1.0)
            {
                // Downsampling: window-averaged anti-aliased resampling per channel.
                for (int i = 0; i < outFrames; i++)
                {
                    double start = i * ratio;
                    double end = (i + 1) * ratio;
                    int idxStart = (int)Math.Floor(start);
                    int idxEnd = Math.Min(sourceFrames, (int)Math.Ceiling(end));
                    if (idxStart >= sourceFrames)
                    {
                        int lastIdx = (sourceFrames - 1) * 2;
                        output[i * 2] = interleavedStereo[lastIdx];
                        output[i * 2 + 1] = interleavedStereo[lastIdx + 1];
                        continue;
                    }

                    double sumL = 0.0;
                    double sumR = 0.0;
                    double weightSum = 0.0;
                    for (int j = idxStart; j < idxEnd; j++)
                    {
                        double wStart = Math.Max(start, j);
                        double wEnd = Math.Min(end, j + 1);
                        double w = wEnd - wStart;
                        if (w > 0.0)
                        {
                            int sIdx = j * 2;
                            sumL += interleavedStereo[sIdx] * w;
                            sumR += interleavedStereo[sIdx + 1] * w;
                            weightSum += w;
                        }
                    }

                    if (weightSum > 0.0)
                    {
                        output[i * 2] = (float)(sumL / weightSum);
                        output[i * 2 + 1] = (float)(sumR / weightSum);
                    }
                }
            }
            else
            {
                // Upsampling: linear interpolation per channel.
                for (int i = 0; i < outFrames; i++)
                {
                    double srcPos = i * ratio;
                    int idx0 = (int)Math.Floor(srcPos);
                    if (idx0 >= sourceFrames - 1)
                    {
                        int lastIdx = (sourceFrames - 1) * 2;
                        output[i * 2] = interleavedStereo[lastIdx];
                        output[i * 2 + 1] = interleavedStereo[lastIdx + 1];
                        continue;
                    }

                    float frac = (float)(srcPos - idx0);
                    int base0 = idx0 * 2;
                    int base1 = base0 + 2;
                    float l0 = interleavedStereo[base0];
                    float r0 = interleavedStereo[base0 + 1];
                    output[i * 2] = l0 + (interleavedStereo[base1] - l0) * frac;
                    output[i * 2 + 1] = r0 + (interleavedStereo[base1 + 1] - r0) * frac;
                }
            }

            return output;
        }

        public static void NormalizeAndLoopFade(float[] interleavedStereo, int sampleRate = CanonicalSampleRate)
        {
            if (interleavedStereo == null)
            {
                throw new ArgumentNullException(nameof(interleavedStereo));
            }

            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be positive.");
            }

            int usableSamples = interleavedStereo.Length & ~1;
            if (usableSamples == 0)
            {
                return;
            }

            double sumSq = 0.0;
            for (int i = 0; i < usableSamples; i++)
            {
                float s = interleavedStereo[i];
                if (!float.IsFinite(s))
                {
                    interleavedStereo[i] = 0f;
                    continue;
                }

                sumSq += (double)s * s;
            }

            double rms = Math.Sqrt(sumSq / usableSamples);
            if (rms > 1e-6)
            {
                float targetRms = MathF.Pow(10f, TargetRmsDb / 20f); // ~0.1995 (-14 dBFS)
                float gain = (float)Math.Min(12.0, targetRms / rms);

                for (int i = 0; i < usableSamples; i++)
                {
                    float scaled = interleavedStereo[i] * gain;
                    float abs = MathF.Abs(scaled);
                    if (abs > SoftLimiterKnee)
                    {
                        float sign = scaled < 0f ? -1f : 1f;
                        float excess = (abs - SoftLimiterKnee) / (MaxAllowedPeak - SoftLimiterKnee);
                        float limited = SoftLimiterKnee + (MaxAllowedPeak - SoftLimiterKnee) * MathF.Tanh(excess);
                        scaled = sign * Math.Min(limited, MaxAllowedPeak);
                    }

                    interleavedStereo[i] = Math.Clamp(scaled, -MaxAllowedPeak, MaxAllowedPeak);
                }
            }

            int totalFrames = usableSamples / CanonicalChannels;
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
                interleavedStereo[i * 2] *= g;
                interleavedStereo[i * 2 + 1] *= g;
            }

            for (int i = 0; i < fadeOut; i++)
            {
                int frame = totalFrames - 1 - i;
                float g = (float)i / fadeOut;
                interleavedStereo[frame * 2] *= g;
                interleavedStereo[frame * 2 + 1] *= g;
            }
        }

        public static void WriteStereoPcm16(
            string wavPath,
            ReadOnlySpan<float> interleavedStereo,
            int sampleRate = CanonicalSampleRate)
        {
            if (string.IsNullOrWhiteSpace(wavPath))
            {
                throw new ArgumentException("WAV output path cannot be null or whitespace.", nameof(wavPath));
            }

            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be positive.");
            }

            string fullPath = Path.GetFullPath(wavPath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            int usableSamples = interleavedStereo.Length & ~1;
            int dataByteCount = usableSamples * 2;
            int byteRate = sampleRate * CanonicalChannels * 2;
            const short blockAlign = CanonicalChannels * 2;
            const short bitsPerSample = 16;

            string tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 65536))
                using (var writer = new BinaryWriter(fs, System.Text.Encoding.ASCII, leaveOpen: false))
                {
                    writer.Write((byte)'R');
                    writer.Write((byte)'I');
                    writer.Write((byte)'F');
                    writer.Write((byte)'F');
                    writer.Write(36 + dataByteCount);
                    writer.Write((byte)'W');
                    writer.Write((byte)'A');
                    writer.Write((byte)'V');
                    writer.Write((byte)'E');

                    writer.Write((byte)'f');
                    writer.Write((byte)'m');
                    writer.Write((byte)'t');
                    writer.Write((byte)' ');
                    writer.Write(16);
                    writer.Write(FormatPcm);
                    writer.Write((short)CanonicalChannels);
                    writer.Write(sampleRate);
                    writer.Write(byteRate);
                    writer.Write(blockAlign);
                    writer.Write(bitsPerSample);

                    writer.Write((byte)'d');
                    writer.Write((byte)'a');
                    writer.Write((byte)'t');
                    writer.Write((byte)'a');
                    writer.Write(dataByteCount);

                    const int chunkSamples = 4096;
                    byte[] pcmBuffer = new byte[chunkSamples * 2];
                    int offset = 0;
                    while (offset < usableSamples)
                    {
                        int count = Math.Min(chunkSamples, usableSamples - offset);
                        for (int i = 0; i < count; i++)
                        {
                            float sample = interleavedStereo[offset + i];
                            if (!float.IsFinite(sample))
                            {
                                sample = 0f;
                            }
                            else if (sample > 1f)
                            {
                                sample = 1f;
                            }
                            else if (sample < -1f)
                            {
                                sample = -1f;
                            }

                            short pcm = (short)Math.Clamp((int)Math.Round(sample * 32767f), short.MinValue, short.MaxValue);
                            BinaryPrimitives.WriteInt16LittleEndian(pcmBuffer.AsSpan(i * 2, 2), pcm);
                        }

                        writer.Write(pcmBuffer, 0, count * 2);
                        offset += count;
                    }

                    writer.Flush();
                    fs.Flush(flushToDisk: false);
                }

                File.Move(tempPath, fullPath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Ignore cleanup errors to preserve original exception.
                }

                throw;
            }
        }

        private static float SanitizeSample(float value)
        {
            return float.IsFinite(value) ? value : 0f;
        }

        private static float[] DecodeSamplesToFloat(byte[] data, ushort audioFormat, ushort bitsPerSample)
        {
            if (audioFormat == FormatPcm)
            {
                return bitsPerSample switch
                {
                    8 => DecodePcm8(data),
                    16 => DecodePcm16(data),
                    24 => DecodePcm24(data),
                    32 => DecodePcm32(data),
                    _ => throw new NotSupportedException($"Unsupported PCM bit depth: {bitsPerSample}-bit.")
                };
            }

            if (audioFormat == FormatIeeeFloat)
            {
                if (bitsPerSample != 32)
                {
                    throw new NotSupportedException($"Unsupported IEEE Float bit depth: {bitsPerSample}-bit.");
                }

                return DecodeFloat32(data);
            }

            throw new NotSupportedException($"Unsupported WAV audio format tag: {audioFormat}.");
        }

        private static float[] DecodePcm8(byte[] data)
        {
            var result = new float[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                result[i] = (data[i] - 128) / 128f;
            }

            return result;
        }

        private static float[] DecodePcm16(byte[] data)
        {
            int count = data.Length / 2;
            var result = new float[count];
            var span = data.AsSpan();
            for (int i = 0; i < count; i++)
            {
                short value = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(i * 2, 2));
                result[i] = value / 32768f;
            }

            return result;
        }

        private static float[] DecodePcm24(byte[] data)
        {
            int count = data.Length / 3;
            var result = new float[count];
            for (int i = 0; i < count; i++)
            {
                int b0 = data[i * 3];
                int b1 = data[i * 3 + 1];
                int b2 = data[i * 3 + 2];
                int value = (b2 << 24) | (b1 << 16) | (b0 << 8);
                value >>= 8;
                result[i] = value / 8388608f;
            }

            return result;
        }

        private static float[] DecodePcm32(byte[] data)
        {
            int count = data.Length / 4;
            var result = new float[count];
            var span = data.AsSpan();
            for (int i = 0; i < count; i++)
            {
                int value = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(i * 4, 4));
                result[i] = (float)(value / 2147483648.0);
            }

            return result;
        }

        private static float[] DecodeFloat32(byte[] data)
        {
            int count = data.Length / 4;
            var result = new float[count];
            var span = data.AsSpan();
            for (int i = 0; i < count; i++)
            {
                float value = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(i * 4, 4));
                result[i] = float.IsFinite(value) ? Math.Clamp(value, -1f, 1f) : 0f;
            }

            return result;
        }

        private static byte[] ReadExactBytes(Stream stream, int count)
        {
            var buffer = new byte[count];
            int readTotal = 0;
            while (readTotal < count)
            {
                int read = stream.Read(buffer, readTotal, count - readTotal);
                if (read == 0)
                {
                    throw new EndOfStreamException($"Unexpected end of WAV stream (expected {count} bytes, got {readTotal}).");
                }

                readTotal += read;
            }

            return buffer;
        }

        private static void SkipBytes(Stream stream, long count)
        {
            if (count <= 0)
            {
                return;
            }

            if (stream.CanSeek)
            {
                long next = stream.Position + count;
                if (next <= stream.Length)
                {
                    stream.Position = next;
                    return;
                }
            }

            byte[] scratch = new byte[Math.Min(4096, count)];
            long remaining = count;
            while (remaining > 0)
            {
                int toRead = (int)Math.Min(scratch.Length, remaining);
                int read = stream.Read(scratch, 0, toRead);
                if (read == 0)
                {
                    break;
                }

                remaining -= read;
            }
        }
    }
}
