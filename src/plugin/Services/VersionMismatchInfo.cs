namespace OmniBonk.Services
{
    public sealed class VersionMismatchInfo
    {
        public bool HasModVersionMismatch { get; }
        public bool HasGameVersionMismatch { get; }
        public string LocalModVersion { get; }
        public string HostModVersion { get; }
        public string LocalGameVersion { get; }
        public string HostGameVersion { get; }
        public string RejoinCode { get; }

        public VersionMismatchInfo(
            bool hasModVersionMismatch,
            bool hasGameVersionMismatch,
            string localModVersion,
            string hostModVersion,
            string localGameVersion,
            string hostGameVersion,
            string rejoinCode)
        {
            HasModVersionMismatch = hasModVersionMismatch;
            HasGameVersionMismatch = hasGameVersionMismatch;
            LocalModVersion = string.IsNullOrWhiteSpace(localModVersion) ? "неизвестно" : localModVersion.Trim();
            HostModVersion = string.IsNullOrWhiteSpace(hostModVersion) ? "неизвестно" : hostModVersion.Trim();
            LocalGameVersion = string.IsNullOrWhiteSpace(localGameVersion) ? "неизвестно" : localGameVersion.Trim();
            HostGameVersion = string.IsNullOrWhiteSpace(hostGameVersion) ? "неизвестно" : hostGameVersion.Trim();
            RejoinCode = string.IsNullOrWhiteSpace(rejoinCode) ? string.Empty : rejoinCode.Trim().ToUpperInvariant();
        }
    }
}
