using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>The stamp is host-assigned, never client-predicted; a client cannot report until it has one.</summary>
    [MemoryPackable]
    public partial class ReadinessRoundStarted : IGameNetworkMessage
    {
        /// <summary>Zero is "no round".</summary>
        public uint SessionId { get; set; }

        /// <summary>1-based. Zero is "no round".</summary>
        public uint RoundId { get; set; }
    }
}
