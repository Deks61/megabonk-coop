using System.Collections.Generic;
using MemoryPack;
using OmniBonk.Common.Models;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class PlayerRejoinedFromStasis : IGameNetworkMessage
    {
        public uint ConnectionId { get; set; }
        public uint PreviousConnectionId { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public int MapData { get; set; }
        public string StageData { get; set; } = string.Empty;
        public int MapTierIndex { get; set; }
        public int MusicTrackIndex { get; set; }
        public string ChallengeName { get; set; } = string.Empty;
        public int Seed { get; set; }
        public int StageIndex { get; set; }
        public float StageTimer { get; set; }
        public float RunTimer { get; set; }
        public float FinalSwarmTimer { get; set; }
        public float DifficultyTimer { get; set; }
        public float CryptTimer { get; set; }
        public bool IsDungeonTimerStarted { get; set; }
        public bool EnabledSharedExperience { get; set; }
        public bool EndlessActive { get; set; }
        public int EndlessTransitions { get; set; }
        public int EndlessCompletedLoops { get; set; }
        public List<Player> RosterPlayers { get; set; } = new List<Player>();
        public PlayerProgressCheckpoint Checkpoint { get; set; } = new PlayerProgressCheckpoint();
        public QuantizedVector3 SpawnPosition { get; set; } = new QuantizedVector3();
    }
}
