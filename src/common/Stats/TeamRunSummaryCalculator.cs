using System;
using System.Collections.Generic;
using System.Linq;
using MemoryPack;
using OmniBonk.Common.Messages.GameNetworkMessages;

namespace OmniBonk.Common.Stats
{
    public sealed class TeamPlayerRunMetrics
    {
        public uint ConnectionId { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public uint Character { get; set; }
        public double TotalDamage { get; set; }
        public double BossDamage { get; set; }
        public int Kills { get; set; }
        public int BossKills { get; set; }
        public int Deaths { get; set; }
        public int RevivesPerformed { get; set; }
        public int ChestsOpened { get; set; }
        public int ItemsCollected { get; set; }
        public int ShrinesCompleted { get; set; }
        public int PingsHelpful { get; set; }
    }

    public enum TeamRunTitleKind : byte
    {
        None = 0,
        Mvp = 1,
        GuardianAngel = 2,
        BossSlayer = 3,
        Butcher = 4,
        LootVacuum = 5,
        DeathMagnet = 6,
        Untouchable = 7
    }

    [MemoryPackable]
    public partial class TeamPlayerRunSummaryRow
    {
        public uint ConnectionId { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public uint Character { get; set; }
        public TeamRunTitleKind TitleKind { get; set; }
        public string TitleText { get; set; } = string.Empty;
        public bool IsMvp { get; set; }
        public double Score { get; set; }
        public double TotalDamage { get; set; }
        public double BossDamage { get; set; }
        public int Kills { get; set; }
        public int BossKills { get; set; }
        public int Deaths { get; set; }
        public int RevivesPerformed { get; set; }
        public int ChestsOpened { get; set; }
        public int ItemsCollected { get; set; }
        public int ShrinesCompleted { get; set; }
    }

    public sealed class TeamRunSummaryResult
    {
        public double RunDurationSeconds { get; set; }
        public bool IsVictory { get; set; }
        public uint MvpConnectionId { get; set; }
        public List<TeamPlayerRunSummaryRow> Rows { get; set; } = new List<TeamPlayerRunSummaryRow>();

        public TeamRunSummaryBroadcast ToBroadcast()
        {
            return new TeamRunSummaryBroadcast
            {
                RunDurationSeconds = RunDurationSeconds,
                IsVictory = IsVictory,
                MvpConnectionId = MvpConnectionId,
                Rows = Rows
            };
        }
    }

    public static class TeamRunSummaryCalculator
    {
        public static TeamRunSummaryResult Calculate(
            IEnumerable<TeamPlayerRunMetrics> metrics,
            double runDurationSeconds,
            bool isVictory)
        {
            if (metrics == null)
            {
                throw new ArgumentNullException(nameof(metrics));
            }

            var list = metrics.Where(m => m != null).ToList();
            if (list.Count == 0)
            {
                return new TeamRunSummaryResult
                {
                    RunDurationSeconds = runDurationSeconds,
                    IsVictory = isVictory,
                    MvpConnectionId = 0,
                    Rows = new List<TeamPlayerRunSummaryRow>()
                };
            }

            var sumDamage = list.Sum(m => Math.Max(0.0, m.TotalDamage));
            var sumBossDamage = list.Sum(m => Math.Max(0.0, m.BossDamage));
            var sumKills = list.Sum(m => Math.Max(0, m.Kills));

            var scored = list.Select(m =>
            {
                var safeDamage = Math.Max(0.0, m.TotalDamage);
                var safeBossDamage = Math.Max(0.0, m.BossDamage);
                var safeKills = Math.Max(0, m.Kills);
                var safeRevives = Math.Max(0, m.RevivesPerformed);
                var safeDeaths = Math.Max(0, m.Deaths);

                var damageShare = sumDamage > 0.0 ? safeDamage / sumDamage : 0.0;
                var bossDamageShare = sumBossDamage > 0.0 ? safeBossDamage / sumBossDamage : 0.0;
                var killShare = sumKills > 0 ? (double)safeKills / sumKills : 0.0;

                var score = damageShare + bossDamageShare + killShare + (0.20 * safeRevives) - (0.08 * safeDeaths);

                return new ScoredPlayer
                {
                    Metrics = m,
                    Score = score,
                    Row = new TeamPlayerRunSummaryRow
                    {
                        ConnectionId = m.ConnectionId,
                        PlayerName = m.PlayerName ?? string.Empty,
                        Character = m.Character,
                        TitleKind = TeamRunTitleKind.None,
                        TitleText = string.Empty,
                        IsMvp = false,
                        Score = score,
                        TotalDamage = m.TotalDamage,
                        BossDamage = m.BossDamage,
                        Kills = m.Kills,
                        BossKills = m.BossKills,
                        Deaths = m.Deaths,
                        RevivesPerformed = m.RevivesPerformed,
                        ChestsOpened = m.ChestsOpened,
                        ItemsCollected = m.ItemsCollected,
                        ShrinesCompleted = m.ShrinesCompleted
                    }
                };
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Metrics.PingsHelpful)
            .ThenByDescending(x => x.Metrics.TotalDamage)
            .ThenBy(x => x.Metrics.ConnectionId)
            .ToList();

            var mvp = scored[0];
            mvp.Row.IsMvp = true;
            mvp.Row.TitleKind = TeamRunTitleKind.Mvp;
            mvp.Row.TitleText = "MVP забега";

            var unassigned = scored.Skip(1).ToList();

            AssignBestTitle(
                unassigned,
                TeamRunTitleKind.GuardianAngel,
                "Ангел-хранитель",
                x => x.Metrics.RevivesPerformed >= 1,
                seq => seq.OrderByDescending(x => x.Metrics.RevivesPerformed)
                    .ThenByDescending(x => x.Score)
                    .ThenBy(x => x.Metrics.ConnectionId));

            AssignBestTitle(
                unassigned,
                TeamRunTitleKind.BossSlayer,
                "Гроза боссов",
                x => x.Metrics.BossDamage > 0.0,
                seq => seq.OrderByDescending(x => x.Metrics.BossDamage)
                    .ThenByDescending(x => x.Score)
                    .ThenBy(x => x.Metrics.ConnectionId));

            AssignBestTitle(
                unassigned,
                TeamRunTitleKind.Butcher,
                "Мясник",
                x => x.Metrics.Kills > 0,
                seq => seq.OrderByDescending(x => x.Metrics.Kills)
                    .ThenByDescending(x => x.Score)
                    .ThenBy(x => x.Metrics.ConnectionId));

            AssignBestTitle(
                unassigned,
                TeamRunTitleKind.LootVacuum,
                "Пылесос лута",
                x => (x.Metrics.ChestsOpened + x.Metrics.ItemsCollected) > 0,
                seq => seq.OrderByDescending(x => x.Metrics.ChestsOpened + x.Metrics.ItemsCollected)
                    .ThenByDescending(x => x.Score)
                    .ThenBy(x => x.Metrics.ConnectionId));

            if (runDurationSeconds > 180.0)
            {
                AssignBestTitle(
                    unassigned,
                    TeamRunTitleKind.Untouchable,
                    "Неуязвимый",
                    x => x.Metrics.Deaths == 0,
                    seq => seq.OrderByDescending(x => x.Score)
                        .ThenByDescending(x => x.Metrics.TotalDamage)
                        .ThenBy(x => x.Metrics.ConnectionId));
            }

            AssignBestTitle(
                unassigned,
                TeamRunTitleKind.DeathMagnet,
                "Магнит для смертей",
                x => x.Metrics.Deaths >= 2,
                seq => seq.OrderByDescending(x => x.Metrics.Deaths)
                    .ThenBy(x => x.Metrics.ConnectionId));

            return new TeamRunSummaryResult
            {
                RunDurationSeconds = runDurationSeconds,
                IsVictory = isVictory,
                MvpConnectionId = mvp.Row.ConnectionId,
                Rows = scored.Select(x => x.Row).ToList()
            };
        }

        private static void AssignBestTitle(
            List<ScoredPlayer> unassigned,
            TeamRunTitleKind kind,
            string titleText,
            Func<ScoredPlayer, bool> predicate,
            Func<IEnumerable<ScoredPlayer>, IOrderedEnumerable<ScoredPlayer>> sorter)
        {
            var candidates = unassigned.Where(predicate).ToList();
            if (candidates.Count == 0)
            {
                return;
            }

            var winner = sorter(candidates).First();
            unassigned.Remove(winner);

            winner.Row.TitleKind = kind;
            winner.Row.TitleText = titleText;
        }

        private sealed class ScoredPlayer
        {
            public TeamPlayerRunMetrics Metrics { get; set; } = null!;
            public double Score { get; set; }
            public TeamPlayerRunSummaryRow Row { get; set; } = null!;
        }
    }
}
