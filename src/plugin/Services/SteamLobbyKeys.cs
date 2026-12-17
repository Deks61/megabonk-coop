namespace OmniBonk.Services
{
    /// <summary>Prefixed: the namespace is shared with the game. The protocol key is <c>Common.Protocol.VersionKey</c>.</summary>
    public static class SteamLobbyKeys
    {
        public const string Code = "mt_code";

        public const string HostName = "mt_host";

        /// <summary>Valve's key for friend-list Join Game; must not be prefixed.</summary>
        public const string RichPresenceConnect = "connect";

        /// <summary>Per-member readiness, replacing union tags 73 and 74.</summary>
        public const string MemberReady = "ready";

        /// <summary>Per-member <c>ConnectionId</c> (decimal): maps roster ids to Steam ids without a wire change.</summary>
        public const string MemberConnectionId = "mt_cid";

        /// <summary>"1" once the host's listen socket is open.</summary>
        public const string ServerReady = "mt_ready";

        public const string SharedExperience = "mt_sharedxp";

        /// <summary>Absent means a Steam lobby bridging a matchmaker room. No fallback between transports.</summary>
        public const string Transport = "mt_transport";

        public const string TransportSteam = "steam";

        /// <summary>Run seed; there is no <c>MatchInfo</c> on the Steam session path.</summary>
        public const string Seed = "mt_seed";

        /// <summary>Matchmaker room code, distinct from <see cref="Code"/>. Bridge-period only.</summary>
        public const string MatchmakerCode = "mt_mm_code";

        /// <summary>"1" while the host is inside an active run so Steam lobby stays joinable for stasis rejoin.</summary>
        public const string InRun = "mt_in_run";
    }
}
