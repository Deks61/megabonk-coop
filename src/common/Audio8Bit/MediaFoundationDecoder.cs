using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace OmniBonk.Common.Audio8Bit
{
    /// <summary>
    /// Native Windows Media Foundation audio decoder (mfplat.dll + mfreadwrite.dll).
    /// Decodes .mp3, .flac, .m4a, .aac, .wma, .wav, and .ogg (when system codec is present)
    /// directly to interleaved stereo IEEE float samples without external tools or NuGet dependencies.
    /// </summary>
    public static class MediaFoundationDecoder
    {
        public const int LongPathThreshold = 248;

        private const uint MfVersion = 0x00020070;
        private const uint MfStartupNoSocket = 0x1;
        private const uint MfSourceReaderAllStreams = 0xFFFFFFFE;
        private const uint MfSourceReaderFirstAudioStream = 0xFFFFFFFD;
        private const uint MfSourceReaderFlagEndOfStream = 0x00000002;
        private const uint MfSourceReaderFlagCurrentMediaTypeChanged = 0x00000020;

        private const int MfETopoCodecNotFound = unchecked((int)0xC00D5212);
        private const int MfEUnsupportedBytestreamType = unchecked((int)0xC00D36C4);
        private const int MfEInvalidMediaType = unchecked((int)0xC00D36B4);
        private const int MfEUnsupportedRepresentation = unchecked((int)0xC00D36B3);
        private const int MfENotFound = unchecked((int)0xC00D36D5);

        private static readonly Guid MfMtMajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MfMtSubtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MfMtAudioNumChannels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        private static readonly Guid MfMtAudioSamplesPerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        private static readonly Guid MfMtAudioBitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        private static readonly Guid MfMediaTypeAudio = new Guid("73647561-0000-0010-8000-00aa00389b71");
        private static readonly Guid MfAudioFormatFloat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        private static readonly HashSet<string> SupportedExtensionsSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".flac", ".m4a", ".aac", ".wma", ".ogg", ".wav"
        };

        public static bool IsSupportedExtension(string extension)
        {
            return !string.IsNullOrEmpty(extension) && SupportedExtensionsSet.Contains(extension);
        }

        public static float[] DecodeToStereo(string filePath, int targetSampleRate = WavAudioCodec.CanonicalSampleRate)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Audio file path cannot be null or whitespace.", nameof(filePath));
            }

            string ioPath = NormalizeIoPath(filePath);
            if (!File.Exists(ioPath))
            {
                throw new FileNotFoundException($"Audio file not found: {filePath}", filePath);
            }

            if (targetSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(targetSampleRate), "Target sample rate must be positive.");
            }

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                throw new PlatformNotSupportedException("MediaFoundationDecoder is only supported on Windows 10/11.");
            }

            string extension = Path.GetExtension(filePath);
            string? tempCopyPath = null;
            bool mfStarted = false;
            IMFSourceReader? reader = null;
            IMFMediaType? requestedType = null;
            IMFMediaType? currentType = null;

            try
            {
                string sourcePathForMf = PrepareSourcePathForMediaFoundation(filePath, out tempCopyPath);

                int hr = MFStartup(MfVersion, MfStartupNoSocket);
                ThrowIfFailed(hr, filePath, extension, "MFStartup");
                mfStarted = true;

                hr = MFCreateSourceReaderFromURL(sourcePathForMf, IntPtr.Zero, out reader);
                ThrowIfFailed(hr, filePath, extension, "MFCreateSourceReaderFromURL");
                if (reader == null)
                {
                    throw new InvalidDataException($"Media Foundation returned a null reader for '{filePath}'.");
                }

                hr = reader.SetStreamSelection(MfSourceReaderAllStreams, false);
                ThrowIfFailed(hr, filePath, extension, "SetStreamSelection(ALL, false)");

                hr = reader.SetStreamSelection(MfSourceReaderFirstAudioStream, true);
                ThrowIfFailed(hr, filePath, extension, "SetStreamSelection(FIRST_AUDIO, true)");

                hr = MFCreateMediaType(out requestedType);
                ThrowIfFailed(hr, filePath, extension, "MFCreateMediaType");

                Guid majorGuid = MfMtMajorType;
                Guid audioGuid = MfMediaTypeAudio;
                hr = requestedType.SetGUID(ref majorGuid, ref audioGuid);
                ThrowIfFailed(hr, filePath, extension, "SetGUID(MF_MT_MAJOR_TYPE)");

                Guid subtypeGuid = MfMtSubtype;
                Guid floatGuid = MfAudioFormatFloat;
                hr = requestedType.SetGUID(ref subtypeGuid, ref floatGuid);
                ThrowIfFailed(hr, filePath, extension, "SetGUID(MF_MT_SUBTYPE)");

                hr = reader.SetCurrentMediaType(MfSourceReaderFirstAudioStream, IntPtr.Zero, requestedType);
                ThrowIfFailed(hr, filePath, extension, "SetCurrentMediaType(MFAudioFormat_Float)");

                hr = reader.GetCurrentMediaType(MfSourceReaderFirstAudioStream, out currentType);
                ThrowIfFailed(hr, filePath, extension, "GetCurrentMediaType");

                int channels = ReadChannelCount(currentType);
                int sampleRate = ReadSampleRate(currentType);
                int bitsPerSample = ReadBitsPerSample(currentType);
                if (bitsPerSample != 32)
                {
                    throw new NotSupportedException($"Media Foundation negotiated unexpected bit depth ({bitsPerSample}-bit) for '{filePath}'.");
                }

                var segments = new List<(List<float> Samples, int SampleRate)>();
                var currentSegment = new List<float>(sampleRate * 4 * WavAudioCodec.CanonicalChannels);
                segments.Add((currentSegment, sampleRate));

                while (true)
                {
                    hr = reader.ReadSample(
                        MfSourceReaderFirstAudioStream,
                        0,
                        out _,
                        out uint flags,
                        out _,
                        out IMFSample? sample);

                    ThrowIfFailed(hr, filePath, extension, "ReadSample");

                    try
                    {
                        if ((flags & MfSourceReaderFlagCurrentMediaTypeChanged) != 0)
                        {
                            ReleaseCom(ref currentType);
                            int typeHr = reader.GetCurrentMediaType(MfSourceReaderFirstAudioStream, out currentType);
                            ThrowIfFailed(typeHr, filePath, extension, "GetCurrentMediaType(changed)");
                            channels = ReadChannelCount(currentType);
                            int newSampleRate = ReadSampleRate(currentType);
                            if (newSampleRate != sampleRate)
                            {
                                sampleRate = newSampleRate;
                                if (currentSegment.Count == 0)
                                {
                                    segments[segments.Count - 1] = (currentSegment, sampleRate);
                                }
                                else
                                {
                                    currentSegment = new List<float>(sampleRate * 4 * WavAudioCodec.CanonicalChannels);
                                    segments.Add((currentSegment, sampleRate));
                                }
                            }
                        }

                        if (sample != null)
                        {
                            IMFMediaBuffer? mediaBuffer = null;
                            bool bufferLocked = false;
                            try
                            {
                                int bufHr = sample.ConvertToContiguousBuffer(out mediaBuffer);
                                ThrowIfFailed(bufHr, filePath, extension, "ConvertToContiguousBuffer");

                                int lockHr = mediaBuffer.Lock(out IntPtr dataPtr, out _, out uint currentLength);
                                ThrowIfFailed(lockHr, filePath, extension, "IMFMediaBuffer.Lock");
                                bufferLocked = true;

                                AppendFloatSamplesAsStereo(dataPtr, (int)currentLength, channels, currentSegment);
                            }
                            finally
                            {
                                if (bufferLocked && mediaBuffer != null)
                                {
                                    mediaBuffer.Unlock();
                                }

                                ReleaseCom(ref mediaBuffer);
                            }
                        }
                    }
                    finally
                    {
                        ReleaseCom(ref sample);
                    }

                    if ((flags & MfSourceReaderFlagEndOfStream) != 0)
                    {
                        break;
                    }
                }

                return CombineAndResampleSegments(segments, targetSampleRate);
            }
            finally
            {
                ReleaseCom(ref currentType);
                ReleaseCom(ref requestedType);
                ReleaseCom(ref reader);

                if (mfStarted)
                {
                    MFShutdown();
                }

                if (tempCopyPath != null)
                {
                    TryDeleteTempFile(tempCopyPath);
                }
            }
        }

        public static string PrepareSourcePathForMediaFoundation(string filePath, out string? tempCopyPath)
        {
            if (filePath.Length < LongPathThreshold)
            {
                tempCopyPath = null;
                return filePath;
            }

            string extension = Path.GetExtension(filePath);
            if (extension.Length > 16)
            {
                extension = string.Empty;
            }

            string tempPath = Path.Combine(Path.GetTempPath(), $"ob_mf_{Guid.NewGuid():N}{extension}");
            string sourceIoPath = NormalizeIoPath(filePath);
            File.Copy(sourceIoPath, tempPath, overwrite: true);
            tempCopyPath = tempPath;
            return tempPath;
        }

        private static string NormalizeIoPath(string filePath)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                || filePath.Length < LongPathThreshold
                || filePath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return filePath;
            }

            string fullPath = Path.GetFullPath(filePath);
            if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return fullPath;
            }

            if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return @"\\?\UNC\" + fullPath.Substring(2);
            }

            return @"\\?\" + fullPath;
        }

        private static void TryDeleteTempFile(string path)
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
                // Never mask original decoding errors during temp cleanup.
            }
        }

        private static float[] CombineAndResampleSegments(
            List<(List<float> Samples, int SampleRate)> segments,
            int targetSampleRate)
        {
            if (segments.Count == 1)
            {
                var (samples, rate) = segments[0];
                float[] raw = samples.ToArray();
                return rate == targetSampleRate
                    ? raw
                    : WavAudioCodec.ResampleStereo(raw, rate, targetSampleRate);
            }

            var resampledParts = new List<float[]>(segments.Count);
            int totalLength = 0;
            foreach (var (samples, rate) in segments)
            {
                if (samples.Count == 0)
                {
                    continue;
                }

                float[] part = samples.ToArray();
                if (rate != targetSampleRate)
                {
                    part = WavAudioCodec.ResampleStereo(part, rate, targetSampleRate);
                }

                resampledParts.Add(part);
                totalLength += part.Length;
            }

            var combined = new float[totalLength];
            int offset = 0;
            foreach (float[] part in resampledParts)
            {
                Array.Copy(part, 0, combined, offset, part.Length);
                offset += part.Length;
            }

            return combined;
        }

        private static void AppendFloatSamplesAsStereo(IntPtr dataPtr, int byteLength, int channels, List<float> stereoOut)
        {
            if (dataPtr == IntPtr.Zero || byteLength < 4 || channels <= 0)
            {
                return;
            }

            int totalFloats = byteLength / 4;
            int frames = totalFloats / channels;
            if (frames <= 0)
            {
                return;
            }

            float[] samples = new float[totalFloats];
            Marshal.Copy(dataPtr, samples, 0, totalFloats);

            float[] stereoChunk = WavAudioCodec.ConvertToInterleavedStereo(samples.AsSpan(0, frames * channels), channels);
            stereoOut.AddRange(stereoChunk);
        }

        private static int ReadChannelCount(IMFMediaType mediaType)
        {
            Guid key = MfMtAudioNumChannels;
            int hr = mediaType.GetUINT32(ref key, out uint channels);
            if (hr < 0 || channels == 0)
            {
                throw new InvalidDataException($"Unable to read audio channel count from Media Foundation (0x{hr:X8}).");
            }

            return (int)channels;
        }

        private static int ReadSampleRate(IMFMediaType mediaType)
        {
            Guid key = MfMtAudioSamplesPerSecond;
            int hr = mediaType.GetUINT32(ref key, out uint rate);
            if (hr < 0 || rate == 0)
            {
                throw new InvalidDataException($"Unable to read audio sample rate from Media Foundation (0x{hr:X8}).");
            }

            return (int)rate;
        }

        private static int ReadBitsPerSample(IMFMediaType mediaType)
        {
            Guid key = MfMtAudioBitsPerSample;
            int hr = mediaType.GetUINT32(ref key, out uint bits);
            return hr >= 0 && bits > 0 ? (int)bits : 32;
        }

        private static void ThrowIfFailed(int hr, string filePath, string extension, string step)
        {
            if (hr >= 0)
            {
                return;
            }

            if (string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase) &&
                (hr == MfETopoCodecNotFound || hr == MfEUnsupportedBytestreamType || hr == MfEInvalidMediaType || hr == MfEUnsupportedRepresentation || hr == MfENotFound))
            {
                throw new NotSupportedException(
                    $"OGG codec is not available on this Windows installation (HRESULT 0x{hr:X8} at {step}). " +
                    "Install the free 'Web Media Extensions' package from Microsoft Store or convert the file to MP3/WAV/FLAC.");
            }

            if (hr == MfETopoCodecNotFound || hr == MfEUnsupportedBytestreamType)
            {
                throw new NotSupportedException(
                    $"No system Media Foundation codec found for '{Path.GetFileName(filePath)}' (HRESULT 0x{hr:X8} at {step}).");
            }

            throw new InvalidOperationException(
                $"Media Foundation failed to decode '{Path.GetFileName(filePath)}' at {step} (HRESULT 0x{hr:X8}).",
                Marshal.GetExceptionForHR(hr));
        }

        private static void ReleaseCom<T>(ref T? comObject) where T : class
        {
            if (comObject != null)
            {
                try
                {
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Marshal.IsComObject(comObject))
                    {
                        Marshal.ReleaseComObject(comObject);
                    }
                }
                catch
                {
                    // Never mask original decoding errors during COM teardown.
                }
                finally
                {
                    comObject = null;
                }
            }
        }

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(uint version, uint flags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL(
            string pwszURL,
            IntPtr pAttributes,
            out IMFSourceReader ppSourceReader);

        [ComImport]
        [Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSourceReader
        {
            [PreserveSig] int GetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] out bool pfSelected);
            [PreserveSig] int SetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] bool fSelected);
            [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType ppMediaType);
            [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType ppMediaType);
            [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
            [PreserveSig] int SetCurrentPosition([In] ref Guid guidTimeFormat, IntPtr varPosition);
            [PreserveSig] int ReadSample(
                uint dwStreamIndex,
                uint dwControlFlags,
                out uint pdwActualStreamIndex,
                out uint pdwStreamFlags,
                out long pllTimestamp,
                out IMFSample? ppSample);
            [PreserveSig] int Flush(uint dwStreamIndex);
            [PreserveSig] int GetServiceForStream(uint dwStreamIndex, [In] ref Guid guidService, [In] ref Guid riid, out IntPtr ppvObject);
            [PreserveSig] int GetPresentationAttribute(uint dwStreamIndex, [In] ref Guid guidAttribute, IntPtr pvarAttribute);
        }

        [ComImport]
        [Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            // IMFAttributes methods (3..32)
            [PreserveSig] int GetItem([In] ref Guid guidKey, IntPtr pValue);
            [PreserveSig] int GetItemType([In] ref Guid guidKey, out int pType);
            [PreserveSig] int CompareItem([In] ref Guid guidKey, IntPtr value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] int Compare(IntPtr pTheirs, int matchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
            [PreserveSig] int GetDouble([In] ref Guid guidKey, out double pfValue);
            [PreserveSig] int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
            [PreserveSig] int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, IntPtr pcchLength);
            [PreserveSig] int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, IntPtr pcbBlobSize);
            [PreserveSig] int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int SetItem([In] ref Guid guidKey, IntPtr value);
            [PreserveSig] int DeleteItem([In] ref Guid guidKey);
            [PreserveSig] int DeleteAllItems();
            [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
            [PreserveSig] int SetDouble([In] ref Guid guidKey, double fValue);
            [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
            [PreserveSig] int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] int SetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] int SetUnknown([In] ref Guid guidKey, IntPtr pUnknown);
            [PreserveSig] int LockStore();
            [PreserveSig] int UnlockStore();
            [PreserveSig] int GetCount(out uint pcItems);
            [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] int CopyAllItems(IntPtr pDest);

            // IMFMediaType methods (33..37)
            [PreserveSig] int GetMajorType(out Guid pguidMajorType);
            [PreserveSig] int IsCompressedFormat([MarshalAs(UnmanagedType.Bool)] out bool pfCompressed);
            [PreserveSig] int IsEqual(IMFMediaType pIMediaType, out uint pdwFlags);
            [PreserveSig] int GetRepresentation(Guid guidRepresentation, out IntPtr ppvRepresentation);
            [PreserveSig] int FreeRepresentation(Guid guidRepresentation, IntPtr pvRepresentation);
        }

        [ComImport]
        [Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            // IMFAttributes methods (3..32)
            [PreserveSig] int GetItem([In] ref Guid guidKey, IntPtr pValue);
            [PreserveSig] int GetItemType([In] ref Guid guidKey, out int pType);
            [PreserveSig] int CompareItem([In] ref Guid guidKey, IntPtr value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] int Compare(IntPtr pTheirs, int matchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
            [PreserveSig] int GetDouble([In] ref Guid guidKey, out double pfValue);
            [PreserveSig] int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
            [PreserveSig] int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, IntPtr pcchLength);
            [PreserveSig] int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, IntPtr pcbBlobSize);
            [PreserveSig] int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int SetItem([In] ref Guid guidKey, IntPtr value);
            [PreserveSig] int DeleteItem([In] ref Guid guidKey);
            [PreserveSig] int DeleteAllItems();
            [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
            [PreserveSig] int SetDouble([In] ref Guid guidKey, double fValue);
            [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
            [PreserveSig] int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] int SetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] int SetUnknown([In] ref Guid guidKey, IntPtr pUnknown);
            [PreserveSig] int LockStore();
            [PreserveSig] int UnlockStore();
            [PreserveSig] int GetCount(out uint pcItems);
            [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] int CopyAllItems(IntPtr pDest);

            // IMFSample methods (33..46)
            [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
            [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
            [PreserveSig] int GetSampleTime(out long phnsSampleTime);
            [PreserveSig] int SetSampleTime(long hnsSampleTime);
            [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
            [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
            [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
            [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
            [PreserveSig] int AddBuffer(IMFMediaBuffer pBuffer);
            [PreserveSig] int RemoveBufferByIndex(uint dwIndex);
            [PreserveSig] int RemoveAllBuffers();
            [PreserveSig] int GetTotalLength(out uint pcbTotalLength);
            [PreserveSig] int CopyToBuffer(IMFMediaBuffer pBuffer);
        }

        [ComImport]
        [Guid("045fa593-8799-42b8-bc8d-8968c6453507")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
            [PreserveSig] int Unlock();
            [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
            [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
            [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
        }
    }
}
