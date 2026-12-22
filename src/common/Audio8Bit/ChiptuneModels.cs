using System;
using System.Collections.Generic;

namespace OmniBonk.Common.Audio8Bit
{
    public enum CustomMusicMode
    {
        OriginalOnly,
        CustomOnly,
        Both
    }

    public sealed class CustomMusicManifest
    {
        public int SchemaVersion { get; set; } = 1;

        public bool CustomMusicOnly { get; set; }

        public string? MusicMode { get; set; }

        public bool? ShuffleTracks { get; set; }

        public List<CustomTrackEntry> Tracks { get; set; } = new List<CustomTrackEntry>();

        public bool ResolveShuffleTracks(bool fallback = true) => ShuffleTracks ?? fallback;

        public CustomMusicMode ResolveMusicMode()
        {
            if (!string.IsNullOrWhiteSpace(MusicMode)
                && Enum.TryParse<CustomMusicMode>(MusicMode.Trim(), ignoreCase: true, out var parsed)
                && Enum.IsDefined(typeof(CustomMusicMode), parsed))
            {
                return parsed;
            }

            return CustomMusicOnly ? CustomMusicMode.CustomOnly : CustomMusicMode.Both;
        }

        public void SetMusicMode(CustomMusicMode mode)
        {
            MusicMode = mode.ToString();
            CustomMusicOnly = mode == CustomMusicMode.CustomOnly;
        }
    }

    public sealed class CustomTrackEntry
    {
        public string Id { get; set; } = string.Empty;

        public string SourceFileName { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public string SourceSha256 { get; set; } = string.Empty;

        public string CachedWavFileName { get; set; } = string.Empty;

        public double DurationSeconds { get; set; }

        public bool Enabled { get; set; } = true;
    }
}
