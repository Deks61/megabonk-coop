using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Sent one transition ahead so a client has it before its own portal fires. Reliable, ordered after <c>RunStarted</c>.
    /// <see cref="Room"/> values are wire format: never renumber <c>EndlessRoom</c>.
    /// </summary>
    [MemoryPackable]
    public partial class EndlessNextRoom : IGameNetworkMessage
    {
        public int Sequence { get; set; }
        public int Room { get; set; }
    }
}
