namespace OmniBonk.Common
{
    /// <summary>Published as Steam lobby metadata so incompatible lobbies are filtered before connecting (P1-3).</summary>
    public static class Protocol
    {
        /// <summary>Not the plugin version. Bump when any <c>Messages/</c> layout changes: MemoryPack is positional,
        /// so mismatches corrupt silently. 4 = OmniBonk 1.7.0+ (union tag 100 BuybackRequest, extended PlayerRespawned,
        /// TeamPauseStateChanged, SpawnedObject.Specific); 3 = OmniBonk 1.1.0+ (union tags up to 99, ProtocolHello.GameVersion, Introduced.ReconnectToken);
        /// 2 = OmniBonk 1.0.2 (union tags up to 92); 1 = OmniBonk 1.0.0 (union tags up to 90).</summary>
        public const int Version = 4;

        /// <summary>Prefixed: lobby data is a flat namespace shared with the base game.</summary>
        public const string VersionKey = "omnibonk_protocol";

        /// <summary>Published mod version metadata key.</summary>
        public const string ModVersionKey = "omnibonk_mod_ver";

        /// <summary>Published base game version metadata key.</summary>
        public const string GameVersionKey = "omnibonk_game_ver";

        /// <summary>Absent version means incompatible (a pre-gate build), never compatible-by-default.</summary>
        public static bool IsCompatible(string? publishedVersion) =>
            int.TryParse(publishedVersion, out var version) && version == Version;
    }
}
