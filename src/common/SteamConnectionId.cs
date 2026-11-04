namespace OmniBonk.Common
{
    /// <summary>
    /// Low 32 bits of the SteamID64: collision-free and identical on every machine.
    /// <b>Wire contract:</b> changing the derivation requires bumping <see cref="Protocol.Version"/>.
    /// </summary>
    public static class SteamConnectionId
    {
        /// <summary>Returns 0 (meaning "no id") for an invalid SteamID; callers must check.</summary>
        public static uint FromSteamId(ulong steamId)
        {
            if (steamId == 0UL)
            {
                return 0U;
            }

            return (uint)(steamId & 0xFFFFFFFFUL);
        }
    }
}
