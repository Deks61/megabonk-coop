using Assets.Scripts.Utility;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Configuration;
using OmniBonk.Patches;
using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace OmniBonk.Services
{
    /// <summary>
    /// Host-authoritative stage timer sync (1 Hz unreliable + immediate start snapshot)
    /// and per-frame anti-pause watchdog for active netplay sessions.
    /// </summary>
    internal static class StageTimerSyncService
    {
        private const float SYNC_LOG_THROTTLE_SECONDS = 5f;

        private static bool physicsSimulationUnavailable;
        private static float broadcastAccumulator;
        private static float lastSyncLogRealtime = -999f;

        internal static void EnforceUnpaused(ISynchronizationService sync)
        {
            if (sync == null
                || !sync.HasNetplaySessionStarted()
                || sync.IsLoadingNextLevel()
                || SpawnPlayerPortalPatches.IsWaitingForStageReady)
            {
                return;
            }

            var teamPauseService = Plugin.Services?.GetService<ITeamPauseService>();
            if (teamPauseService?.IsTeamPaused == true)
            {
                if (!MyTime.paused || Time.timeScale > 0.001f)
                {
                    MyTime.Pause();
                    Time.timeScale = 0f;
                }
                return;
            }

            if (MyTime.paused)
            {
                MyTime.Unpause();
            }

            if (Time.timeScale <= 0.001f && !(GameManager.Instance != null && GameManager.Instance.cutscene))
            {
                MyTime.ResetTimeScale();
                Time.timeScale = 1f;
            }

            if (!physicsSimulationUnavailable)
            {
                try
                {
                    TryRestorePhysicsSimulationMode();
                }
                catch (Exception ex)
                {
                    physicsSimulationUnavailable = true;
                    Plugin.Log.LogWarning($"[pause] Physics.simulationMode watchdog disabled for this session: {ex.Message}");
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryRestorePhysicsSimulationMode()
        {
            if (Physics.simulationMode == SimulationMode.Script)
            {
                Physics.simulationMode = SimulationMode.FixedUpdate;
            }
        }

        internal static void TickHostBroadcast(
            float unscaledDeltaTime,
            bool isHost,
            ISynchronizationService sync,
            IReadinessService readiness,
            INetTransport transport)
        {
            if (!isHost
                || sync == null
                || !sync.HasNetplaySessionStarted()
                || sync.IsLoadingNextLevel()
                || transport == null
                || (Plugin.Services?.GetService<ITeamPauseService>()?.IsTeamPaused ?? false))
            {
                return;
            }

            broadcastAccumulator += Mathf.Max(0f, unscaledDeltaTime);
            if (broadcastAccumulator < Tunables.STAGE_TIMER_SYNC_INTERVAL_SECONDS)
            {
                return;
            }

            broadcastAccumulator = Mathf.Max(0f, broadcastAccumulator - Tunables.STAGE_TIMER_SYNC_INTERVAL_SECONDS);
            SendSnapshot(readiness, transport);
        }

        internal static void SendImmediateSnapshot(
            ISynchronizationService sync,
            IReadinessService readiness,
            INetTransport transport)
        {
            if ((sync?.IsServerMode() ?? false)
                && sync.HasNetplaySessionStarted()
                && !sync.IsLoadingNextLevel()
                && transport != null)
            {
                broadcastAccumulator = 0f;
                SendSnapshot(readiness, transport);
            }
        }

        internal static void SendSnapshotToClient(
            uint connectionId,
            IReadinessService readiness,
            INetTransport transport)
        {
            if (transport == null || connectionId == 0)
            {
                return;
            }

            var msg = new StageTimerSync
            {
                StageRoundId = readiness?.RoundId ?? 0u,
                StageTimer = MyTime.stageTimer,
                RunTimer = MyTime.runTimer,
                FinalSwarmTimer = MyTime.finalSwarmTimer,
                DifficultyTimer = MyTime.difficultyTimer,
                CryptTimer = MyTime.cryptTimer,
                IsDungeonTimerStarted = GameManager.Instance != null && GameManager.Instance.isDungeonTimerStarted
            };

            try
            {
                transport.SendToClient(connectionId, msg);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[timer-sync] Failed to send StageTimerSync to {connectionId}: {ex.Message}");
            }
        }

        private static void SendSnapshot(IReadinessService readiness, INetTransport transport)
        {
            var msg = new StageTimerSync
            {
                StageRoundId = readiness?.RoundId ?? 0u,
                StageTimer = MyTime.stageTimer,
                RunTimer = MyTime.runTimer,
                FinalSwarmTimer = MyTime.finalSwarmTimer,
                DifficultyTimer = MyTime.difficultyTimer,
                CryptTimer = MyTime.cryptTimer,
                IsDungeonTimerStarted = GameManager.Instance != null && GameManager.Instance.isDungeonTimerStarted
            };

            try
            {
                transport.SendToAllClients(msg, NetDelivery.Unreliable);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[timer-sync] Failed to broadcast StageTimerSync: {ex.Message}");
            }
        }

        internal static void OnReceivedStageTimerSync(StageTimerSync msg)
        {
            if (msg == null || Plugin.Services == null)
            {
                return;
            }

            var sync = Plugin.Services.GetService<ISynchronizationService>();
            if (sync == null
                || !sync.HasNetplaySessionStarted()
                || sync.IsLoadingNextLevel()
                || (sync.IsServerMode() ?? true))
            {
                return;
            }

            var readiness = Plugin.Services.GetService<IReadinessService>();
            if (msg.StageRoundId != 0
                && readiness != null
                && readiness.RoundId != 0
                && msg.StageRoundId != readiness.RoundId)
            {
                return;
            }

            var pm = Plugin.Services.GetService<IPlayerManagerService>();
            var transport = Plugin.Services.GetService<INetTransport>();
            var host = pm?.GetHost();
            int rttMs = (host != null && transport != null) ? transport.GetLatency(host.ConnectionId) : -1;
            float halfRtt = rttMs > 0
                ? Mathf.Clamp(rttMs * 0.0005f, 0f, Tunables.STAGE_TIMER_MAX_HALF_RTT_SECONDS)
                : 0f;

            float expectedStageTimer = Mathf.Max(0f, msg.StageTimer + halfRtt);
            float previousStageTimer = MyTime.stageTimer;
            float drift = Mathf.Abs(previousStageTimer - expectedStageTimer);
            if (drift <= Tunables.STAGE_TIMER_DRIFT_THRESHOLD_SECONDS)
            {
                return;
            }

            MyTime.stageTimer = expectedStageTimer;
            MyTime.runTimer = Mathf.Max(0f, msg.RunTimer + halfRtt);
            MyTime.finalSwarmTimer = msg.FinalSwarmTimer > 0f
                ? Mathf.Max(0f, msg.FinalSwarmTimer + halfRtt)
                : Mathf.Max(0f, msg.FinalSwarmTimer);
            MyTime.difficultyTimer = Mathf.Max(0f, msg.DifficultyTimer + halfRtt);
            if (msg.IsDungeonTimerStarted)
            {
                MyTime.cryptTimer = Mathf.Max(0f, msg.CryptTimer + halfRtt);
            }

            float now = Time.realtimeSinceStartup;
            if (now - lastSyncLogRealtime >= SYNC_LOG_THROTTLE_SECONDS)
            {
                lastSyncLogRealtime = now;
                Plugin.Log.LogInfo(
                    $"[timer-sync] Corrected stageTimer drift ({previousStageTimer:F2}s -> {expectedStageTimer:F2}s, drift={drift:F2}s, halfRtt={halfRtt:F3}s, round={msg.StageRoundId}).");
            }
        }

        internal static void Reset()
        {
            broadcastAccumulator = 0f;
            lastSyncLogRealtime = -999f;
        }
    }
}
