using System;

namespace OmniBonk.Services
{
    public enum NetplayConnectState
    {
        Idle,

        Connecting,

        /// <summary>Quickplay only.</summary>
        WaitingForMatch,

        Ready,

        Failed,
    }

    public interface INetplaySessionService
    {
        NetplayConnectState State { get; }

        string StatusMessage { get; }

        bool IsBusy { get; }

        /// <summary>The room code arrives on <c>Plugin.Instance.Mode</c>.</summary>
        void Host();

        void Join(string code);

        void Quickplay();

        /// <summary>Safe when idle.</summary>
        void Cancel();

        /// <summary>Raised on the main thread.</summary>
        event Action StateChanged;
    }
}
