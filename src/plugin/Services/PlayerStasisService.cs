using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts._Data.Tomes;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Inventory__Items__Pickups.Stats;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Messages;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Models;
using OmniBonk.Configuration;
using UnityEngine;

namespace OmniBonk.Services
{
    public interface IPlayerStasisService
    {
        bool HasPendingStasisRejoin { get; }
        PlayerRejoinedFromStasis PendingRejoinData { get; }
        bool IsRestoringRejoinProgress { get; set; }
        bool IsLocalPlayerInRejoinGrace { get; }
        bool IsStasisEnabled { get; }
        string LocalReconnectToken { get; }

        void RecordLocalWeaponUpgrade(EWeapon weapon, int resultingLevel, Il2CppSystem.Collections.Generic.List<StatModifier> upgradeOffer);
        void RecordLocalTomeUpgrade(ETome tome, int resultingLevel, ERarity rarity, Il2CppSystem.Collections.Generic.List<StatModifier> upgradeOffer);
        void MarkCheckpointDirty(bool immediate = false);
        void Tick(float unscaledDeltaTime, Action<StasisPlayerRecord> onExpired);

        PlayerProgressCheckpoint BuildLocalCheckpoint(int stageIndex, int endlessTransitions, int endlessCompletedLoops);
        void OnReceivedPlayerProgressCheckpoint(PlayerProgressCheckpoint checkpoint);
        PlayerProgressCheckpoint GetStoredCheckpoint(uint connectionId);

        StasisPlayerRecord EnterStasisOnHost(
            string persistentKey,
            uint connectionId,
            Player player,
            bool wasDeadBeforeDisconnect,
            int stageIndex,
            int endlessTransitions,
            int endlessCompletedLoops);
        bool TryConsumeForRejoin(string persistentKey, out StasisPlayerRecord record);
        void MigrateCheckpoint(uint oldConnectionId, uint newConnectionId);
        void MarkPendingWorldReplay(uint connectionId);
        bool TryConsumePendingWorldReplay(uint connectionId);

        bool IsInStasis(uint connectionId);
        bool HasActiveStasisPlayers();
        IReadOnlyList<StasisPlayerRecord> GetActiveRecords();

        void MarkRemotePlayerEnteredStasis(uint connectionId);
        void ClearRemotePlayerStasis(uint connectionId);

        void SetPendingStasisRejoin(PlayerRejoinedFromStasis data);
        void ClearPendingStasisRejoin();
        void StartRejoinGrace(float seconds);

        void ResetForQuickRestart();
        void Reset();
    }

    public class PlayerStasisService : IPlayerStasisService
    {
        private readonly IPlayerManagerService playerManagerService;
        private readonly INetTransport udpClientService;
        private readonly StasisRegistry registry = new StasisRegistry();

        private readonly HashSet<uint> remoteStasisIds = new HashSet<uint>();
        private readonly Dictionary<uint, PlayerProgressCheckpoint> checkpointsByConnectionId = new Dictionary<uint, PlayerProgressCheckpoint>();
        private readonly HashSet<uint> pendingWorldReplayConnections = new HashSet<uint>();

        private readonly List<WeaponCheckpointEntry> localWeaponHistory = new List<WeaponCheckpointEntry>();
        private readonly List<TomeCheckpointEntry> localTomeHistory = new List<TomeCheckpointEntry>();

        private float checkpointTimer;
        private bool checkpointDirty;
        private bool immediateCheckpointRequested;
        private float expiryPollTimer;
        private float rejoinGraceRemaining;

        public PlayerStasisService(
            IPlayerManagerService playerManagerService,
            INetTransport udpClientService)
        {
            this.playerManagerService = playerManagerService;
            this.udpClientService = udpClientService;
            LocalReconnectToken = Guid.NewGuid().ToString("N");
        }

        public bool HasPendingStasisRejoin => PendingRejoinData != null;
        public PlayerRejoinedFromStasis PendingRejoinData { get; private set; }
        public bool IsRestoringRejoinProgress { get; set; }
        public bool IsLocalPlayerInRejoinGrace => rejoinGraceRemaining > 0f;
        public bool IsStasisEnabled => (ModConfig.StasisTimeoutSeconds?.Value ?? 600) > 0;
        public string LocalReconnectToken { get; private set; }

        public void RecordLocalWeaponUpgrade(
            EWeapon weapon,
            int resultingLevel,
            Il2CppSystem.Collections.Generic.List<StatModifier> upgradeOffer)
        {
            if (IsRestoringRejoinProgress)
            {
                return;
            }

            var upgrades = ConvertStatModifiers(upgradeOffer);
            localWeaponHistory.Add(new WeaponCheckpointEntry
            {
                WeaponId = (int)weapon,
                Level = Math.Max(1, resultingLevel),
                Upgrades = upgrades
            });

            MarkCheckpointDirty(immediate: true);
        }

        public void RecordLocalTomeUpgrade(
            ETome tome,
            int resultingLevel,
            ERarity rarity,
            Il2CppSystem.Collections.Generic.List<StatModifier> upgradeOffer)
        {
            if (IsRestoringRejoinProgress)
            {
                return;
            }

            var upgrades = ConvertStatModifiers(upgradeOffer);
            localTomeHistory.Add(new TomeCheckpointEntry
            {
                TomeId = (int)tome,
                Level = Math.Max(1, resultingLevel),
                Rarity = (int)rarity,
                Upgrades = upgrades
            });

            MarkCheckpointDirty(immediate: true);
        }

        public void MarkCheckpointDirty(bool immediate = false)
        {
            if (IsRestoringRejoinProgress)
            {
                return;
            }

            checkpointDirty = true;
            if (immediate)
            {
                immediateCheckpointRequested = true;
            }
        }

        public void Tick(float unscaledDeltaTime, Action<StasisPlayerRecord> onExpired)
        {
            if (unscaledDeltaTime > 0f && rejoinGraceRemaining > 0f)
            {
                rejoinGraceRemaining = Math.Max(0f, rejoinGraceRemaining - unscaledDeltaTime);
            }

            var sync = Plugin.Services?.GetService<ISynchronizationService>();
            if (sync == null || !sync.HasNetplaySessionInitialized())
            {
                return;
            }

            if (sync.IsServerMode() == true)
            {
                expiryPollTimer += unscaledDeltaTime;
                if (expiryPollTimer >= 1f)
                {
                    expiryPollTimer = 0f;
                    var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var expired = registry.PruneExpired(nowMs);
                    if (expired != null && expired.Count > 0)
                    {
                        for (int i = 0; i < expired.Count; i++)
                        {
                            var record = expired[i];
                            remoteStasisIds.Remove(record.OriginalConnectionId);
                            checkpointsByConnectionId.Remove(record.OriginalConnectionId);
                            onExpired?.Invoke(record);
                        }
                    }
                }
            }

            if (!sync.HasNetplaySessionStarted() || sync.IsLoadingNextLevel() || IsRestoringRejoinProgress)
            {
                return;
            }

            checkpointTimer += unscaledDeltaTime;
            var shouldUpload =
                (immediateCheckpointRequested && checkpointTimer >= 0.4f)
                || (checkpointDirty && checkpointTimer >= 1.5f)
                || checkpointTimer >= Tunables.STASIS_CHECKPOINT_INTERVAL_SECONDS;

            if (!shouldUpload)
            {
                return;
            }

            checkpointTimer = 0f;
            checkpointDirty = false;
            immediateCheckpointRequested = false;

            var endless = Plugin.Services?.GetService<IEndlessRunService>();
            var checkpoint = BuildLocalCheckpoint(
                sync.GetCurrentStageIndex(),
                endless?.Transitions ?? 0,
                endless?.CompletedLoops ?? 0);

            if (checkpoint == null)
            {
                return;
            }

            if (sync.IsServerMode() == true)
            {
                checkpointsByConnectionId[checkpoint.ConnectionId] = checkpoint;
            }
            else
            {
                udpClientService.SendToHost(checkpoint, NetDelivery.ReliableOrdered);
            }
        }

        public PlayerProgressCheckpoint BuildLocalCheckpoint(int stageIndex, int endlessTransitions, int endlessCompletedLoops)
        {
            var localPlayer = playerManagerService.GetLocalPlayer();
            if (localPlayer == null)
            {
                return null;
            }

            var inv = GameManager.Instance?.player?.inventory;
            if (inv == null)
            {
                return null;
            }

            var weapons = new List<WeaponCheckpointEntry>(localWeaponHistory.Count);
            foreach (var entry in localWeaponHistory)
            {
                weapons.Add(new WeaponCheckpointEntry
                {
                    WeaponId = entry.WeaponId,
                    Level = entry.Level,
                    Upgrades = entry.Upgrades != null
                        ? new List<StatModifierModel>(entry.Upgrades)
                        : new List<StatModifierModel>()
                });
            }

            // Ensure any unrecorded weapon levels (e.g. starting weapon) are captured cleanly.
            if (inv.weaponInventory?.weapons != null)
            {
                foreach (var wKey in inv.weaponInventory.weapons.Keys)
                {
                    var weaponObj = inv.weaponInventory.weapons[wKey];
                    var liveLevel = weaponObj != null ? weaponObj.level : 1;
                    var maxRecorded = 0;
                    for (int i = 0; i < weapons.Count; i++)
                    {
                        if (weapons[i].WeaponId == (int)wKey && weapons[i].Level > maxRecorded)
                        {
                            maxRecorded = weapons[i].Level;
                        }
                    }

                    for (int lvl = maxRecorded + 1; lvl <= liveLevel; lvl++)
                    {
                        weapons.Add(new WeaponCheckpointEntry
                        {
                            WeaponId = (int)wKey,
                            Level = lvl,
                            Upgrades = new List<StatModifierModel>()
                        });
                    }
                }
            }

            var tomes = new List<TomeCheckpointEntry>(localTomeHistory.Count);
            foreach (var entry in localTomeHistory)
            {
                tomes.Add(new TomeCheckpointEntry
                {
                    TomeId = entry.TomeId,
                    Level = entry.Level,
                    Rarity = entry.Rarity,
                    Upgrades = entry.Upgrades != null
                        ? new List<StatModifierModel>(entry.Upgrades)
                        : new List<StatModifierModel>()
                });
            }

            if (inv.tomeInventory?.tomeLevels != null)
            {
                foreach (var tKey in inv.tomeInventory.tomeLevels.Keys)
                {
                    var liveLevel = inv.tomeInventory.tomeLevels[tKey];
                    var maxRecorded = 0;
                    for (int i = 0; i < tomes.Count; i++)
                    {
                        if (tomes[i].TomeId == (int)tKey && tomes[i].Level > maxRecorded)
                        {
                            maxRecorded = tomes[i].Level;
                        }
                    }

                    for (int lvl = maxRecorded + 1; lvl <= liveLevel; lvl++)
                    {
                        tomes.Add(new TomeCheckpointEntry
                        {
                            TomeId = (int)tKey,
                            Level = lvl,
                            Rarity = 0,
                            Upgrades = new List<StatModifierModel>()
                        });
                    }
                }
            }

            var items = new List<ItemCheckpointEntry>();
            if (inv.itemInventory?.items != null)
            {
                foreach (var iKey in inv.itemInventory.items.Keys)
                {
                    var amount = inv.itemInventory.GetAmount(iKey);
                    if (amount > 0)
                    {
                        items.Add(new ItemCheckpointEntry
                        {
                            ItemId = (int)iKey,
                            Count = amount
                        });
                    }
                }
            }

            return new PlayerProgressCheckpoint
            {
                ConnectionId = localPlayer.ConnectionId,
                Level = inv.playerXp != null ? inv.playerXp.level : 1,
                Xp = inv.playerXp != null ? inv.playerXp.xp : 0,
                LeftOverXp = inv.playerXp != null ? inv.playerXp.leftOverXp : 0f,
                Gold = inv.goldInt,
                Character = localPlayer.Character,
                Skin = localPlayer.Skin ?? string.Empty,
                Hat = localPlayer.Hat,
                Weapons = weapons,
                Tomes = tomes,
                Items = items,
                StageIndex = stageIndex,
                EndlessTransitions = endlessTransitions,
                EndlessCompletedLoops = endlessCompletedLoops
            };
        }

        public void OnReceivedPlayerProgressCheckpoint(PlayerProgressCheckpoint checkpoint)
        {
            if (checkpoint == null || checkpoint.ConnectionId == 0)
            {
                return;
            }

            checkpointsByConnectionId[checkpoint.ConnectionId] = checkpoint;
        }

        public PlayerProgressCheckpoint GetStoredCheckpoint(uint connectionId)
        {
            return checkpointsByConnectionId.TryGetValue(connectionId, out var cp) ? cp : null;
        }

        public StasisPlayerRecord EnterStasisOnHost(
            string persistentKey,
            uint connectionId,
            Player player,
            bool wasDeadBeforeDisconnect,
            int stageIndex,
            int endlessTransitions,
            int endlessCompletedLoops)
        {
            if (!IsStasisEnabled)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(persistentKey))
            {
                persistentKey = $"conn:{connectionId}";
            }

            if (!checkpointsByConnectionId.TryGetValue(connectionId, out var checkpoint) || checkpoint == null)
            {
                checkpoint = new PlayerProgressCheckpoint
                {
                    ConnectionId = connectionId,
                    Character = player?.Character ?? 0,
                    Skin = player?.Skin ?? string.Empty,
                    Hat = player?.Hat ?? 0,
                    Level = 1,
                    StageIndex = stageIndex,
                    EndlessTransitions = endlessTransitions,
                    EndlessCompletedLoops = endlessCompletedLoops
                };
            }

            var configuredTimeout = ModConfig.StasisTimeoutSeconds?.Value ?? 600;
            var timeoutSeconds = Math.Max(15, configuredTimeout);
            var record = new StasisPlayerRecord
            {
                PersistentKey = persistentKey,
                OriginalConnectionId = connectionId,
                PlayerName = player?.Name ?? $"Player {connectionId}",
                Character = player?.Character ?? checkpoint.Character,
                Skin = player?.Skin ?? checkpoint.Skin ?? string.Empty,
                Hat = player?.Hat ?? checkpoint.Hat,
                EnteredStasisUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                TimeoutSeconds = timeoutSeconds,
                WasDeadBeforeDisconnect = wasDeadBeforeDisconnect,
                Checkpoint = checkpoint
            };

            registry.EnterStasis(record);
            remoteStasisIds.Add(connectionId);
            return record;
        }

        public bool TryConsumeForRejoin(string persistentKey, out StasisPlayerRecord record)
        {
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var ok = registry.TryConsumeForRejoin(persistentKey, nowMs, out record);
            if (ok && record != null)
            {
                remoteStasisIds.Remove(record.OriginalConnectionId);
            }
            return ok;
        }

        public void MigrateCheckpoint(uint oldConnectionId, uint newConnectionId)
        {
            if (oldConnectionId == newConnectionId)
            {
                return;
            }

            if (checkpointsByConnectionId.TryGetValue(oldConnectionId, out var cp))
            {
                checkpointsByConnectionId.Remove(oldConnectionId);
                cp.ConnectionId = newConnectionId;
                checkpointsByConnectionId[newConnectionId] = cp;
            }
        }

        public void MarkPendingWorldReplay(uint connectionId)
        {
            pendingWorldReplayConnections.Add(connectionId);
        }

        public bool TryConsumePendingWorldReplay(uint connectionId)
        {
            return pendingWorldReplayConnections.Remove(connectionId);
        }

        public bool IsInStasis(uint connectionId)
        {
            return registry.IsInStasis(connectionId) || remoteStasisIds.Contains(connectionId);
        }

        public bool HasActiveStasisPlayers()
        {
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return registry.HasActiveStasisPlayers(nowMs) || remoteStasisIds.Count > 0;
        }

        public IReadOnlyList<StasisPlayerRecord> GetActiveRecords()
        {
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return registry.GetActiveRecords(nowMs);
        }

        public void MarkRemotePlayerEnteredStasis(uint connectionId)
        {
            if (connectionId != 0)
            {
                remoteStasisIds.Add(connectionId);
            }
        }

        public void ClearRemotePlayerStasis(uint connectionId)
        {
            remoteStasisIds.Remove(connectionId);
        }

        public void SetPendingStasisRejoin(PlayerRejoinedFromStasis data)
        {
            PendingRejoinData = data;
        }

        public void ClearPendingStasisRejoin()
        {
            PendingRejoinData = null;
        }

        public void StartRejoinGrace(float seconds)
        {
            rejoinGraceRemaining = Math.Max(rejoinGraceRemaining, seconds);
        }

        public void ResetForQuickRestart()
        {
            registry.Clear();
            remoteStasisIds.Clear();
            checkpointsByConnectionId.Clear();
            pendingWorldReplayConnections.Clear();
            localWeaponHistory.Clear();
            localTomeHistory.Clear();
            PendingRejoinData = null;
            IsRestoringRejoinProgress = false;
            rejoinGraceRemaining = 0f;
            checkpointTimer = 0f;
            checkpointDirty = false;
            immediateCheckpointRequested = false;
            expiryPollTimer = 0f;
        }

        public void Reset()
        {
            ResetForQuickRestart();
        }

        private static List<StatModifierModel> ConvertStatModifiers(Il2CppSystem.Collections.Generic.List<StatModifier> upgradeOffer)
        {
            var list = new List<StatModifierModel>();
            if (upgradeOffer == null)
            {
                return list;
            }

            foreach (var modifier in upgradeOffer)
            {
                if (modifier == null)
                {
                    continue;
                }

                list.Add(new StatModifierModel
                {
                    StatType = (int)modifier.stat,
                    Value = modifier.modification,
                    ModificationType = (int)modifier.modifyType
                });
            }

            return list;
        }
    }
}
