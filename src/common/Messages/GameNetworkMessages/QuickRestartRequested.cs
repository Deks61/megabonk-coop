using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class QuickRestartRequested : IGameNetworkMessage
    {
        public int NewSeed { get; set; }
        public int MapData { get; set; }
        public string StageData { get; set; } = string.Empty;
        public int MapTierIndex { get; set; }
        public int MusicTrackIndex { get; set; }
        public string ChallengeName { get; set; } = string.Empty;
        public bool EndlessRun { get; set; }
    }
}
