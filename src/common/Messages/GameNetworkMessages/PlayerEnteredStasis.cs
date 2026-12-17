using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class PlayerEnteredStasis : IGameNetworkMessage
    {
        public uint ConnectionId { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public int TimeoutSeconds { get; set; }
    }
}
