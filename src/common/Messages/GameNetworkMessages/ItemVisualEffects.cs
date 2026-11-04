using MemoryPack;
using System.Collections.Generic;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// OB-62: item visuals replayed on every other peer, visual only. A client sends to the host, which relays.
    /// ReliableUnordered: carries a list, and each entry is a one-shot.
    /// </summary>
    [MemoryPackable]
    public partial class ItemVisualEffects : IGameNetworkMessage
    {
        /// <summary>For the host's relay.</summary>
        public uint SenderId { get; set; }

        /// <summary>Indexed by <see cref="ItemVisualEntry.Source"/>.</summary>
        public List<string> Sources { get; set; } = new();

        public List<ItemVisualEntry> Entries { get; set; } = new();
    }

    /// <summary>Field meanings depend on <see cref="Kind"/>.</summary>
    [MemoryPackable]
    public partial class ItemVisualEntry
    {
        /// <summary>The <c>ItemVisualKind</c> in the plugin.</summary>
        public byte Kind { get; set; }

        /// <summary>A pool, a player effect, or hit spark flags, by kind.</summary>
        public byte Sub { get; set; }

        public ushort Source { get; set; }

        public uint Owner { get; set; }

        /// <summary>A rocket's id on the sender.</summary>
        public uint Id { get; set; }

        /// <summary>A rocket's target enemy id, 0 for none.</summary>
        public uint Target { get; set; }

        /// <summary>World-quantized.</summary>
        public short Px { get; set; }

        public short Py { get; set; }

        public short Pz { get; set; }

        /// <summary>Rotation as a quaternion, each component x127; a direction in X..Z for sparks and mirrors.</summary>
        public sbyte Qx { get; set; }

        public sbyte Qy { get; set; }

        public sbyte Qz { get; set; }

        public sbyte Qw { get; set; }

        /// <summary>Local scale, or a single size in <see cref="Sx"/>.</summary>
        public float Sx { get; set; }

        public float Sy { get; set; }

        public float Sz { get; set; }
    }
}
