using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class TeamPauseStateChanged : IGameNetworkMessage
    {
        public bool IsPaused { get; set; }
        public uint TriggeredById { get; set; }
        public string TriggeredByName { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public uint[] VotedConnectionIds { get; set; } = System.Array.Empty<uint>();
        public int RequiredVoters { get; set; }
    }
}
