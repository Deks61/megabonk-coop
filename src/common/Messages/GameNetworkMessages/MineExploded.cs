using OmniBonk.Common.Models;
using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// OB-58: clients draw only the host's mine explosions; <c>ProjectileDone</c> cannot tell a timeout from an explosion.
    /// Self-contained, so the client's copy need not exist. ReliableUnordered: a one-shot.
    /// </summary>
    [MemoryPackable]
    public partial class MineExploded : IGameNetworkMessage
    {
        public QuantizedVector3 Position { get; set; } = new();

        /// <summary>The mine's <c>projectileRadius</c>, applied by <c>Explode</c> as uniform scale.</summary>
        public float Scale { get; set; }
    }
}
