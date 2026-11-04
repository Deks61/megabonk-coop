using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// OB-9: HP rescaled after <see cref="SpawnedEnemy"/> went out (<c>SetSwarmMultiplierHp</c> is the common point).
    /// Separate message: MemoryPack is positional, so a new field would break the wire.
    /// </summary>
    [MemoryPackable]
    public partial class EnemyMaxHpScaled : IGameNetworkMessage
    {
        public uint Id { get; set; }

        /// <summary>Current equals max on a fresh enemy.</summary>
        public float Hp { get; set; }
    }
}
