using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class PlayerStealthChanged : IGameNetworkMessage
    {
        public uint OwnerId { get; set; }
        public bool IsStealthed { get; set; }
    }
}
