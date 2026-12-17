using MemoryPack;
using OmniBonk.Common.Models;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial record WorldPingPlaced : IGameNetworkMessage
    {
        public uint SenderId { get; set; }
        public uint PingSequence { get; set; }
        public WorldPingKind Kind { get; set; }
        public WorldPingTargetSource TargetSource { get; set; }
        public QuantizedVector3 Position { get; set; } = new();
        public uint? TargetNetplayId { get; set; }
        public string Label { get; set; } = string.Empty;
        public bool IsFromGhost { get; set; }
    }
}
