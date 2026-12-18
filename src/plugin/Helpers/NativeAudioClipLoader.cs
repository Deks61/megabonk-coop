using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace OmniBonk.Helpers
{
    /// <summary>
    /// Creates Unity 2023.2+ <see cref="AudioClip"/> instances directly via IL2CPP _Injected ICalls.
    /// Avoids interop wrappers that depend on missing ReadOnlySpan&lt;T&gt;.GetPinnableReference() in BepInEx be.785.
    /// </summary>
    internal static class NativeAudioClipLoader
    {
        [StructLayout(LayoutKind.Explicit, Size = 16)]
        private struct ManagedSpanWrapper
        {
            [FieldOffset(0)] public IntPtr Begin;
            [FieldOffset(8)] public int Length;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CreateUserSoundInjectedDelegate(
            IntPtr self,
            IntPtr name,
            int lengthSamples,
            int channels,
            int frequency,
            [MarshalAs(UnmanagedType.I1)] bool stream);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool SetDataInjectedDelegate(
            IntPtr clip,
            IntPtr data,
            int samplesOffset);

        private static readonly object ResolveLock = new();
        private static bool resolveAttempted;
        private static bool isAvailable;
        private static MethodInfo constructInternalMethod;
        private static MethodInfo marshalNotNullMethod;
        private static CreateUserSoundInjectedDelegate createUserSoundInjected;
        private static SetDataInjectedDelegate setDataInjected;

        public static bool EnsureInitialized()
        {
            if (resolveAttempted)
            {
                return isAvailable;
            }

            lock (ResolveLock)
            {
                if (resolveAttempted)
                {
                    return isAvailable;
                }

                resolveAttempted = true;
                try
                {
                    // Construct_Internal_Injected returns a gcHandlePtr (not m_CachedPtr / Il2CppObject*),
                    // so we invoke the interop AudioClip.Construct_Internal() to obtain a valid managed proxy,
                    // then extract its native m_CachedPtr via MarshalledUnityObject.MarshalNotNull<AudioClip>.
                    constructInternalMethod = typeof(AudioClip).GetMethod(
                        "Construct_Internal",
                        BindingFlags.Public | BindingFlags.Static,
                        binder: null,
                        types: Type.EmptyTypes,
                        modifiers: null);

                    var marshalledType = typeof(UnityEngine.Object).GetNestedType(
                        "MarshalledUnityObject",
                        BindingFlags.Public);
                    var marshalGeneric = marshalledType?.GetMethod(
                        "MarshalNotNull",
                        BindingFlags.Public | BindingFlags.Static);
                    marshalNotNullMethod = marshalGeneric?.MakeGenericMethod(typeof(AudioClip));

                    createUserSoundInjected = IL2CPP.ResolveICall<CreateUserSoundInjectedDelegate>(
                        "UnityEngine.AudioClip::CreateUserSound_Injected");
                    setDataInjected = IL2CPP.ResolveICall<SetDataInjectedDelegate>(
                        "UnityEngine.AudioClip::SetData_Injected");

                    if (constructInternalMethod == null
                        || marshalNotNullMethod == null
                        || createUserSoundInjected == null
                        || setDataInjected == null)
                    {
                        Plugin.Log.LogError(
                            $"[CustomMusic] NativeAudioClipLoader init failed: " +
                            $"construct={constructInternalMethod != null}, " +
                            $"marshal={marshalNotNullMethod != null}, " +
                            $"create={createUserSoundInjected != null}, " +
                            $"setData={setDataInjected != null}.");
                        isAvailable = false;
                        return false;
                    }

                    isAvailable = true;
                    return true;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"[CustomMusic] NativeAudioClipLoader failed to resolve ICalls: {ex}");
                    isAvailable = false;
                    return false;
                }
            }
        }

        /// <summary>
        /// Creates a non-streaming AudioClip on the Unity main thread and uploads interleaved float PCM samples.
        /// Caller must retain a strong managed reference to the returned AudioClip to prevent GC collection.
        /// </summary>
        public static unsafe AudioClip CreateFromPcm(
            string clipName,
            float[] interleavedSamples,
            int channels,
            int frequency)
        {
            if (string.IsNullOrWhiteSpace(clipName))
            {
                clipName = "CustomMusicClip";
            }

            if (interleavedSamples == null || interleavedSamples.Length == 0)
            {
                Plugin.Log.LogWarning($"[CustomMusic] Cannot create AudioClip '{clipName}': empty PCM buffer.");
                return null;
            }

            if (channels <= 0 || frequency <= 0)
            {
                Plugin.Log.LogWarning(
                    $"[CustomMusic] Cannot create AudioClip '{clipName}': invalid format (channels={channels}, frequency={frequency}).");
                return null;
            }

            int frameCount = interleavedSamples.Length / channels;
            if (frameCount <= 0 || frameCount * channels != interleavedSamples.Length)
            {
                Plugin.Log.LogWarning(
                    $"[CustomMusic] Cannot create AudioClip '{clipName}': sample count {interleavedSamples.Length} is not divisible by channels {channels}.");
                return null;
            }

            if (!EnsureInitialized())
            {
                return null;
            }

            AudioClip createdClip = null;
            try
            {
                createdClip = constructInternalMethod.Invoke(null, null) as AudioClip;
                if (createdClip == null)
                {
                    Plugin.Log.LogError($"[CustomMusic] AudioClip.Construct_Internal returned null for '{clipName}'.");
                    return null;
                }

                var boxedPtr = marshalNotNullMethod.Invoke(null, [createdClip]);
                IntPtr nativeClipPtr = boxedPtr is IntPtr ptr ? ptr : IntPtr.Zero;
                if (nativeClipPtr == IntPtr.Zero)
                {
                    Plugin.Log.LogError($"[CustomMusic] MarshalledUnityObject.MarshalNotNull returned zero for '{clipName}'.");
                    TryDestroyClip(createdClip);
                    return null;
                }

                fixed (char* namePtr = clipName)
                {
                    var nameSpan = new ManagedSpanWrapper
                    {
                        Begin = (IntPtr)namePtr,
                        Length = clipName.Length
                    };

                    createUserSoundInjected(
                        nativeClipPtr,
                        (IntPtr)(&nameSpan),
                        frameCount,
                        channels,
                        frequency,
                        false);
                }

                bool uploaded;
                fixed (float* dataPtr = interleavedSamples)
                {
                    var dataSpan = new ManagedSpanWrapper
                    {
                        Begin = (IntPtr)dataPtr,
                        Length = interleavedSamples.Length
                    };

                    uploaded = setDataInjected(nativeClipPtr, (IntPtr)(&dataSpan), 0);
                }

                if (!uploaded)
                {
                    Plugin.Log.LogError($"[CustomMusic] SetData_Injected returned false for '{clipName}'.");
                    TryDestroyClip(createdClip);
                    return null;
                }

                createdClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return createdClip;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[CustomMusic] Failed to create AudioClip '{clipName}': {ex}");
                TryDestroyClip(createdClip);
                return null;
            }
        }

        private static void TryDestroyClip(AudioClip clip)
        {
            if (clip == null)
            {
                return;
            }

            try
            {
                UnityEngine.Object.Destroy(clip);
            }
            catch
            {
            }
        }
    }
}
