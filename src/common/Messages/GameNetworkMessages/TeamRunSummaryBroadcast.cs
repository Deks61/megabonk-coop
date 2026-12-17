using System;
using System.Collections.Generic;
using MemoryPack;
using OmniBonk.Common.Stats;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    [MemoryPackable]
    public partial class TeamRunSummaryBroadcast : IGameNetworkMessage
    {
        public double RunDurationSeconds { get; set; }
        public bool IsVictory { get; set; }
        public uint MvpConnectionId { get; set; }
        public List<TeamPlayerRunSummaryRow> Rows { get; set; } = new List<TeamPlayerRunSummaryRow>();
    }
}
