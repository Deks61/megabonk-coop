using MemoryPack;
using System.Collections.Generic;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// OB-60: a client draws exactly the host's weapon hit sparks, since it skips the hit paths of what it receives.
    /// Entry i: Weapons[i], Flags[i], Positions/Directions 3i..3i+2. ReliableUnordered: carries a list, nothing supersedes it.
    /// </summary>
    [MemoryPackable]
    public partial class EnemyHitEffects : IGameNetworkMessage
    {
        /// <summary>The call passed the weapon attack's <c>prefabHit</c>, not null.</summary>
        public const byte WEAPON_PREFAB = 1;

        public const byte USE_SFX = 2;

        /// <summary><c>EWeapon</c>.</summary>
        public List<short> Weapons { get; set; } = new();

        public List<byte> Flags { get; set; } = new();

        public List<short> Positions { get; set; } = new();

        /// <summary>Each component x127; may be zero.</summary>
        public List<sbyte> Directions { get; set; } = new();

        public void Clear()
        {
            Weapons.Clear();
            Flags.Clear();
            Positions.Clear();
            Directions.Clear();
        }

        public bool IsWellFormed()
        {
            var count = Weapons?.Count ?? -1;
            return count >= 0
                && Flags?.Count == count
                && Positions?.Count == count * 3
                && Directions?.Count == count * 3;
        }
    }
}
