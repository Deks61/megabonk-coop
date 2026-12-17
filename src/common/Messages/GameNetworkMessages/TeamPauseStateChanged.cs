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
    }
}
