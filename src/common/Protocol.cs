namespace OmniBonk.Common
{
    /// <summary>Published as Steam lobby metadata so incompatible lobbies are filtered before connecting (P1-3).</summary>
    public static class Protocol
    {
        /// <summary>Not the plugin version. Bump when any <c>Messages/</c> layout changes: MemoryPack is positional,
        /// so mismatches corrupt silently. 1 = OmniBonk 1.0.0 (union tags up to 90); older notes count pre-release builds.</summary>
        public const int Version = 1;

        /// <summary>Prefixed: lobby data is a flat namespace shared with the base game.</summary>
        public const string VersionKey = "omnibonk_protocol";

        /// <summary>Absent version means incompatible (a pre-gate build), never compatible-by-default.</summary>
        public static bool IsCompatible(string? publishedVersion) =>
            int.TryParse(publishedVersion, out var version) && version == Version;
    }
}
