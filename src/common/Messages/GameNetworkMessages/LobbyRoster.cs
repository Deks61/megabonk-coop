using MemoryPack;
using System.Collections.Generic;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>ReliableOrdered (carries strings). Resent periodically for late joiners.</summary>
    [MemoryPackable]
    public partial class LobbyRoster : IGameNetworkMessage
    {
        public List<LobbyRosterEntry> Entries { get; set; } = new();
    }

    [MemoryPackable]
    public partial class LobbyRosterEntry
    {
        public uint ConnectionId { get; set; }
        public string Name { get; set; }
    }
}
