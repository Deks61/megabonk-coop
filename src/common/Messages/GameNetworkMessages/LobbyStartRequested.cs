using MemoryPack;

namespace OmniBonk.Common.Messages.GameNetworkMessages
{
    /// <summary>Advance to character selection. No payload: the host has already validated readiness.</summary>
    [MemoryPackable]
    public partial class LobbyStartRequested : IGameNetworkMessage
    {
    }
}
