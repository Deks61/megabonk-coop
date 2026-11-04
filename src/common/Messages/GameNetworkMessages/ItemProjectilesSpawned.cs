using OmniBonk.Common.Models;
using MemoryPack;
using System.Collections.Generic;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Damage-free copies of item projectiles for other peers. A client sends to the host, which relays.
    /// ReliableUnordered: carries a list, and each entry is an independent one-shot.
    /// </summary>
    [MemoryPackable]
    public partial class ItemProjectilesSpawned : IGameNetworkMessage
    {
        public List<ItemProjectileSpawn> Spawns { get; set; } = new();
    }

    /// <summary>The values <c>ItemProjectile.Set</c> computed on the sender.</summary>
    [MemoryPackable]
    public partial class ItemProjectileSpawn
    {
        /// <summary><see cref="ItemProjectileKind"/>.</summary>
        public byte Kind { get; set; }

        public uint OwnerId { get; set; }

        public QuantizedVector3 Position { get; set; } = new();

        /// <summary>Plain floats: position quantization is scaled to the world, not to a unit vector.</summary>
        public float DirectionX { get; set; }

        public float DirectionY { get; set; }

        public float DirectionZ { get; set; }

        public float Speed { get; set; }

        /// <summary>Seconds left when sent.</summary>
        public float Lifetime { get; set; }

        public float UpTime { get; set; }

        public float Range { get; set; }

        public int ProjectileIndex { get; set; }

        public int ProjectileCount { get; set; }

        /// <summary>Also keys the hit effect.</summary>
        public string DamageSource { get; set; } = "";
    }

    /// <summary>Which <c>PoolManager</c> pool the projectile came from. Append-only.</summary>
    public enum ItemProjectileKind : byte
    {
        AngrySoul = 0,
        Orb = 1,
        Ghost = 2,
    }
}
