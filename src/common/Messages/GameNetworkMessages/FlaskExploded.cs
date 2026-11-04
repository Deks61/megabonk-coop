using OmniBonk.Common.Models;
using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Clients draw the host's flask explosions only; their own copy would explode on every local collision.
    /// ReliableUnordered: a one-shot. A copy already removed draws nothing.
    /// </summary>
    [MemoryPackable]
    public partial class FlaskExploded : IGameNetworkMessage
    {
        /// <summary>As in <c>SpawnedProjectile.Id</c>.</summary>
        public uint ProjectileId { get; set; }

        public QuantizedVector3 Position { get; set; } = new();

        /// <summary>Default size times attack size, as <c>ExplodeFlask</c> set it.</summary>
        public float ScaleX { get; set; }

        public float ScaleY { get; set; }

        public float ScaleZ { get; set; }
    }
}
