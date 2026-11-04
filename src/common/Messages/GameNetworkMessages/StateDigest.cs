using System.Collections.Generic;
using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Clients diff and log, never correct. Off by default; enable only when all peers run the same build.
    /// Reliable only: carries a dictionary.
    /// </summary>
    [MemoryPackable]
    public partial class StateDigest : IGameNetworkMessage
    {
        public uint Sequence { get; set; }

        public int TrackedEnemies { get; set; }

        /// <summary>OB-5: merges alias two ids to one object.</summary>
        public int TrackedPickups { get; set; }

        /// <summary>A mismatch here is OB-21's phase slip.</summary>
        public uint BarrierSessionId { get; set; }

        public uint BarrierRoundId { get; set; }

        public int PlayerLevel { get; set; }

        /// <summary>OB-12: numUsed per row, by debug name.</summary>
        public Dictionary<string, int> InteractablesUsed { get; set; } = new Dictionary<string, int>();
    }
}
