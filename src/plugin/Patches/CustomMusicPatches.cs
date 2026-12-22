using System;
using Assets.Scripts.Audio.Music;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Utility;
using HarmonyLib;
using Il2CppSystem.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Configuration;
using OmniBonk.Services;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OmniBonk.Patches
{
    internal static class CustomMusicPatchState
    {
        private static ICustomMusicService cachedService;
        private static string lastPrevKeyRaw;
        private static KeyCode lastPrevKey = KeyCode.F7;
        private static string lastNextKeyRaw;
        private static KeyCode lastNextKey = KeyCode.F8;
        private static bool wasPrevKeyHeld;
        private static bool wasNextKeyHeld;
        private static float nextSwitchAllowedTime;
        private static int lastTrackedClipId;
        private static float lastObservedTime;
        private static bool wasPlayingCurrentClip;
        private static float nextAutoAdvanceAllowedTime;

        public static ICustomMusicService Service => cachedService ??= Plugin.Services?.GetService<ICustomMusicService>();

        public static void ResetTrackEndTracking()
        {
            lastTrackedClipId = 0;
            lastObservedTime = 0f;
            wasPlayingCurrentClip = false;
        }

        public static void MarkTrackSwitched()
        {
            ResetTrackEndTracking();
            nextAutoAdvanceAllowedTime = Time.unscaledTime + 0.5f;
        }

        public static void TryAutoAdvanceIfEnded(MusicController controller, ICustomMusicService service)
        {
            var source = controller.musicSource;
            if (source == null)
            {
                ResetTrackEndTracking();
                return;
            }

            var clip = source.clip;
            if (clip == null || !service.IsCustomTrack(controller.currentTrack) || source.loop)
            {
                ResetTrackEndTracking();
                return;
            }

            if (controller.desiredVolume <= 0.001f || MyTime.paused)
            {
                return;
            }

            var clipId = clip.GetInstanceID();
            var clipLength = clip.length;
            if (clipId != lastTrackedClipId)
            {
                lastTrackedClipId = clipId;
                lastObservedTime = source.isPlaying ? source.time : 0f;
                wasPlayingCurrentClip = source.isPlaying;
                return;
            }

            if (source.isPlaying)
            {
                wasPlayingCurrentClip = true;
                lastObservedTime = source.time;
            }

            if (Time.unscaledTime < nextAutoAdvanceAllowedTime || !wasPlayingCurrentClip || clipLength <= 0.5f)
            {
                return;
            }

            var endedWhileStopped = !source.isPlaying && lastObservedTime >= Math.Max(0.5f, clipLength - 1.5f);
            var reachedEndWhilePlaying = source.isPlaying && source.time >= clipLength - 0.05f;
            if (!endedWhileStopped && !reachedEndWhilePlaying)
            {
                return;
            }

            MarkTrackSwitched();
            service.AutoAdvanceTrack();
        }

        public static KeyCode GetPreviousTrackKey()
        {
            var raw = ModConfig.PreviousTrackKey?.Value;
            if (!string.Equals(raw, lastPrevKeyRaw, StringComparison.Ordinal))
            {
                lastPrevKeyRaw = raw;
                lastPrevKey = ModConfig.ParseKeyCode(ModConfig.PreviousTrackKey, KeyCode.F7);
            }

            return lastPrevKey;
        }

        public static KeyCode GetNextTrackKey()
        {
            var raw = ModConfig.NextTrackKey?.Value;
            if (!string.Equals(raw, lastNextKeyRaw, StringComparison.Ordinal))
            {
                lastNextKeyRaw = raw;
                lastNextKey = ModConfig.ParseKeyCode(ModConfig.NextTrackKey, KeyCode.F8);
            }

            return lastNextKey;
        }

        public static bool PollTrackSwitchDelta(out int delta)
        {
            delta = 0;
            var prevKey = GetPreviousTrackKey();
            var nextKey = GetNextTrackKey();
            var prevHeld = prevKey != KeyCode.None
                && BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)prevKey);
            var nextHeld = nextKey != KeyCode.None
                && BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)nextKey);

            var prevJustPressed = prevHeld && !wasPrevKeyHeld;
            var nextJustPressed = nextHeld && !wasNextKeyHeld;
            wasPrevKeyHeld = prevHeld;
            wasNextKeyHeld = nextHeld;

            if (!prevJustPressed && !nextJustPressed)
            {
                return false;
            }

            delta = nextJustPressed ? 1 : -1;
            return true;
        }

        public static bool TryConsumeHotkeyCooldown()
        {
            var now = Time.unscaledTime;
            if (now < nextSwitchAllowedTime)
            {
                return false;
            }

            nextSwitchAllowedTime = now + 0.25f;
            return true;
        }

        public static bool IsTypingInTextInput()
        {
            try
            {
                var selected = EventSystem.current?.currentSelectedGameObject;
                if (selected == null)
                {
                    return false;
                }

                return selected.GetComponent<TMP_InputField>() != null
                    || selected.GetComponent<InputField>() != null;
            }
            catch
            {
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(MusicTrack))]
    internal static class MusicTrackCustomPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MusicTrack.LoadToMemory))]
        public static bool LoadToMemory_Prefix(MusicTrack __instance)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || __instance == null || !service.IsCustomTrack(__instance))
            {
                return true;
            }

            service.EnsureTrackLoaded(__instance);
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(MusicTrack.UnloadFromMemory))]
        public static bool UnloadFromMemory_Prefix(MusicTrack __instance)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || __instance == null || !service.IsCustomTrack(__instance))
            {
                return true;
            }

            // Never unload procedural AudioClips owned by CustomMusicService.
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(MusicTrack.IsLoadedInMemory))]
        public static bool IsLoadedInMemory_Prefix(MusicTrack __instance, ref bool __result)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || __instance == null || !service.IsCustomTrack(__instance))
            {
                return true;
            }

            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(MusicUtility))]
    internal static class MusicUtilityCustomPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicUtility.GetTracks))]
        public static void GetTracks_Postfix(ref List<MusicTrack> __result)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || __result == null)
            {
                return;
            }

            RecordAndAppendCustomTracks(service, __result, recordVanillaCount: true);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicUtility.GetTracksOther))]
        public static void GetTracksOther_Postfix(ref List<MusicTrack> __result)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || __result == null)
            {
                return;
            }

            RecordAndAppendCustomTracks(service, __result, recordVanillaCount: false);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicUtility.GetMusicTrackToPlay))]
        public static void GetMusicTrackToPlay_Postfix(RunConfig runConfig, ref MusicTrack __result)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null)
            {
                return;
            }

            var selected = service.SelectTrackForRun(runConfig, __result);
            if (selected != null)
            {
                __result = selected;
            }
        }

        private static void RecordAndAppendCustomTracks(
            ICustomMusicService service,
            List<MusicTrack> targetList,
            bool recordVanillaCount)
        {
            var existingIds = new System.Collections.Generic.HashSet<int>();
            var vanillaCount = 0;

            for (var i = 0; i < targetList.Count; i++)
            {
                var item = targetList[i];
                if (item == null)
                {
                    continue;
                }

                existingIds.Add(item.GetInstanceID());
                if (!service.IsCustomTrack(item))
                {
                    vanillaCount++;
                }
            }

            if (recordVanillaCount)
            {
                service.RecordVanillaTrackCount(vanillaCount);
            }

            if (!service.IsEnabled)
            {
                return;
            }

            var customTracks = service.GetOrCreateCustomTracks();
            for (var i = 0; i < customTracks.Count; i++)
            {
                var custom = customTracks[i];
                if (custom == null)
                {
                    continue;
                }

                var customId = custom.GetInstanceID();
                if (existingIds.Contains(customId))
                {
                    continue;
                }

                targetList.Add(custom);
                existingIds.Add(customId);
            }
        }
    }

    [HarmonyPatch(typeof(MusicSelectionUi))]
    internal static class MusicSelectionUiCustomPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicSelectionUi.Flip))]
        public static void Flip_Postfix(MusicSelectionUi __instance)
        {
            SyncSelection(__instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicSelectionUi.UpdateTrack))]
        public static void UpdateTrack_Postfix(MusicSelectionUi __instance, bool playTrack)
        {
            if (playTrack)
            {
                SyncSelection(__instance);
            }
        }

        private static void SyncSelection(MusicSelectionUi ui)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || ui == null || ui.tracks == null)
            {
                return;
            }

            var idx = MusicSelectionUi.index;
            if (idx < 0 || idx >= ui.tracks.Count)
            {
                return;
            }

            service.OnUiTrackSelected(ui.tracks[idx]);
        }
    }

    [HarmonyPatch(typeof(MusicController))]
    internal static class MusicControllerCustomPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MusicController.PlayMusicTrack))]
        public static void PlayMusicTrack_Prefix(MusicTrack musicTrack)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || musicTrack == null || !service.IsCustomTrack(musicTrack))
            {
                return;
            }

            service.EnsureTrackLoaded(musicTrack);
            musicTrack.intro = null;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicController.PlayMusicTrack))]
        public static void PlayMusicTrack_Postfix(MusicController __instance, MusicTrack musicTrack)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || __instance == null || musicTrack == null || !service.IsCustomTrack(musicTrack))
            {
                return;
            }

            var source = __instance.musicSource;
            if (source == null)
            {
                return;
            }

            var shouldLoop = service.ShouldLoopCurrentCustomTrack;
            __instance.isPlayingIntro = false;
            source.loop = shouldLoop;

            if (musicTrack.loop != null && source.clip != musicTrack.loop)
            {
                source.clip = musicTrack.loop;
                source.loop = shouldLoop;
                source.Play();
            }

            CustomMusicPatchState.ResetTrackEndTracking();
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicController.PlayStageMusic))]
        public static void PlayStageMusic_Postfix(MusicController __instance)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || __instance == null || __instance.musicSource == null)
            {
                return;
            }

            if (__instance.currentTrack != null && service.IsCustomTrack(__instance.currentTrack))
            {
                __instance.musicSource.loop = service.ShouldLoopCurrentCustomTrack;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(MusicController.Update))]
        public static void Update_Postfix(MusicController __instance)
        {
            var service = CustomMusicPatchState.Service;
            if (service == null || !service.IsEnabled || __instance == null)
            {
                return;
            }

            if (MusicController.Instance != null && __instance != MusicController.Instance)
            {
                return;
            }

            var pressed = CustomMusicPatchState.PollTrackSwitchDelta(out var delta);
            if (!Application.isFocused)
            {
                return;
            }

            if (GameManager.Instance == null || GameManager.Instance.player == null)
            {
                return;
            }

            if (!CustomMusicPatchState.IsTypingInTextInput()
                && pressed
                && CustomMusicPatchState.TryConsumeHotkeyCooldown())
            {
                CustomMusicPatchState.MarkTrackSwitched();
                service.SwitchTrack(delta);
                return;
            }

            CustomMusicPatchState.TryAutoAdvanceIfEnded(__instance, service);
        }
    }
}
