using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Assets.Scripts.Audio.Music;
using Assets.Scripts.Game.Other;
using BepInEx;
using BepInEx.Logging;
using OmniBonk.Common.Audio8Bit;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Scripts;
using UnityEngine;

namespace OmniBonk.Services
{
    public interface ICustomMusicService
    {
        bool IsEnabled { get; }
        bool IsCustomMusicOnlyActive { get; }
        bool HasReadyTracks { get; }
        string SelectedCustomTrackId { get; }
        string MusicDirectory { get; }

        void StartBackgroundSync();
        void Stop();

        bool IsCustomTrack(MusicTrack track);
        IReadOnlyList<MusicTrack> GetOrCreateCustomTracks();
        void EnsureTrackLoaded(MusicTrack track);

        void OnUiTrackSelected(MusicTrack track);
        MusicTrack SelectTrackForRun(RunConfig runConfig, MusicTrack vanillaSelected);
        void RecordVanillaTrackCount(int count);
        int SanitizeNetworkTrackIndex(int index);

        void SwitchTrack(int delta);
    }

    internal sealed class CustomMusicService : ICustomMusicService
    {
        private sealed class ReadyTrackInfo
        {
            public string Id { get; init; } = string.Empty;
            public string SourceFileName { get; init; } = string.Empty;
            public string SourceSha256 { get; init; } = string.Empty;
            public string DisplayName { get; init; } = string.Empty;
            public string CachedWavPath { get; init; } = string.Empty;
            public double DurationSeconds { get; init; }
            public bool Enabled { get; init; } = true;
        }

        private sealed class CustomTrackRecord
        {
            public string Id { get; init; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public string CachedWavPath { get; set; } = string.Empty;
            public string LoadedWavPath { get; set; } = string.Empty;
            public CustomTrackEntry Entry { get; set; }
            public bool ReconvertAttempted { get; set; }
            public MusicTrack Track { get; init; }
            public AudioClip Clip { get; set; }
        }

        private readonly ManualLogSource logger;
        private readonly CustomMusicLibraryService libraryService;
        private readonly object stateLock = new();
        private readonly System.Random random = new();

        private readonly Dictionary<string, CustomTrackRecord> recordsById = new(StringComparer.Ordinal);
        private readonly Dictionary<int, CustomTrackRecord> recordsByInstanceId = new();
        private readonly HashSet<int> customTrackInstanceIds = new();
        private readonly List<AudioClip> retainedClips = new();

        private List<ReadyTrackInfo> readyTracks = new();
        private CancellationTokenSource syncCts;
        private int syncStarted;
        private volatile int manifestMusicMode = (int)CustomMusicMode.Both;
        private volatile string selectedCustomTrackId;
        private string lastPlayedCustomTrackId;
        private int vanillaTrackCount;

        public CustomMusicService(ManualLogSource logger, ILocalizationService localizationService)
        {
            this.logger = logger;
            MusicDirectory = Path.Combine(Paths.ConfigPath, "OmniBonk", "CustomMusic");
            libraryService = new CustomMusicLibraryService(MusicDirectory);

            TryRefreshManifestMode();

            if (localizationService is LocalizationService concrete)
            {
                concrete.LocalizationOverrides.TryAdd(("OmniBonk", "CustomMusicTitle"), "Своя музыка");
                concrete.LocalizationOverrides.TryAdd(("OmniBonk", "CustomMusicDesc"), "♪ {0}");
            }
        }

        public bool IsEnabled => ResolveActiveMode() != CustomMusicMode.OriginalOnly;

        public bool HasReadyTracks
        {
            get
            {
                lock (stateLock)
                {
                    return readyTracks.Count > 0;
                }
            }
        }

        public bool IsCustomMusicOnlyActive =>
            HasReadyTracks && ResolveActiveMode() == CustomMusicMode.CustomOnly;

        public string SelectedCustomTrackId => selectedCustomTrackId;

        public string MusicDirectory { get; }

        private CustomMusicMode ResolveActiveMode()
        {
            if (!(ModConfig.EnableCustomMusic?.Value ?? true))
            {
                return CustomMusicMode.OriginalOnly;
            }

            var manifestMode = (CustomMusicMode)manifestMusicMode;
            if (manifestMode == CustomMusicMode.OriginalOnly)
            {
                return CustomMusicMode.OriginalOnly;
            }

            if ((ModConfig.CustomMusicOnly?.Value ?? false) || manifestMode == CustomMusicMode.CustomOnly)
            {
                return CustomMusicMode.CustomOnly;
            }

            return CustomMusicMode.Both;
        }

        private void TryRefreshManifestMode()
        {
            try
            {
                if (File.Exists(libraryService.ManifestPath))
                {
                    var manifest = libraryService.LoadManifest();
                    manifestMusicMode = (int)manifest.ResolveMusicMode();
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[CustomMusic] Failed to read manifest mode: {ex.Message}");
            }
        }

        public void StartBackgroundSync()
        {
            TryRefreshManifestMode();

            if (!(ModConfig.EnableCustomMusic?.Value ?? true))
            {
                logger.LogInfo("[CustomMusic] Disabled via config (EnableCustomMusic=false).");
                return;
            }

            if ((CustomMusicMode)manifestMusicMode == CustomMusicMode.OriginalOnly)
            {
                logger.LogInfo("[CustomMusic] Disabled via manifest (MusicMode=OriginalOnly).");
                return;
            }

            if (Interlocked.Exchange(ref syncStarted, 1) != 0)
            {
                return;
            }

            syncCts = new CancellationTokenSource();
            var ct = syncCts.Token;

            _ = Task.Run(() => RunBackgroundSync(ct), ct);
        }

        public void Stop()
        {
            try
            {
                syncCts?.Cancel();
                syncCts?.Dispose();
                syncCts = null;
            }
            catch
            {
            }
        }

        private void RunBackgroundSync(CancellationToken ct)
        {
            try
            {
                libraryService.EnsureDirectoriesExist();

                if (!File.Exists(libraryService.ManifestPath))
                {
                    var initialManifest = new CustomMusicManifest
                    {
                        SchemaVersion = 1,
                        CustomMusicOnly = false,
                        MusicMode = CustomMusicMode.Both.ToString(),
                        Tracks = new List<CustomTrackEntry>()
                    };
                    libraryService.SaveManifest(initialManifest);
                }

                var manifest = libraryService.ReconcileManifest();
                var mode = manifest.ResolveMusicMode();
                manifestMusicMode = (int)mode;

                if (mode == CustomMusicMode.OriginalOnly)
                {
                    lock (stateLock)
                    {
                        readyTracks = new List<ReadyTrackInfo>();
                    }

                    logger.LogInfo("[CustomMusic] OriginalOnly mode active in manifest.json — custom tracks skipped.");
                    return;
                }

                var discoveredReady = new List<ReadyTrackInfo>();
                var enabledEntries = manifest.Tracks.Where(t => t != null && t.Enabled).ToList();

                if (enabledEntries.Count == 0)
                {
                    logger.LogInfo($"[CustomMusic] Ready (0 enabled tracks in '{MusicDirectory}').");
                    return;
                }

                logger.LogInfo($"[CustomMusic] Scanning {enabledEntries.Count} track(s) in '{MusicDirectory}'...");

                foreach (var entry in enabledEntries)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var wavPath = libraryService.EnsureConverted(entry, ct);
                        discoveredReady.Add(new ReadyTrackInfo
                        {
                            Id = entry.Id,
                            SourceFileName = entry.SourceFileName,
                            SourceSha256 = entry.SourceSha256,
                            DisplayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                                ? CustomMusicLibraryService.DeriveDisplayName(entry.SourceFileName)
                                : entry.DisplayName,
                            CachedWavPath = wavPath,
                            DurationSeconds = entry.DurationSeconds,
                            Enabled = entry.Enabled
                        });
                    }
                    catch (NotSupportedException notSupEx)
                    {
                        logger.LogWarning(
                            $"[CustomMusic] Skipped '{entry.SourceFileName}': {notSupEx.Message}");
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception trackEx)
                    {
                        logger.LogWarning(
                            $"[CustomMusic] Failed to convert '{entry.SourceFileName}': {trackEx.Message}");
                    }
                }

                lock (stateLock)
                {
                    readyTracks = discoveredReady;
                }

                logger.LogInfo(
                    $"[CustomMusic] {discoveredReady.Count}/{enabledEntries.Count} custom track(s) ready (Mode={mode}).");

                MainThreadDispatcher.Enqueue(() =>
                {
                    try
                    {
                        GetOrCreateCustomTracks();
                    }
                    catch (Exception uiEx)
                    {
                        logger.LogWarning($"[CustomMusic] Main-thread track sync failed: {uiEx.Message}");
                    }
                });
            }
            catch (OperationCanceledException)
            {
                logger.LogInfo("[CustomMusic] Background scan cancelled.");
            }
            catch (Exception ex)
            {
                logger.LogError($"[CustomMusic] Background sync failed: {ex}");
            }
        }

        public bool IsCustomTrack(MusicTrack track)
        {
            if (track == null)
            {
                return false;
            }

            lock (stateLock)
            {
                return customTrackInstanceIds.Contains(track.GetInstanceID());
            }
        }

        public IReadOnlyList<MusicTrack> GetOrCreateCustomTracks()
        {
            if (!IsEnabled)
            {
                return Array.Empty<MusicTrack>();
            }

            List<ReadyTrackInfo> snapshot;
            lock (stateLock)
            {
                snapshot = readyTracks;
            }

            if (snapshot.Count == 0)
            {
                return Array.Empty<MusicTrack>();
            }

            var result = new List<MusicTrack>(snapshot.Count);
            lock (stateLock)
            {
                foreach (var info in snapshot)
                {
                    var entrySnapshot = new CustomTrackEntry
                    {
                        Id = info.Id,
                        SourceFileName = info.SourceFileName,
                        SourceSha256 = info.SourceSha256,
                        DisplayName = info.DisplayName,
                        CachedWavFileName = Path.GetFileName(info.CachedWavPath),
                        DurationSeconds = info.DurationSeconds,
                        Enabled = info.Enabled
                    };

                    if (!recordsById.TryGetValue(info.Id, out var record) || record.Track == null)
                    {
                        var created = CreateMusicTrackScriptableObject(info);
                        if (created == null)
                        {
                            continue;
                        }

                        record = new CustomTrackRecord
                        {
                            Id = info.Id,
                            DisplayName = info.DisplayName,
                            CachedWavPath = info.CachedWavPath,
                            Entry = entrySnapshot,
                            Track = created
                        };

                        var instanceId = created.GetInstanceID();
                        recordsById[info.Id] = record;
                        recordsByInstanceId[instanceId] = record;
                        customTrackInstanceIds.Add(instanceId);
                    }
                    else
                    {
                        if (!string.Equals(record.CachedWavPath, info.CachedWavPath, StringComparison.OrdinalIgnoreCase))
                        {
                            record.ReconvertAttempted = false;
                        }

                        record.DisplayName = info.DisplayName;
                        record.CachedWavPath = info.CachedWavPath;
                        record.Entry = entrySnapshot;
                        record.Track.trackName = info.DisplayName;
                        record.Track.isEnabled = true;
                        record.Track.isInJukebox = true;
                        record.Track.isInRandomPool = true;
                        record.Track.maxStageCompatibility = 999;
                        record.Track.category = MusicCategory.Other;
                        record.Track.intro = null;
                    }

                    result.Add(record.Track);
                }
            }

            return result;
        }

        private MusicTrack CreateMusicTrackScriptableObject(ReadyTrackInfo info)
        {
            try
            {
                var track = ScriptableObject.CreateInstance<MusicTrack>();
                if (track == null)
                {
                    logger.LogWarning($"[CustomMusic] ScriptableObject.CreateInstance<MusicTrack>() returned null for '{info.DisplayName}'.");
                    return null;
                }

                track.hideFlags = HideFlags.DontUnloadUnusedAsset;
                track.name = $"OmniBonk_Custom_{info.Id}";
                track.trackName = info.DisplayName;
                track.isEnabled = true;
                track.isInJukebox = true;
                track.isInRandomPool = true;
                track.maxStageCompatibility = 999;
                track.category = MusicCategory.Other;
                track.intro = null;
                track.loop = null;
                return track;
            }
            catch (Exception ex)
            {
                logger.LogError($"[CustomMusic] Failed to create MusicTrack for '{info.DisplayName}': {ex}");
                return null;
            }
        }

        public void EnsureTrackLoaded(MusicTrack track)
        {
            if (track == null)
            {
                return;
            }

            CustomTrackRecord record;
            lock (stateLock)
            {
                if (!recordsByInstanceId.TryGetValue(track.GetInstanceID(), out record))
                {
                    return;
                }
            }

            if (record.Clip != null
                && record.Track.loop != null
                && string.Equals(record.LoadedWavPath, record.CachedWavPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(record.CachedWavPath) || !File.Exists(record.CachedWavPath))
            {
                CustomTrackEntry entryToConvert;
                bool shouldReconvert = false;
                lock (stateLock)
                {
                    if (!record.ReconvertAttempted && record.Entry != null && !string.IsNullOrWhiteSpace(record.Entry.SourceFileName))
                    {
                        record.ReconvertAttempted = true;
                        entryToConvert = record.Entry;
                        shouldReconvert = true;
                    }
                    else
                    {
                        entryToConvert = null;
                    }
                }

                if (!shouldReconvert)
                {
                    logger.LogWarning($"[CustomMusic] Cached WAV missing for '{record.DisplayName}': {record.CachedWavPath}");
                    return;
                }

                try
                {
                    logger.LogInfo($"[CustomMusic] Cached WAV missing for '{record.DisplayName}', reconverting from source...");
                    var rebuiltPath = libraryService.EnsureConverted(entryToConvert, CancellationToken.None, forceReconvert: false);
                    lock (stateLock)
                    {
                        record.CachedWavPath = rebuiltPath;
                        record.LoadedWavPath = string.Empty;
                    }
                }
                catch (Exception reconvEx)
                {
                    logger.LogWarning($"[CustomMusic] On-demand reconvert failed for '{record.DisplayName}': {reconvEx.Message}");
                    return;
                }

                if (string.IsNullOrWhiteSpace(record.CachedWavPath) || !File.Exists(record.CachedWavPath))
                {
                    logger.LogWarning($"[CustomMusic] Cached WAV still missing after reconvert for '{record.DisplayName}': {record.CachedWavPath}");
                    return;
                }
            }

            try
            {
                var samples = WavAudioCodec.ReadStereoFloatSamples(
                    record.CachedWavPath,
                    out var sampleRate,
                    out var channels);

                var clip = NativeAudioClipLoader.CreateFromPcm(
                    $"OmniBonk_Custom_{record.Id}",
                    samples,
                    channels,
                    sampleRate);

                if (clip == null)
                {
                    return;
                }

                lock (stateLock)
                {
                    record.Clip = clip;
                    record.LoadedWavPath = record.CachedWavPath;
                    retainedClips.Add(clip);
                }

                record.Track.intro = null;
                record.Track.loop = clip;
                var durationSec = (double)samples.Length / (channels * sampleRate);
                logger.LogInfo(
                    $"[CustomMusic] Loaded AudioClip '{record.Track.trackName}' ({sampleRate} Hz, {channels} ch, {durationSec:F1}s).");
            }
            catch (Exception ex)
            {
                logger.LogError($"[CustomMusic] Failed to load WAV '{record.CachedWavPath}': {ex}");
            }
        }

        public void OnUiTrackSelected(MusicTrack track)
        {
            if (track == null)
            {
                selectedCustomTrackId = null;
                return;
            }

            lock (stateLock)
            {
                if (recordsByInstanceId.TryGetValue(track.GetInstanceID(), out var record))
                {
                    selectedCustomTrackId = record.Id;
                    lastPlayedCustomTrackId = record.Id;
                    return;
                }
            }

            selectedCustomTrackId = null;
        }

        public MusicTrack SelectTrackForRun(RunConfig runConfig, MusicTrack vanillaSelected)
        {
            if (!IsEnabled)
            {
                return null;
            }

            var customTracks = GetOrCreateCustomTracks();
            if (customTracks.Count == 0)
            {
                return null;
            }

            if (vanillaSelected != null && IsCustomTrack(vanillaSelected))
            {
                EnsureTrackLoaded(vanillaSelected);
                OnUiTrackSelected(vanillaSelected);
                return vanillaSelected;
            }

            var wantedId = selectedCustomTrackId;
            if (!string.IsNullOrEmpty(wantedId))
            {
                var explicitTrack = FindTrackById(wantedId);
                if (explicitTrack != null)
                {
                    EnsureTrackLoaded(explicitTrack);
                    lastPlayedCustomTrackId = wantedId;
                    return explicitTrack;
                }
            }

            if (!IsCustomMusicOnlyActive)
            {
                return null;
            }

            var picked = PickRandomCustomTrack(customTracks);
            if (picked == null)
            {
                return null;
            }

            EnsureTrackLoaded(picked);
            lock (stateLock)
            {
                if (recordsByInstanceId.TryGetValue(picked.GetInstanceID(), out var pickedRecord))
                {
                    lastPlayedCustomTrackId = pickedRecord.Id;
                }
            }

            return picked;
        }

        private MusicTrack PickRandomCustomTrack(IReadOnlyList<MusicTrack> customTracks)
        {
            if (customTracks.Count == 0)
            {
                return null;
            }

            if (customTracks.Count == 1)
            {
                return customTracks[0];
            }

            lock (stateLock)
            {
                var candidates = new List<MusicTrack>(customTracks.Count);
                for (var i = 0; i < customTracks.Count; i++)
                {
                    var candidate = customTracks[i];
                    if (candidate == null)
                    {
                        continue;
                    }

                    if (recordsByInstanceId.TryGetValue(candidate.GetInstanceID(), out var rec)
                        && string.Equals(rec.Id, lastPlayedCustomTrackId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    candidates.Add(candidate);
                }

                if (candidates.Count == 0)
                {
                    return customTracks[random.Next(customTracks.Count)];
                }

                return candidates[random.Next(candidates.Count)];
            }
        }

        private MusicTrack FindTrackById(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            lock (stateLock)
            {
                if (recordsById.TryGetValue(id, out var record) && record.Track != null)
                {
                    return record.Track;
                }
            }

            return null;
        }

        public void RecordVanillaTrackCount(int count)
        {
            if (count > 0)
            {
                vanillaTrackCount = count;
            }
        }

        public int SanitizeNetworkTrackIndex(int index)
        {
            if (index < 0)
            {
                return 0;
            }

            var cachedVanillaCount = vanillaTrackCount;
            if (cachedVanillaCount > 0 && index >= cachedVanillaCount)
            {
                return 0;
            }

            // Read the static backing field directly to avoid invoking our GetTracks Harmony postfix.
            var liveList = MusicUtility.tracks;
            if (liveList != null)
            {
                if (index >= liveList.Count)
                {
                    return 0;
                }

                var candidate = liveList[index];
                if (candidate == null || IsCustomTrack(candidate))
                {
                    return 0;
                }

                if (cachedVanillaCount <= 0)
                {
                    var countedVanilla = 0;
                    for (var i = 0; i < liveList.Count; i++)
                    {
                        var item = liveList[i];
                        if (item != null && !IsCustomTrack(item))
                        {
                            countedVanilla++;
                        }
                    }

                    if (countedVanilla > 0 && index >= countedVanilla)
                    {
                        return 0;
                    }
                }
            }

            return index;
        }

        public void SwitchTrack(int delta)
        {
            if (!IsEnabled || delta == 0)
            {
                return;
            }

            var controller = MusicController.Instance;
            if (controller == null)
            {
                return;
            }

            var playlist = BuildSwitchPlaylist();
            if (playlist.Count == 0)
            {
                return;
            }

            var currentTrack = controller.currentTrack;
            var currentIndex = -1;
            if (currentTrack != null)
            {
                var currentId = currentTrack.GetInstanceID();
                for (var i = 0; i < playlist.Count; i++)
                {
                    if (playlist[i] != null && playlist[i].GetInstanceID() == currentId)
                    {
                        currentIndex = i;
                        break;
                    }
                }
            }

            var nextIndex = currentIndex < 0
                ? (delta > 0 ? 0 : playlist.Count - 1)
                : ((currentIndex + delta) % playlist.Count + playlist.Count) % playlist.Count;

            var nextTrack = playlist[nextIndex];
            if (nextTrack == null)
            {
                return;
            }

            if (IsCustomTrack(nextTrack))
            {
                EnsureTrackLoaded(nextTrack);
                OnUiTrackSelected(nextTrack);
            }
            else
            {
                selectedCustomTrackId = null;
            }

            try
            {
                controller.PlayMusicTrack(nextTrack);
                if (IsCustomTrack(nextTrack) && controller.musicSource != null)
                {
                    controller.musicSource.loop = true;
                }
            }
            catch (Exception playEx)
            {
                logger.LogWarning($"[CustomMusic] Failed to switch to track '{nextTrack.trackName}': {playEx.Message}");
                return;
            }

            ShowTrackToast(nextTrack.trackName);
        }

        private List<MusicTrack> BuildSwitchPlaylist()
        {
            var playlist = new List<MusicTrack>();
            var seenIds = new HashSet<int>();

            if (!IsCustomMusicOnlyActive)
            {
                var vanillaList = MusicUtility.tracks;
                if (vanillaList != null)
                {
                    for (var i = 0; i < vanillaList.Count; i++)
                    {
                        var vanilla = vanillaList[i];
                        if (vanilla == null || IsCustomTrack(vanilla) || !vanilla.isEnabled)
                        {
                            continue;
                        }

                        if (seenIds.Add(vanilla.GetInstanceID()))
                        {
                            playlist.Add(vanilla);
                        }
                    }
                }
            }

            var customTracks = GetOrCreateCustomTracks();
            for (var i = 0; i < customTracks.Count; i++)
            {
                var custom = customTracks[i];
                if (custom == null)
                {
                    continue;
                }

                if (seenIds.Add(custom.GetInstanceID()))
                {
                    playlist.Add(custom);
                }
            }

            return playlist;
        }

        private void ShowTrackToast(string trackName)
        {
            if (string.IsNullOrWhiteSpace(trackName))
            {
                return;
            }

            try
            {
                if (Plugin.Instance?.NotificationQueueManager == null)
                {
                    return;
                }

                Plugin.StartNotification(
                    ("OmniBonk", "CustomMusicTitle"),
                    ("OmniBonk", "CustomMusicDesc"),
                    new[] { trackName });
            }
            catch (Exception toastEx)
            {
                logger.LogWarning($"[CustomMusic] Failed to show track toast: {toastEx.Message}");
            }
        }
    }
}
