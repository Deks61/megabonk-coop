using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Do not merge with <c>ClientReadyStamped</c> (level loaded); conflating them hangs the lobby.
    /// Not a <c>Player</c> field: MemoryPack is positional.
    /// </summary>
    [MemoryPackable]
    public partial class LobbyReadyChanged : IGameNetworkMessage
    {
        public uint ConnectionId { get; set; }

        public bool IsReady { get; set; }
    }
}
