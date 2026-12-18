using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using BepInEx.Logging;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Discord;
using OmniBonk.Configuration;
using OmniBonk.Extensions;
using System;
using System.Diagnostics;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OmniBonk.Services
{
    public sealed record DiscordPresenceSnapshot(
        bool Enabled,
        string ApplicationId,
        string Details,
        string State,
        long? StartTimestampUnix,
        int? PartySize,
        int? PartyMax,
        string PartyId,
        string ButtonLabel,
        string ButtonUrl);

    public interface IDiscordRichPresenceService : IDisposable
    {
        void Start();
        void Stop();
        void PushPresence(DiscordPresenceSnapshot snapshot);
        void RefreshFromMainThread();
    }

    internal sealed class DiscordRichPresenceService : IDiscordRichPresenceService
    {
        private const int MinUpdateIntervalMs = 5000;
        private const int MaxBackoffMs = 30000;
        private const int InitialBackoffMs = 2000;
        private const int PipeConnectTimeoutMs = 150;

        private readonly ManualLogSource logger;
        private readonly int processId;
        private readonly object stateLock = new();
        private readonly SemaphoreSlim wakeSignal = new(0, 1);

        private CancellationTokenSource cts;
        private Task workerTask;
        private DiscordPresenceSnapshot latestSnapshot;
        private bool started;
        private bool disposed;
        private long? activeRunStartUnix;

        public DiscordRichPresenceService(ManualLogSource logger)
        {
            this.logger = logger;
            processId = Process.GetCurrentProcess().Id;
        }

        public void Start()
        {
            lock (stateLock)
            {
                if (started || disposed)
                {
                    return;
                }

                started = true;
                cts = new CancellationTokenSource();
                var token = cts.Token;
                workerTask = Task.Run(() => RunIpcLoopAsync(token), token);
            }

            RefreshFromMainThread();
        }

        public void Stop()
        {
            CancellationTokenSource toCancel;
            lock (stateLock)
            {
                if (!started)
                {
                    return;
                }

                started = false;
                toCancel = cts;
                cts = null;
            }

            try
            {
                toCancel?.Cancel();
            }
            catch
            {
            }

            SignalWorker();

            try
            {
                workerTask?.Wait(500);
            }
            catch
            {
            }

            try
            {
                toCancel?.Dispose();
            }
            catch
            {
            }

            workerTask = null;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            Stop();
            wakeSignal.Dispose();
        }

        public void PushPresence(DiscordPresenceSnapshot snapshot)
        {
            if (snapshot == null || disposed)
            {
                return;
            }

            var changed = false;
            lock (stateLock)
            {
                if (!Equals(latestSnapshot, snapshot))
                {
                    latestSnapshot = snapshot;
                    changed = true;
                }
            }

            if (changed)
            {
                SignalWorker();
            }
        }

        public void RefreshFromMainThread()
        {
            if (disposed)
            {
                return;
            }

            try
            {
                var enabled = ModConfig.EnableDiscordRichPresence?.Value ?? false;
                var appId = ModConfig.DiscordApplicationId?.Value?.Trim() ?? string.Empty;
                if (!enabled || string.IsNullOrWhiteSpace(appId))
                {
                    activeRunStartUnix = null;
                    PushPresence(new DiscordPresenceSnapshot(
                        Enabled: false,
                        ApplicationId: string.Empty,
                        Details: string.Empty,
                        State: string.Empty,
                        StartTimestampUnix: null,
                        PartySize: null,
                        PartyMax: null,
                        PartyId: string.Empty,
                        ButtonLabel: string.Empty,
                        ButtonUrl: string.Empty));
                    return;
                }

                var services = Plugin.Services;
                var sync = services?.GetService<ISynchronizationService>();
                var playerManager = services?.GetService<IPlayerManagerService>();
                var stasis = services?.GetService<IPlayerStasisService>();
                var endless = services?.GetService<IEndlessRunService>();
                var lobbyView = services?.GetService<ILobbyViewService>();
                var steamLobby = services?.GetService<ISteamLobbyService>();

                var inNetplayRun = sync != null
                    && sync.HasNetplaySessionInitialized()
                    && GameManager.Instance != null
                    && GameManager.Instance.player != null;

                if (inNetplayRun)
                {
                    var runTimer = Math.Max(0f, MyTime.runTimer);
                    if (!activeRunStartUnix.HasValue || runTimer < 2f)
                    {
                        activeRunStartUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)runTimer;
                    }

                    var lobbyCode = !string.IsNullOrWhiteSpace(steamLobby?.LobbyCode)
                        ? steamLobby.LobbyCode
                        : (Plugin.Instance?.Mode?.RoomCode ?? string.Empty);

                    var allPlayers = playerManager?.GetAllPlayers().ToList();
                    var activeCount = 0;
                    if (allPlayers != null)
                    {
                        for (var i = 0; i < allPlayers.Count; i++)
                        {
                            var p = allPlayers[i];
                            if (p != null && (stasis == null || !stasis.IsInStasis(p.ConnectionId)))
                            {
                                activeCount++;
                            }
                        }
                    }

                    if (activeCount < 1)
                    {
                        activeCount = 1;
                    }
                    else if (activeCount > 6)
                    {
                        activeCount = 6;
                    }

                    var hasStasis = stasis?.HasActiveStasisPlayers() ?? false;
                    string details;
                    if (endless != null && endless.Active)
                    {
                        details = $"Бесконечный: Комната {Math.Max(1, endless.Transitions + 1)}";
                    }
                    else
                    {
                        var mapName = (MapController.currentMap ?? MapController.runConfig?.mapData)?.eMap.GetMapName()
                            ?? "Megabonk";
                        var stageNum = GetCurrentStageNumber();
                        details = $"Стадия {stageNum} • {mapName}";
                    }

                    var showJoinButton = !string.IsNullOrWhiteSpace(lobbyCode) && (activeCount < 6 || hasStasis);
                    var partyId = !string.IsNullOrWhiteSpace(lobbyCode) ? $"omnibonk-{lobbyCode}" : "omnibonk-run";

                    PushPresence(new DiscordPresenceSnapshot(
                        Enabled: true,
                        ApplicationId: appId,
                        Details: details,
                        State: "В коопе",
                        StartTimestampUnix: activeRunStartUnix,
                        PartySize: activeCount,
                        PartyMax: 6,
                        PartyId: partyId,
                        ButtonLabel: showJoinButton ? "Присоединиться" : string.Empty,
                        ButtonUrl: showJoinButton ? $"megabonkcoop://join/{lobbyCode}" : string.Empty));
                    return;
                }

                activeRunStartUnix = null;

                var inLobby = (lobbyView?.IsInLobby ?? false)
                    || (steamLobby != null && steamLobby.State == SteamLobbyState.InLobby);

                if (inLobby)
                {
                    var lobbyCode = !string.IsNullOrWhiteSpace(lobbyView?.LobbyCode)
                        ? lobbyView.LobbyCode
                        : (steamLobby?.LobbyCode ?? string.Empty);

                    var rosterCount = playerManager?.GetAllPlayers().Count() ?? 0;
                    var steamCount = steamLobby != null && steamLobby.State == SteamLobbyState.InLobby
                        ? steamLobby.GetMembers().Count
                        : 0;
                    var currentPlayers = Math.Clamp(Math.Max(rosterCount, steamCount), 1, 6);

                    var details = string.IsNullOrWhiteSpace(lobbyCode)
                        ? "В лобби"
                        : $"В лобби • Код {lobbyCode}";
                    var partyId = !string.IsNullOrWhiteSpace(lobbyCode) ? $"omnibonk-{lobbyCode}" : "omnibonk-lobby";
                    var hasCode = !string.IsNullOrWhiteSpace(lobbyCode);

                    PushPresence(new DiscordPresenceSnapshot(
                        Enabled: true,
                        ApplicationId: appId,
                        Details: details,
                        State: "В лобби",
                        StartTimestampUnix: null,
                        PartySize: currentPlayers,
                        PartyMax: 6,
                        PartyId: partyId,
                        ButtonLabel: hasCode ? "Войти в кооп" : string.Empty,
                        ButtonUrl: hasCode ? $"megabonkcoop://join/{lobbyCode}" : string.Empty));
                    return;
                }

                PushPresence(new DiscordPresenceSnapshot(
                    Enabled: true,
                    ApplicationId: appId,
                    Details: "В главном меню",
                    State: string.Empty,
                    StartTimestampUnix: null,
                    PartySize: null,
                    PartyMax: null,
                    PartyId: string.Empty,
                    ButtonLabel: string.Empty,
                    ButtonUrl: string.Empty));
            }
            catch (Exception ex)
            {
                logger.LogWarning($"[discord-rpc] RefreshFromMainThread failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static int GetCurrentStageNumber()
        {
            try
            {
                var config = MapController.runConfig;
                var mapData = MapController.currentMap ?? config?.mapData;
                var stageData = MapController.currentStage ?? config?.stageData;
                if (mapData?.stages != null && stageData != null)
                {
                    var idx = mapData.stages.IndexOf(stageData);
                    if (idx >= 0)
                    {
                        return idx + 1;
                    }
                }

                return Math.Max(1, MapController.GetStageIndex() + 1);
            }
            catch
            {
                return 1;
            }
        }

        private void SignalWorker()
        {
            try
            {
                wakeSignal.Release();
            }
            catch (SemaphoreFullException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private DiscordPresenceSnapshot GetLatestSnapshot()
        {
            lock (stateLock)
            {
                return latestSnapshot;
            }
        }

        private async Task RunIpcLoopAsync(CancellationToken ct)
        {
            var backoffMs = InitialBackoffMs;
            NamedPipeClientStream pipe = null;
            string connectedAppId = null;
            DiscordPresenceSnapshot lastSent = null;
            long lastSentTicks = 0;
            var nonceCounter = 0;

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var snapshot = GetLatestSnapshot();
                    if (snapshot == null || !snapshot.Enabled || string.IsNullOrWhiteSpace(snapshot.ApplicationId))
                    {
                        ClosePipe(ref pipe, ref connectedAppId, ref lastSent);
                        backoffMs = InitialBackoffMs;
                        await WaitForSignalAsync(2000, ct).ConfigureAwait(false);
                        continue;
                    }

                    if (pipe == null || !pipe.IsConnected || !string.Equals(connectedAppId, snapshot.ApplicationId, StringComparison.Ordinal))
                    {
                        ClosePipe(ref pipe, ref connectedAppId, ref lastSent);

                        pipe = await TryConnectAndHandshakeAsync(snapshot.ApplicationId, ct).ConfigureAwait(false);
                        if (pipe == null)
                        {
                            await WaitForSignalAsync(backoffMs, ct).ConfigureAwait(false);
                            backoffMs = Math.Min(MaxBackoffMs, backoffMs * 2);
                            continue;
                        }

                        connectedAppId = snapshot.ApplicationId;
                        backoffMs = InitialBackoffMs;
                        lastSent = null;
                        lastSentTicks = 0;
                    }

                    snapshot = GetLatestSnapshot();
                    if (snapshot == null || !snapshot.Enabled || !string.Equals(connectedAppId, snapshot.ApplicationId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!Equals(snapshot, lastSent))
                    {
                        var nowTicks = Environment.TickCount64;
                        var elapsedMs = lastSentTicks == 0 ? MinUpdateIntervalMs : nowTicks - lastSentTicks;
                        if (elapsedMs < MinUpdateIntervalMs)
                        {
                            var remainingMs = (int)Math.Max(50, MinUpdateIntervalMs - elapsedMs);
                            await WaitForSignalAsync(remainingMs, ct).ConfigureAwait(false);
                            continue;
                        }

                        try
                        {
                            nonceCounter++;
                            var payload = DiscordIpcCodec.BuildSetActivityJson(
                                pid: processId,
                                details: snapshot.Details,
                                state: snapshot.State,
                                startTimestampUnix: snapshot.StartTimestampUnix,
                                partySize: snapshot.PartySize,
                                partyMax: snapshot.PartyMax,
                                partyId: snapshot.PartyId,
                                buttonLabel: string.IsNullOrWhiteSpace(snapshot.ButtonLabel) ? null : snapshot.ButtonLabel,
                                buttonUrl: string.IsNullOrWhiteSpace(snapshot.ButtonUrl) ? null : snapshot.ButtonUrl,
                                nonce: nonceCounter.ToString());

                            await DiscordIpcCodec.WriteFrameAsync(pipe, DiscordIpcOpcode.Frame, payload, ct).ConfigureAwait(false);

                            var reply = await DiscordIpcCodec.ReadFrameAsync(pipe, ct).ConfigureAwait(false);
                            if (!reply.HasValue || reply.Value.Opcode == DiscordIpcOpcode.Close)
                            {
                                ClosePipe(ref pipe, ref connectedAppId, ref lastSent);
                                continue;
                            }

                            lastSent = snapshot;
                            lastSentTicks = Environment.TickCount64;
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            break;
                        }
                        catch (Exception ex)
                        {
                            logger.LogDebug($"[discord-rpc] IPC send failed; will reconnect: {ex.GetType().Name}: {ex.Message}");
                            ClosePipe(ref pipe, ref connectedAppId, ref lastSent);
                            await WaitForSignalAsync(backoffMs, ct).ConfigureAwait(false);
                            backoffMs = Math.Min(MaxBackoffMs, backoffMs * 2);
                            continue;
                        }
                    }

                    await WaitForSignalAsync(5000, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                ClosePipe(ref pipe, ref connectedAppId, ref lastSent);
            }
        }

        private async Task WaitForSignalAsync(int timeoutMs, CancellationToken ct)
        {
            try
            {
                await wakeSignal.WaitAsync(timeoutMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task<NamedPipeClientStream> TryConnectAndHandshakeAsync(string appId, CancellationToken ct)
        {
            for (var i = 0; i < 10; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    return null;
                }

                NamedPipeClientStream candidate = null;
                try
                {
                    candidate = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                    await candidate.ConnectAsync(PipeConnectTimeoutMs, ct).ConfigureAwait(false);

                    var handshakeJson = DiscordIpcCodec.BuildHandshakeJson(appId);
                    await DiscordIpcCodec.WriteFrameAsync(candidate, DiscordIpcOpcode.Handshake, handshakeJson, ct).ConfigureAwait(false);

                    var response = await DiscordIpcCodec.ReadFrameAsync(candidate, ct).ConfigureAwait(false);
                    if (response.HasValue && response.Value.Opcode != DiscordIpcOpcode.Close)
                    {
                        logger.LogInfo($"[discord-rpc] Connected to Discord IPC pipe discord-ipc-{i}.");
                        return candidate;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    candidate?.Dispose();
                    return null;
                }
                catch
                {
                    // Pipe slot unavailable or Discord closed; try next slot.
                }

                try
                {
                    candidate?.Dispose();
                }
                catch
                {
                }
            }

            return null;
        }

        private static void ClosePipe(
            ref NamedPipeClientStream pipe,
            ref string connectedAppId,
            ref DiscordPresenceSnapshot lastSent)
        {
            if (pipe != null)
            {
                try
                {
                    pipe.Dispose();
                }
                catch
                {
                }

                pipe = null;
            }

            connectedAppId = null;
            lastSent = null;
        }
    }
}
