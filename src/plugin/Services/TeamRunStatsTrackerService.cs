using System;
using System.Collections.Generic;
using System.Linq;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Stats;

namespace OmniBonk.Services
{
    public interface ITeamRunStatsTrackerService
    {
        TeamRunSummaryBroadcast? LatestSummary { get; }
        void SetLatestSummary(TeamRunSummaryBroadcast summary);
        void RecordDamage(uint connectionId, double damage, bool isBoss);
        void RecordKill(uint connectionId, bool isBoss);
        void RecordPlayerDeath(uint connectionId);
        void RecordRevive(uint activatorConnectionId);
        void RecordChestOpened(uint connectionId, uint? chestId = null);
        void RecordInteractableChestOpened(uint connectionId, uint netplayId);
        void RecordItemCollected(uint connectionId);
        void RecordChargeShrineCompleted(uint? shrineNetplayId, IEnumerable<uint> chargerConnectionIds);
        void RecordHelpfulPing(uint connectionId);
        bool TryBuildBroadcast(IPlayerManagerService playerManager, double runDurationSeconds, bool isVictory, out TeamRunSummaryBroadcast broadcast);
        void ClearStageDeduplication();
        void Reset();
    }

    internal sealed class TeamRunStatsTrackerService : ITeamRunStatsTrackerService
    {
        private readonly object gate = new();
        private readonly Dictionary<uint, TeamPlayerRunMetrics> metricsByPlayer = new();
        private readonly HashSet<uint> countedOpenChestIds = new();
        private readonly HashSet<uint> countedInteractableChestIds = new();
        private readonly HashSet<uint> countedShrineIds = new();
        private bool hasBroadcastSummaryForRun;
        private TeamRunSummaryBroadcast? latestSummary;

        public TeamRunSummaryBroadcast? LatestSummary
        {
            get
            {
                lock (gate)
                {
                    return latestSummary;
                }
            }
        }

        public void SetLatestSummary(TeamRunSummaryBroadcast summary)
        {
            if (summary == null)
            {
                return;
            }

            lock (gate)
            {
                latestSummary = summary;
            }
        }

        public void RecordDamage(uint connectionId, double damage, bool isBoss)
        {
            if (damage <= 0.0 || double.IsNaN(damage) || double.IsInfinity(damage))
            {
                return;
            }

            lock (gate)
            {
                var entry = GetOrCreateLocked(connectionId);
                entry.TotalDamage += damage;
                if (isBoss)
                {
                    entry.BossDamage += damage;
                }
            }
        }

        public void RecordKill(uint connectionId, bool isBoss)
        {
            lock (gate)
            {
                var entry = GetOrCreateLocked(connectionId);
                entry.Kills++;
                if (isBoss)
                {
                    entry.BossKills++;
                }
            }
        }

        public void RecordPlayerDeath(uint connectionId)
        {
            lock (gate)
            {
                var entry = GetOrCreateLocked(connectionId);
                entry.Deaths++;
            }
        }

        public void RecordRevive(uint activatorConnectionId)
        {
            lock (gate)
            {
                var entry = GetOrCreateLocked(activatorConnectionId);
                entry.RevivesPerformed++;
            }
        }

        public void RecordChestOpened(uint connectionId, uint? chestId = null)
        {
            lock (gate)
            {
                if (chestId.HasValue && !countedOpenChestIds.Add(chestId.Value))
                {
                    return;
                }

                var entry = GetOrCreateLocked(connectionId);
                entry.ChestsOpened++;
            }
        }

        public void RecordInteractableChestOpened(uint connectionId, uint netplayId)
        {
            lock (gate)
            {
                if (!countedInteractableChestIds.Add(netplayId))
                {
                    return;
                }

                var entry = GetOrCreateLocked(connectionId);
                entry.ChestsOpened++;
            }
        }

        public void RecordItemCollected(uint connectionId)
        {
            lock (gate)
            {
                var entry = GetOrCreateLocked(connectionId);
                entry.ItemsCollected++;
            }
        }

        public void RecordChargeShrineCompleted(uint? shrineNetplayId, IEnumerable<uint> chargerConnectionIds)
        {
            if (chargerConnectionIds == null)
            {
                return;
            }

            lock (gate)
            {
                if (shrineNetplayId.HasValue && !countedShrineIds.Add(shrineNetplayId.Value))
                {
                    return;
                }

                foreach (var connectionId in chargerConnectionIds.Distinct())
                {
                    var entry = GetOrCreateLocked(connectionId);
                    entry.ShrinesCompleted++;
                }
            }
        }

        public void RecordHelpfulPing(uint connectionId)
        {
            lock (gate)
            {
                var entry = GetOrCreateLocked(connectionId);
                entry.PingsHelpful++;
            }
        }

        public bool TryBuildBroadcast(
            IPlayerManagerService playerManager,
            double runDurationSeconds,
            bool isVictory,
            out TeamRunSummaryBroadcast broadcast)
        {
            lock (gate)
            {
                if (hasBroadcastSummaryForRun)
                {
                    broadcast = null!;
                    return false;
                }

                hasBroadcastSummaryForRun = true;

                if (playerManager != null)
                {
                    foreach (var player in playerManager.GetAllPlayers())
                    {
                        if (player == null)
                        {
                            continue;
                        }

                        var entry = GetOrCreateLocked(player.ConnectionId);
                        if (!string.IsNullOrWhiteSpace(player.Name))
                        {
                            entry.PlayerName = player.Name;
                        }
                        entry.Character = player.Character;
                    }
                }

                var snapshot = metricsByPlayer.Values.Select(m => new TeamPlayerRunMetrics
                {
                    ConnectionId = m.ConnectionId,
                    PlayerName = string.IsNullOrWhiteSpace(m.PlayerName) ? $"Player {m.ConnectionId}" : m.PlayerName,
                    Character = m.Character,
                    TotalDamage = m.TotalDamage,
                    BossDamage = m.BossDamage,
                    Kills = m.Kills,
                    BossKills = m.BossKills,
                    Deaths = m.Deaths,
                    RevivesPerformed = m.RevivesPerformed,
                    ChestsOpened = m.ChestsOpened,
                    ItemsCollected = m.ItemsCollected,
                    ShrinesCompleted = m.ShrinesCompleted,
                    PingsHelpful = m.PingsHelpful
                }).ToList();

                var result = TeamRunSummaryCalculator.Calculate(snapshot, Math.Max(0.0, runDurationSeconds), isVictory);
                broadcast = result.ToBroadcast();
                latestSummary = broadcast;
                return true;
            }
        }

        public void ClearStageDeduplication()
        {
            lock (gate)
            {
                countedOpenChestIds.Clear();
                countedInteractableChestIds.Clear();
                countedShrineIds.Clear();
            }
        }

        public void Reset()
        {
            lock (gate)
            {
                metricsByPlayer.Clear();
                countedOpenChestIds.Clear();
                countedInteractableChestIds.Clear();
                countedShrineIds.Clear();
                hasBroadcastSummaryForRun = false;
                latestSummary = null;
            }
        }

        private TeamPlayerRunMetrics GetOrCreateLocked(uint connectionId)
        {
            if (!metricsByPlayer.TryGetValue(connectionId, out var entry))
            {
                entry = new TeamPlayerRunMetrics
                {
                    ConnectionId = connectionId
                };
                metricsByPlayer[connectionId] = entry;
            }

            return entry;
        }
    }
}
