using System.Collections.Generic;
using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>Sent whole (host included) so every message is a full correction.</summary>
    [MemoryPackable]
    public partial class LobbyReadyState : IGameNetworkMessage
    {
        public List<LobbyReadyEntry> Entries { get; set; } = new();
    }

    /// <summary>Not a <c>Player</c> field; see <see cref="LobbyReadyChanged"/>.</summary>
    [MemoryPackable]
    public partial class LobbyReadyEntry
    {
        public uint ConnectionId { get; set; }

        public bool IsReady { get; set; }
    }
}
