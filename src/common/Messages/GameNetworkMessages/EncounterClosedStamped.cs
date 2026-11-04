using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// SE-5. New type, not new fields on <see cref="EncounterClosed"/> (tag 65): MemoryPack is positional. Tag 65 is still handled.
    /// </summary>
    [MemoryPackable]
    public partial class EncounterClosedStamped : IGameNetworkMessage
    {
        public uint OwnerId { get; set; }

        /// <summary>0 until learned from a release.</summary>
        public uint SessionId { get; set; }

        public uint RoundId { get; set; }
    }
}
