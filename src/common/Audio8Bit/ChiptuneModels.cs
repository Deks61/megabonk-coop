using System.Collections.Generic;

namespace OmniBonk.Common.Audio8Bit
{
    public sealed class CustomMusicManifest
    {
        public int SchemaVersion { get; set; } = 1;

        public bool CustomMusicOnly { get; set; }

        public List<CustomTrackEntry> Tracks { get; set; } = new List<CustomTrackEntry>();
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
