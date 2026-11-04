using OmniBonk.Common.Models;
using MemoryPack;

namespace OmniBonk.Common.Messages
{
    /// <summary>
    /// Per-frame half of the player stream. A new message, not a trimmed <see cref="Player"/>: MemoryPack is positional.
    /// Applying it must not touch identity or readiness. <c>Hp</c>/<c>Shield</c> stay <c>uint</c>: late game exceeds 65535.
    /// </summary>
    [MemoryPackable]
    public partial class PlayersStateUpdate : IGameNetworkMessage
    {
        public ICollection<PlayerState> States { get; set; } = new List<PlayerState>();
    }

    /// <summary><c>MaxHp</c>/<c>MaxShield</c> ride the full record instead.</summary>
    [MemoryPackable]
    public partial class PlayerState
    {
        public uint ConnectionId { get; set; }
        public QuantizedVector3 Position { get; set; } = new();
        public AnimatorState AnimatorState { get; set; } = new();
        public MovementState MovementState { get; set; } = new();
        public uint Hp { get; set; }
        public uint Shield { get; set; }
    }
}
