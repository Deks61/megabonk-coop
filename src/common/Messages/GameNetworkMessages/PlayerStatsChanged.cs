using System.Collections.Generic;
using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// OB-1: <c>PlayerStats.GetStat</c> is static and reads the observer's, so peers need the owner's stats.
    /// A dictionary, not fields: MemoryPack is positional, so new fields break the wire; new keys do not.
    /// </summary>
    [MemoryPackable]
    public partial class PlayerStatsChanged : IGameNetworkMessage
    {
        public uint OwnerId { get; set; }

        /// <summary>Keyed by <c>EStat</c> as int. An absent key means unknown, not zero.</summary>
        public Dictionary<int, float> Stats { get; set; } = new();
    }
}
