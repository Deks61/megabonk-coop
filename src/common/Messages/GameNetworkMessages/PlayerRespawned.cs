using OmniBonk.Common.Models;
using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class PlayerRespawned : IGameNetworkMessage
    {
        public uint OwnerId { get; set; }
        public QuantizedVector3 Position { get; set; }
        public bool IsBuyback { get; set; }
        public int BuybackCost { get; set; }
    }
}
