using OmniBonk.Common.Messages;

namespace OmniBonk.Services
{
    /// <summary>Peers are game <c>ConnectionId</c>s, never transport handles: mixing id spaces is silent (P1-1).
    /// Sends return void, so implementations log failures themselves.</summary>
    public interface INetTransport
    {
        /// <summary>Host only.</summary>
        void SendToAllClients<T>(T data, NetDelivery delivery) where T : IGameNetworkMessage;

        /// <summary>Host only, pre-serialized. Always supply <paramref name="messageTypeName"/> for the bandwidth counters.</summary>
        void SendToAllClients(byte[] data, NetDelivery delivery, string messageTypeName = null);

        /// <summary>Null delivery defaults to ReliableSequenced (newest only); pass one explicitly for one-shots.</summary>
        void SendToHost<T>(T data, NetDelivery? delivery = null) where T : IGameNetworkMessage;

        void SendToClient<T>(uint connectionId, T data) where T : IGameNetworkMessage;

        /// <summary><paramref name="excludedConnectionId"/> is the originating player, not the arrival peer.</summary>
        void SendToAllClientsExcept<T>(uint excludedConnectionId, T data) where T : IGameNetworkMessage;

        /// <summary>RTT in ms, or -1 when unknown.</summary>
        int GetLatency(uint connectionId);

        /// <summary>Free-form link summary for the bandwidth report.</summary>
        string DescribeLink(uint connectionId);

        /// <summary>Null until the role is decided.</summary>
        bool? IsHost();

        /// <summary>Host only; false on a client. Read by the map-confirm gate.</summary>
        bool AreAllPeersReady();

        /// <summary>Host only; zero on a client.</summary>
        int GetCurrentReadyPeersCount();

        bool IsHandlingConnection();

        /// <summary>On the contract because readiness gates on it; asking the wrong transport fails silently.</summary>
        bool HasAllPeersConnected();
    }
}
