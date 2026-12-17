using System.Collections.Generic;
using MemoryPack;
using OmniBonk.Common.Models;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class PlayerProgressCheckpoint : IGameNetworkMessage
    {
        public uint ConnectionId { get; set; }
        public int Level { get; set; }
        public int Xp { get; set; }
        public float LeftOverXp { get; set; }
        public int Gold { get; set; }
        public uint Character { get; set; }
        public string Skin { get; set; } = string.Empty;
        public uint Hat { get; set; }
        public List<WeaponCheckpointEntry> Weapons { get; set; } = new List<WeaponCheckpointEntry>();
        public List<TomeCheckpointEntry> Tomes { get; set; } = new List<TomeCheckpointEntry>();
        public List<ItemCheckpointEntry> Items { get; set; } = new List<ItemCheckpointEntry>();
        public int StageIndex { get; set; }
        public int EndlessTransitions { get; set; }
        public int EndlessCompletedLoops { get; set; }
    }
}
