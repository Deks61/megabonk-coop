using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>
    /// Every peer applies the host's settings, never its own. Sent just before <c>RunStarted</c> on the same ReliableOrdered channel.
    /// <b>Positional on the wire:</b> a new field must bump <see cref="Protocol.Version"/>.
    /// </summary>
    [MemoryPackable]
    public partial class LobbySettings : IGameNetworkMessage
    {
        /// <summary>Lifts the game's 80-projectile ceiling on a zero-interval volley.</summary>
        public bool NoProjectileCap { get; set; }

        /// <summary>docs/netplay/18.</summary>
        public bool EndlessEnabled { get; set; }

        /// <summary>Pause and shared XP.</summary>
        public bool SharedExperience { get; set; }

        public bool NoEnemyCap { get; set; }

        public bool SkipChestAnimation { get; set; }

        /// <summary>A second player speeds a charge shrine up; a third adds nothing.</summary>
        public bool ShrineDuoBoost { get; set; }
    }
}
