using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class StageTimerSync : IGameNetworkMessage
    {
        public uint StageRoundId { get; set; }
        public float StageTimer { get; set; }
        public float RunTimer { get; set; }
        public float FinalSwarmTimer { get; set; }
        public float DifficultyTimer { get; set; }
        public float CryptTimer { get; set; }
        public bool IsDungeonTimerStarted { get; set; }
    }
}
