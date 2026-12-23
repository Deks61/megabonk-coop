using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class BuybackRequest : IGameNetworkMessage
    {
        public uint PlayerId { get; set; }
        public int Cost { get; set; }
        public int Level { get; set; }
        public int TotalItems { get; set; }
    }
}
