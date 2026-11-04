using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Duo Shrines (docs/netplay/20): ChargeShrine has no player count, so the host computes the multiplier for every peer.
    /// ReliableOrdered though superseded: it must land after the StartingChargingShrine whose replayed OnTriggerEnter resets the required time.
    /// </summary>
    [MemoryPackable]
    public partial class ShrineChargersChanged : IGameNetworkMessage
    {
        public uint ShrineNetplayId { get; set; }

        /// <summary>Uncapped, for logs; the cap is in <see cref="SpeedMultiplier"/>.</summary>
        public byte ChargerCount { get; set; }

        public float SpeedMultiplier { get; set; }
    }
}
