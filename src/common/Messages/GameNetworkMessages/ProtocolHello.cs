using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// P1-3: matchmaker-path handshake (Steam uses lobby metadata). Silence blocks Start; nobody is disconnected.
    /// ReliableOrdered: carries a string.
    /// </summary>
    [MemoryPackable]
    public partial class ProtocolHello : IGameNetworkMessage
    {
        public uint ConnectionId { get; set; }

        /// <summary>The only field that is compared.</summary>
        public int ProtocolVersion { get; set; }

        /// <summary>Display only.</summary>
        public string ModVersion { get; set; } = string.Empty;

        public string GameVersion { get; set; } = string.Empty;
    }
}
