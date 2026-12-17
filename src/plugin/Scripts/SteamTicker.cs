using Assets.Scripts.Managers;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Scripts.Modal;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Scripts
{
    /// <summary>Not in <c>Plugin.Load</c>: calling Steam before the game's SteamManager initialises is an access violation.</summary>
    internal class SteamTicker : MonoBehaviour
    {
        private const float PollIntervalSeconds = 1f;

        /// <summary>Idle lobby cadence; every frame while a call is in flight (see <see cref="PollLobby"/>).</summary>
        private const float LobbyPollIntervalSeconds = 0.25f;

        /// <summary>Launching from the exe without Steam is supported.</summary>
        private const float GiveUpAfterSeconds = 30f;

        private const float DiagnosticIntervalSeconds = 10f;
        private const float PendingJoinPollIntervalSeconds = 0.5f;
        private const float DiscordRefreshIntervalSeconds = 1.0f;

        private ISteamService steamService;
        private ISteamLobbyService steamLobbyService;
        private SteamLobbySelfTest steamLobbySelfTest;
        private SteamNetSelfTest steamNetSelfTest;
        private ISteamNetSessionService steamNetSessionService;
        private ISteamNetTransport steamNetTransport;
        private SteamLobbyPresenceService steamLobbyPresenceService;
        private SteamInviteService steamInviteService;
        private SteamPersonaService steamPersonaService;
        private ISynchronizationService synchronizationService;
        private INetplaySessionService netplaySessionService;
        private IDiscordRichPresenceService discordRichPresenceService;

        private float pollAccumulator;
        private float lobbyPollAccumulator;
        private float diagnosticAccumulator;
        private float pendingJoinPollAccumulator;
        private float discordRefreshAccumulator;
        private float waitedForSteam;

        private bool settled;
        private bool loggedGiveUp;
        private bool reappliedStackTraces;

        public void Awake()
        {
            // Not in a static initialiser: RegisterTypeInIl2Cpp runs it before the DI host exists.
            steamService = Plugin.Services.GetService<ISteamService>();
            steamLobbyService = Plugin.Services.GetService<ISteamLobbyService>();
            steamLobbySelfTest = Plugin.Services.GetService<SteamLobbySelfTest>();
            steamNetSelfTest = Plugin.Services.GetService<SteamNetSelfTest>();
            steamNetSessionService = Plugin.Services.GetService<ISteamNetSessionService>();
            steamNetTransport = Plugin.Services.GetService<ISteamNetTransport>();
            steamLobbyPresenceService = Plugin.Services.GetService<SteamLobbyPresenceService>();
            steamInviteService = Plugin.Services.GetService<SteamInviteService>();
            steamPersonaService = Plugin.Services.GetService<SteamPersonaService>();
            synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
            netplaySessionService = Plugin.Services.GetService<INetplaySessionService>();
            discordRichPresenceService = Plugin.Services.GetService<IDiscordRichPresenceService>();
            Plugin.RefreshGameVersion();
        }

        public void Update()
        {
            if (!reappliedStackTraces)
            {
                // After the first frame, so the game's own stack-trace policy cannot overwrite ours.
                reappliedStackTraces = true;
                Helpers.UnityDiagnostics.AllowReapply();
                Helpers.UnityDiagnostics.EnableStackTraces();
            }

            if (steamService == null)
            {
                return;
            }

            var delta = Time.unscaledDeltaTime;

            PollPendingJoin(delta);

            discordRefreshAccumulator += delta;
            if (discordRefreshAccumulator >= DiscordRefreshIntervalSeconds)
            {
                discordRefreshAccumulator = 0f;
                discordRichPresenceService?.RefreshFromMainThread();
            }

            if (!settled)
            {
                pollAccumulator += delta;
                if (pollAccumulator >= PollIntervalSeconds)
                {
                    pollAccumulator = 0f;
                    PollUntilSettled(delta);
                }
            }

            PollLobby(delta);

            // Every frame: the transport Poll is the receive pump, so throttling only adds latency.
            if (ModConfig.UseSteamTransport.Value)
            {
                steamNetSessionService?.Poll();
                steamNetTransport?.Poll();
            }

            // Every frame, matching a real session's cadence.
            if (ModConfig.SteamNetSelfTest.Value && steamNetSelfTest is { IsFinished: false })
            {
                steamNetSelfTest.Advance();
            }

            if (!ModConfig.LogSteamStatus.Value)
            {
                return;
            }

            diagnosticAccumulator += delta;
            if (diagnosticAccumulator >= DiagnosticIntervalSeconds)
            {
                diagnosticAccumulator = 0f;
                Plugin.Log.LogInfo($"[steam] {steamService.DescribeStatus()}");
            }
        }

        private void PollLobby(float delta)
        {
            if (steamLobbyService == null)
            {
                return;
            }

            // Every frame while in flight: the game's Steam pump can eat our completion. Narrows the race, does not close it.
            if (!steamLobbyService.HasPendingCall)
            {
                lobbyPollAccumulator += delta;
                if (lobbyPollAccumulator < LobbyPollIntervalSeconds)
                {
                    return;
                }

                lobbyPollAccumulator = 0f;
            }

            steamLobbyService.Poll();

            // Mutually exclusive: the presence bridge would leave the self-test's lobby.
            var selfTestRunning = ModConfig.SteamLobbySelfTest.Value
                && steamLobbySelfTest is { IsFinished: false };

            if (selfTestRunning)
            {
                steamLobbySelfTest.Advance();
                return;
            }

            steamInviteService?.Poll();
            OpenNetplayMenuForInvite();

            if (LobbyPanel.Current == null
                && VersionMismatchModal.Current == null
                && Plugin.Instance?.PlayTogetherButton != null)
            {
                var mismatch = steamLobbyService.ConsumeLastVersionMismatch();
                if (mismatch != null)
                {
                    VersionMismatchModal.Show(mismatch);
                }
            }

            // The bridge would leave the invite's lobby before its code is read.
            if (steamInviteService is { IsResolving: true })
            {
                return;
            }

            steamLobbyPresenceService?.Poll();
        }

        private void PollPendingJoin(float delta)
        {
            pendingJoinPollAccumulator += delta;
            if (pendingJoinPollAccumulator < PendingJoinPollIntervalSeconds)
            {
                return;
            }
            pendingJoinPollAccumulator = 0f;

            var playTogether = Plugin.Instance?.PlayTogetherButton;
            if (playTogether == null)
            {
                return;
            }

            if (synchronizationService != null && synchronizationService.HasNetplaySessionInitialized())
            {
                return;
            }

            if (GameManager.Instance != null && GameManager.Instance.player != null)
            {
                return;
            }

            // On cold launch, wait until Steam readiness settles (or becomes Ready) so we don't delete the handoff file before Steam is up.
            if (ModConfig.UseSteamTransport.Value
                && !settled
                && steamService.Readiness != SteamReadiness.Ready)
            {
                return;
            }

            if (!PendingJoinFileReader.TryConsumePendingJoin(out var code))
            {
                return;
            }

            Plugin.Log.LogInfo($"[pending-join] Consumed launcher handoff; joining room {code}.");

            if (VersionMismatchModal.Current != null)
            {
                VersionMismatchModal.Current.CloseFromExternal();
            }

            if (LobbyPanel.Current != null)
            {
                Plugin.Services.GetService<ILobbyViewService>()?.ResetReadyState();
                netplaySessionService?.Cancel();
                if (steamLobbyService != null && steamLobbyService.State == SteamLobbyState.InLobby)
                {
                    steamLobbyService.LeaveLobby();
                }
                LobbyPanel.Current.CloseForRejoin();
            }

            playTogether.JoinLobby(code);
        }

        public void OnApplicationQuit()
        {
            discordRichPresenceService?.Stop();
        }

        public void OnDestroy()
        {
            discordRichPresenceService?.Stop();
        }

        /// <summary>Main menu only, so a mid-run invite waits. Once per invite (consumes the code), not once per launch.</summary>
        private void OpenNetplayMenuForInvite()
        {
            if (steamInviteService == null
                || string.IsNullOrEmpty(steamInviteService.PendingJoinCode))
            {
                return;
            }

            var playTogether = Plugin.Instance?.PlayTogetherButton;
            if (playTogether == null || Scripts.Modal.LobbyPanel.Current != null)
            {
                return;
            }

            var code = steamInviteService.ConsumeJoinCode();
            if (string.IsNullOrEmpty(code))
            {
                return;
            }

            Plugin.Log.LogInfo($"[steam-invite] Opening the lobby to join room {code} from an invite.");
            playTogether.JoinLobby(code);
        }

        private void PollUntilSettled(float delta)
        {
            steamService.Poll();

            switch (steamService.Readiness)
            {
                case SteamReadiness.Ready:
                    settled = true;

                    steamPersonaService?.ApplyLocalPersonaName();
                    return;

                case SteamReadiness.Failed:
                    Plugin.Log.LogWarning($"[steam] {steamService.DescribeStatus()}");
                    settled = true;
                    return;

                case SteamReadiness.Unavailable:
                    waitedForSteam += PollIntervalSeconds + delta;
                    if (waitedForSteam >= GiveUpAfterSeconds && !loggedGiveUp)
                    {
                        loggedGiveUp = true;
                        settled = true;

                        Plugin.Log.LogInfo(
                            "[steam] Steam never initialised, so relay access was not requested. "
                            + "Expected when the game is launched outside Steam.");
                    }

                    return;
            }
        }
    }
}
