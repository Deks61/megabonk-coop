using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Replaces <see cref="ClientInGameReady"/> (tag 1). Carries <see cref="ConnectionId"/>: the relay path has no trusted sender identity.
    /// New type, not new fields on tag 1: MemoryPack is positional.
    /// </summary>
    [MemoryPackable]
    public partial class ClientReadyStamped : IGameNetworkMessage
    {
        public uint ConnectionId { get; set; }

        public uint SessionId { get; set; }

        public uint RoundId { get; set; }
    }
}
