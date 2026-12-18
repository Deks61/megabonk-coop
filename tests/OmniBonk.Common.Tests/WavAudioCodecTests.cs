using System;
using System.Buffers.Binary;
using System.IO;
using OmniBonk.Common.Audio8Bit;

namespace OmniBonk.Common.Tests
{
    public class WavAudioCodecTests
    {
        [Fact]
        public void WriteStereoPcm16_And_ReadStereoFloatSamples_RoundTrips()
        {
            string tempDir = CreateTempDir();
            try
            {
                string wavPath = Path.Combine(tempDir, "roundtrip.wav");
                int frames = 4410;
                var input = new float[frames * 2];
                for (int i = 0; i < frames; i++)
                {
                    float t = i / 44100f;
                    input[i * 2] = 0.6f * MathF.Sin(2f * MathF.PI * 440f * t);
                    input[i * 2 + 1] = -0.4f * MathF.Sin(2f * MathF.PI * 880f * t);
                }

                WavAudioCodec.WriteStereoPcm16(wavPath, input, 44100);
                Assert.True(File.Exists(wavPath));

                float[] decoded = WavAudioCodec.ReadStereoFloatSamples(wavPath, out int sr, out int ch);
                Assert.Equal(44100, sr);
                Assert.Equal(2, ch);
                Assert.Equal(input.Length, decoded.Length);

                for (int i = 0; i < input.Length; i++)
                {
                    Assert.InRange(MathF.Abs(decoded[i] - input[i]), 0f, 0.001f);
                }
            }
            finally
            {
                CleanupDir(tempDir);
            }
        }

        [Fact]
        public void ReadMono_SkipsUnknownChunks_And_ResamplesStereoToMono()
        {
            const int srcRate = 44100;
            const int frames = 4410;
            var stereoSamples = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                float s = 0.5f * MathF.Sin(2f * MathF.PI * 440f * i / srcRate);
                stereoSamples[i * 2] = s;
                stereoSamples[i * 2 + 1] = s;
            }

            byte[] wav = BuildWavWithExtraChunks(srcRate, channels: 2, format: 3, bitsPerSample: 32, stereoSamples);
            using var ms = new MemoryStream(wav);
            AudioBuffer mono = WavAudioCodec.ReadMono(ms, targetSampleRate: 22050);

            Assert.Equal(22050, mono.SampleRate);
            Assert.InRange(mono.MonoSamples.Length, 2204, 2206);
            Assert.InRange(mono.DurationSeconds, 0.098, 0.102);

            float maxAbs = 0f;
            foreach (float s in mono.MonoSamples)
            {
                Assert.True(float.IsFinite(s));
                if (MathF.Abs(s) > maxAbs) maxAbs = MathF.Abs(s);
            }

            Assert.InRange(maxAbs, 0.45f, 0.55f);
        }

        [Fact]
        public void ReadMono_SupportsPcm8_16_24_32Bit()
        {
            foreach (int bits in new[] { 8, 16, 24, 32 })
            {
                byte[] wav = BuildPcmWav(22050, channels: 1, bitsPerSample: bits, frames: 2205, freqHz: 440f);
                using var ms = new MemoryStream(wav);
                AudioBuffer buffer = WavAudioCodec.ReadMono(ms, targetSampleRate: 22050);

                Assert.Equal(2205, buffer.MonoSamples.Length);
                float maxAbs = 0f;
                foreach (float s in buffer.MonoSamples)
                {
                    if (MathF.Abs(s) > maxAbs) maxAbs = MathF.Abs(s);
                }

                Assert.InRange(maxAbs, 0.45f, 0.65f);
            }
        }

        [Fact]
        public void WriteStereoPcm16_SanitizesNonFiniteAndClips()
        {
            string tempDir = CreateTempDir();
            try
            {
                string wavPath = Path.Combine(tempDir, "sanitize.wav");
                float[] input = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 2.5f, -3.0f, 0.25f };
                WavAudioCodec.WriteStereoPcm16(wavPath, input, 44100);

                float[] decoded = WavAudioCodec.ReadStereoFloatSamples(wavPath, out _, out _);
                Assert.Equal(6, decoded.Length);
                Assert.Equal(0f, decoded[0]);
                Assert.Equal(0f, decoded[1]);
                Assert.Equal(0f, decoded[2]);
                Assert.InRange(decoded[3], 0.99f, 1.0f);
                Assert.InRange(decoded[4], -1.0f, -0.99f);
                Assert.InRange(decoded[5], 0.24f, 0.26f);
            }
            finally
            {
                CleanupDir(tempDir);
            }
        }

        [Fact]
        public void ReadMono_WorksThroughMediaFoundationDecoderOnWindows()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            string tempDir = CreateTempDir();
            try
            {
                string wavPath = Path.Combine(tempDir, "mf_test.wav");
                int frames = 22050 / 2;
                var stereo = new float[frames * 2];
                for (int i = 0; i < frames; i++)
                {
                    float s = 0.5f * MathF.Sin(2f * MathF.PI * 440f * i / 22050f);
                    stereo[i * 2] = s;
                    stereo[i * 2 + 1] = s;
                }

                WavAudioCodec.WriteStereoPcm16(wavPath, stereo, 22050);

                AudioBuffer decoded = MediaFoundationDecoder.DecodeToMono(wavPath, 22050);
                Assert.Equal(22050, decoded.SampleRate);
                Assert.InRange(decoded.DurationSeconds, 0.45, 0.55);

                float maxAbs = 0f;
                foreach (float s in decoded.MonoSamples)
                {
                    Assert.True(float.IsFinite(s));
                    if (MathF.Abs(s) > maxAbs) maxAbs = MathF.Abs(s);
                }

                Assert.InRange(maxAbs, 0.40f, 0.60f);
            }
            finally
            {
                CleanupDir(tempDir);
            }
        }

        private static byte[] BuildWavWithExtraChunks(int sampleRate, ushort channels, ushort format, ushort bitsPerSample, float[] floatSamples)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            byte[] junk = { 1, 2, 3 }; // Odd length chunk to verify RIFF word-alignment padding.
            byte[] fmt = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(0, 2), format);
            BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2, 2), channels);
            BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(4, 4), sampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(8, 4), sampleRate * channels * (bitsPerSample / 8));
            BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12, 2), (ushort)(channels * (bitsPerSample / 8)));
            BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14, 2), bitsPerSample);

            byte[] data = new byte[floatSamples.Length * 4];
            for (int i = 0; i < floatSamples.Length; i++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 4, 4), floatSamples[i]);
            }

            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(0); // placeholder
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));

            bw.Write(System.Text.Encoding.ASCII.GetBytes("JUNK"));
            bw.Write(junk.Length);
            bw.Write(junk);
            bw.Write((byte)0); // pad byte for odd length

            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(fmt.Length);
            bw.Write(fmt);

            bw.Write(System.Text.Encoding.ASCII.GetBytes("fact"));
            bw.Write(4);
            bw.Write(floatSamples.Length / channels);

            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(data.Length);
            bw.Write(data);

            byte[] bytes = ms.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4, 4), bytes.Length - 8);
            return bytes;
        }

        private static byte[] BuildPcmWav(int sampleRate, ushort channels, int bitsPerSample, int frames, float freqHz)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            int bytesPerSample = bitsPerSample / 8;
            int dataSize = frames * channels * bytesPerSample;

            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataSize);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((ushort)1);
            bw.Write(channels);
            bw.Write(sampleRate);
            bw.Write(sampleRate * channels * bytesPerSample);
            bw.Write((ushort)(channels * bytesPerSample));
            bw.Write((ushort)bitsPerSample);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(dataSize);

            for (int i = 0; i < frames; i++)
            {
                float s = 0.55f * MathF.Sin(2f * MathF.PI * freqHz * i / sampleRate);
                for (int c = 0; c < channels; c++)
                {
                    switch (bitsPerSample)
                    {
                        case 8:
                            bw.Write((byte)Math.Clamp((int)MathF.Round(s * 127f) + 128, 0, 255));
                            break;
                        case 16:
                            bw.Write((short)Math.Clamp((int)MathF.Round(s * 32767f), short.MinValue, short.MaxValue));
                            break;
                        case 24:
                        {
                            int val = Math.Clamp((int)MathF.Round(s * 8388607f), -8388608, 8388607);
                            bw.Write((byte)(val & 0xFF));
                            bw.Write((byte)((val >> 8) & 0xFF));
                            bw.Write((byte)((val >> 16) & 0xFF));
                            break;
                        }
                        case 32:
                            bw.Write((int)Math.Clamp(Math.Round(s * 2147483647.0), int.MinValue, int.MaxValue));
                            break;
                    }
                }
            }

            return ms.ToArray();
        }

        private static string CreateTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "OmniBonk_WavTests_" + Guid.NewGuid().ToString("N"));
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
