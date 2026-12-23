using System.Buffers.Binary;
using System.Text;
using MemoryPack;
using OmniBonk.Common.Messages;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Models;
using OmniBonk.Common.Stats;

namespace OmniBonk.Common.Tests;

public sealed class WireSerializationTests
{
    private static T RoundTripUnion<T>(T message) where T : class, IGameNetworkMessage
    {
        var bytes = MemoryPackSerializer.Serialize<IGameNetworkMessage>(message);
        var decoded = MemoryPackSerializer.Deserialize<IGameNetworkMessage>(bytes);
        Assert.NotNull(decoded);
        return Assert.IsType<T>(decoded);
    }

    [Fact]
    public void ProtocolHello_RoundTripsWithGameVersion()
    {
        var msg = new ProtocolHello
        {
            ConnectionId = 42u,
            ProtocolVersion = Protocol.Version,
            ModVersion = "1.3.0",
            GameVersion = "1.0.21750826"
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(42u, decoded.ConnectionId);
        Assert.Equal(Protocol.Version, decoded.ProtocolVersion);
        Assert.Equal("1.3.0", decoded.ModVersion);
        Assert.Equal("1.0.21750826", decoded.GameVersion);
    }

    [Fact]
    public void ProtocolHello_LegacyThreeFieldPayload_FailsDeserialization()
    {
        // Legacy v1.0.2 ProtocolHello layout: 3 members (uint ConnectionId, int ProtocolVersion, string ModVersion)
        var modBytes = Encoding.UTF8.GetBytes("1.0.2");
        var legacyBytes = new byte[1 + 4 + 4 + 4 + modBytes.Length];
        legacyBytes[0] = 3; // MemoryPack object header: 3 members
        BinaryPrimitives.WriteUInt32LittleEndian(legacyBytes.AsSpan(1, 4), 10u);
        BinaryPrimitives.WriteInt32LittleEndian(legacyBytes.AsSpan(5, 4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(legacyBytes.AsSpan(9, 4), modBytes.Length);
        Buffer.BlockCopy(modBytes, 0, legacyBytes, 13, modBytes.Length);

        Assert.Throws<MemoryPackSerializationException>(() =>
            MemoryPackSerializer.Deserialize<ProtocolHello>(legacyBytes));
    }

    [Fact]
    public void Introduced_RoundTripsWithReconnectToken()
    {
        var msg = new Introduced
        {
            ConnectionId = 777u,
            Name = "PlayerOne",
            IsHost = true,
            ReconnectToken = "steam:76561198000000001"
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(777u, decoded.ConnectionId);
        Assert.Equal("PlayerOne", decoded.Name);
        Assert.True(decoded.IsHost);
        Assert.Equal("steam:76561198000000001", decoded.ReconnectToken);
    }

    [Fact]
    public void WorldPingPlaced_Tag93_RoundTripsBothNullableAndNonNullTargets()
    {
        var withTarget = new WorldPingPlaced
        {
            SenderId = 12u,
            PingSequence = 5u,
            Kind = WorldPingKind.Boss,
            TargetSource = WorldPingTargetSource.Enemy,
            Position = new QuantizedVector3 { QuantizedX = 120, QuantizedY = -45, QuantizedZ = 330 },
            TargetNetplayId = 9001u,
            Label = "Босс",
            IsFromGhost = true
        };

        var decoded1 = RoundTripUnion(withTarget);
        Assert.Equal(12u, decoded1.SenderId);
        Assert.Equal(5u, decoded1.PingSequence);
        Assert.Equal(WorldPingKind.Boss, decoded1.Kind);
        Assert.Equal(WorldPingTargetSource.Enemy, decoded1.TargetSource);
        Assert.Equal((short)120, decoded1.Position.QuantizedX);
        Assert.Equal((short)-45, decoded1.Position.QuantizedY);
        Assert.Equal((short)330, decoded1.Position.QuantizedZ);
        Assert.Equal(9001u, decoded1.TargetNetplayId);
        Assert.Equal("Босс", decoded1.Label);
        Assert.True(decoded1.IsFromGhost);

        var locationPing = new WorldPingPlaced
        {
            SenderId = 1u,
            PingSequence = 1u,
            Kind = WorldPingKind.Location,
            TargetSource = WorldPingTargetSource.None,
            Position = new QuantizedVector3 { QuantizedX = 1, QuantizedY = 2, QuantizedZ = 3 },
            TargetNetplayId = null,
            Label = string.Empty,
            IsFromGhost = false
        };

        var decoded2 = RoundTripUnion(locationPing);
        Assert.Null(decoded2.TargetNetplayId);
        Assert.False(decoded2.IsFromGhost);
    }

    [Fact]
    public void TeamRunSummaryBroadcast_Tag94_RoundTrips()
    {
        var msg = new TeamRunSummaryBroadcast
        {
            RunDurationSeconds = 512.5,
            IsVictory = true,
            MvpConnectionId = 10u,
            Rows = new List<TeamPlayerRunSummaryRow>
            {
                new()
                {
                    ConnectionId = 10u,
                    PlayerName = "Alice",
                    Character = 2u,
                    TitleKind = TeamRunTitleKind.Mvp,
                    TitleText = "MVP забега",
                    IsMvp = true,
                    Score = 1.95,
                    TotalDamage = 123456.7,
                    BossDamage = 45000.0,
                    Kills = 320,
                    BossKills = 2,
                    Deaths = 0,
                    RevivesPerformed = 1,
                    ChestsOpened = 7,
                    ItemsCollected = 14,
                    ShrinesCompleted = 3
                }
            }
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(512.5, decoded.RunDurationSeconds);
        Assert.True(decoded.IsVictory);
        Assert.Equal(10u, decoded.MvpConnectionId);
        var row = Assert.Single(decoded.Rows);
        Assert.Equal("Alice", row.PlayerName);
        Assert.Equal(TeamRunTitleKind.Mvp, row.TitleKind);
        Assert.Equal("MVP забега", row.TitleText);
        Assert.True(row.IsMvp);
        Assert.Equal(123456.7, row.TotalDamage);
    }

    [Fact]
    public void QuickRestartRequested_Tag95_RoundTrips()
    {
        var msg = new QuickRestartRequested
        {
            NewSeed = 987654,
            MapData = 3,
            StageData = "Desert_Stage_2",
            MapTierIndex = 2,
            MusicTrackIndex = 4,
            ChallengeName = "Speedrun",
            EndlessRun = true
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(987654, decoded.NewSeed);
        Assert.Equal(3, decoded.MapData);
        Assert.Equal("Desert_Stage_2", decoded.StageData);
        Assert.Equal(2, decoded.MapTierIndex);
        Assert.Equal(4, decoded.MusicTrackIndex);
        Assert.Equal("Speedrun", decoded.ChallengeName);
        Assert.True(decoded.EndlessRun);
    }

    [Fact]
    public void TeamPauseStateChanged_Tag96_RoundTrips()
    {
        var msg = new TeamPauseStateChanged
        {
            IsPaused = true,
            TriggeredById = 1u,
            TriggeredByName = "HostPlayer",
            Reason = "TeamPause",
            VotedConnectionIds = new[] { 1u, 2u },
            RequiredVoters = 3
        };

        var decoded = RoundTripUnion(msg);
        Assert.True(decoded.IsPaused);
        Assert.Equal(1u, decoded.TriggeredById);
        Assert.Equal("HostPlayer", decoded.TriggeredByName);
        Assert.Equal("TeamPause", decoded.Reason);
        Assert.Equal(new[] { 1u, 2u }, decoded.VotedConnectionIds);
        Assert.Equal(3, decoded.RequiredVoters);
    }

    [Fact]
    public void BuybackRequest_Tag100_RoundTrips()
    {
        var msg = new BuybackRequest
        {
            PlayerId = 42u,
            Cost = 890,
            Level = 15,
            TotalItems = 13
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(42u, decoded.PlayerId);
        Assert.Equal(890, decoded.Cost);
        Assert.Equal(15, decoded.Level);
        Assert.Equal(13, decoded.TotalItems);
    }

    [Fact]
    public void PlayerRespawned_RoundTripsBuybackFields()
    {
        var normal = RoundTripUnion(new PlayerRespawned
        {
            OwnerId = 7u,
            Position = new QuantizedVector3 { QuantizedX = 10, QuantizedY = 20, QuantizedZ = 30 }
        });
        Assert.False(normal.IsBuyback);
        Assert.Equal(0, normal.BuybackCost);

        var buyback = RoundTripUnion(new PlayerRespawned
        {
            OwnerId = 7u,
            Position = new QuantizedVector3 { QuantizedX = -15, QuantizedY = 5, QuantizedZ = 25 },
            IsBuyback = true,
            BuybackCost = 1115
        });
        Assert.Equal(7u, buyback.OwnerId);
        Assert.True(buyback.IsBuyback);
        Assert.Equal(1115, buyback.BuybackCost);
    }

    [Fact]
    public void SpawnedObject_RoundTripsIsGoldenShrine()
    {
        var nullFlag = RoundTripUnion(new SpawnedObject
        {
            Id = 1u,
            PrefabName = "ChargeShrine",
            SpecificData = new Specific { ShadyGuyRarity = 2, IsGoldenShrine = null }
        });
        Assert.Equal(2, nullFlag.SpecificData.ShadyGuyRarity);
        Assert.Null(nullFlag.SpecificData.IsGoldenShrine);

        var golden = RoundTripUnion(new SpawnedObject
        {
            Id = 2u,
            PrefabName = "ChargeShrine",
            SpecificData = new Specific { ShadyGuyRarity = 0, IsGoldenShrine = true }
        });
        Assert.True(golden.SpecificData.IsGoldenShrine);

        var regular = RoundTripUnion(new SpawnedObject
        {
            Id = 3u,
            PrefabName = "ChargeShrine",
            SpecificData = new Specific { ShadyGuyRarity = 0, IsGoldenShrine = false }
        });
        Assert.False(regular.SpecificData.IsGoldenShrine);
    }

    [Fact]
    public void PlayerProgressCheckpoint_Tag97_RoundTrips()
    {
        var msg = new PlayerProgressCheckpoint
        {
            ConnectionId = 55u,
            Level = 18,
            Xp = 4200,
            LeftOverXp = 12.5f,
            Gold = 999,
            Character = 4u,
            Skin = "gold_skin",
            Hat = 7u,
            StageIndex = 2,
            EndlessTransitions = 1,
            EndlessCompletedLoops = 0,
            Weapons = new List<WeaponCheckpointEntry>
            {
                new()
                {
                    WeaponId = 10,
                    Level = 5,
                    Upgrades = new List<StatModifierModel>
                    {
                        new() { StatType = 1, Value = 0.25f, ModificationType = 2 }
                    }
                }
            },
            Tomes = new List<TomeCheckpointEntry>
            {
                new()
                {
                    TomeId = 3,
                    Level = 4,
                    Rarity = 2,
                    Upgrades = new List<StatModifierModel>
                    {
                        new() { StatType = 4, Value = 15f, ModificationType = 0 }
                    }
                }
            },
            Items = new List<ItemCheckpointEntry>
            {
                new() { ItemId = 21, Count = 3 }
            }
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(55u, decoded.ConnectionId);
        Assert.Equal(18, decoded.Level);
        Assert.Equal(4200, decoded.Xp);
        Assert.Equal(12.5f, decoded.LeftOverXp);
        Assert.Equal(999, decoded.Gold);
        Assert.Equal(4u, decoded.Character);
        Assert.Equal("gold_skin", decoded.Skin);
        Assert.Equal(7u, decoded.Hat);
        Assert.Equal(2, decoded.StageIndex);
        Assert.Equal(1, decoded.EndlessTransitions);
        var weapon = Assert.Single(decoded.Weapons);
        Assert.Equal(10, weapon.WeaponId);
        Assert.Equal(5, weapon.Level);
        Assert.Equal(0.25f, Assert.Single(weapon.Upgrades).Value);
        var tome = Assert.Single(decoded.Tomes);
        Assert.Equal(3, tome.TomeId);
        Assert.Equal(2, tome.Rarity);
        var item = Assert.Single(decoded.Items);
        Assert.Equal(21, item.ItemId);
        Assert.Equal(3, item.Count);
    }

    [Fact]
    public void PlayerEnteredStasis_Tag98_RoundTrips()
    {
        var msg = new PlayerEnteredStasis
        {
            ConnectionId = 88u,
            PlayerName = "Bob",
            TimeoutSeconds = 600
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(88u, decoded.ConnectionId);
        Assert.Equal("Bob", decoded.PlayerName);
        Assert.Equal(600, decoded.TimeoutSeconds);
    }

    [Fact]
    public void PlayerRejoinedFromStasis_Tag99_RoundTrips()
    {
        var msg = new PlayerRejoinedFromStasis
        {
            ConnectionId = 88u,
            PreviousConnectionId = 88u,
            PlayerName = "Bob",
            MapData = 1,
            StageData = "Forest_Stage_1",
            MapTierIndex = 1,
            MusicTrackIndex = 2,
            ChallengeName = "",
            Seed = 112233,
            StageIndex = 1,
            StageTimer = 145.2f,
            RunTimer = 445.2f,
            FinalSwarmTimer = 0f,
            DifficultyTimer = 300f,
            CryptTimer = 0f,
            IsDungeonTimerStarted = false,
            EnabledSharedExperience = true,
            EndlessActive = true,
            EndlessTransitions = 2,
            EndlessCompletedLoops = 1,
            RosterPlayers = new List<Player>
            {
                new() { ConnectionId = 1u, IsHost = true, Name = "Host", Character = 0u, Hp = 95, MaxHp = 100 },
                new() { ConnectionId = 88u, IsHost = false, Name = "Bob", Character = 3u, Hp = 80, MaxHp = 120 }
            },
            Checkpoint = new PlayerProgressCheckpoint
            {
                ConnectionId = 88u,
                Level = 12,
                Gold = 350,
                Items = new List<ItemCheckpointEntry> { new() { ItemId = 5, Count = 2 } }
            },
            SpawnPosition = new QuantizedVector3 { QuantizedX = 50, QuantizedY = 10, QuantizedZ = -40 }
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(88u, decoded.ConnectionId);
        Assert.Equal(88u, decoded.PreviousConnectionId);
        Assert.Equal("Bob", decoded.PlayerName);
        Assert.Equal("Forest_Stage_1", decoded.StageData);
        Assert.Equal(112233, decoded.Seed);
        Assert.Equal(145.2f, decoded.StageTimer);
        Assert.True(decoded.EnabledSharedExperience);
        Assert.True(decoded.EndlessActive);
        Assert.Equal(2, decoded.EndlessTransitions);
        Assert.Equal(1, decoded.EndlessCompletedLoops);
        Assert.Equal(2, decoded.RosterPlayers.Count);
        Assert.Equal(12, decoded.Checkpoint.Level);
        Assert.Equal(350, decoded.Checkpoint.Gold);
        Assert.Equal((short)50, decoded.SpawnPosition.QuantizedX);
        Assert.Equal((short)-40, decoded.SpawnPosition.QuantizedZ);
    }

    [Fact]
    public void NewWireMessages_EmptyAndNullStrings_RoundTripSafely()
    {
        var emptyHello = RoundTripUnion(new ProtocolHello());
        Assert.Equal(string.Empty, emptyHello.ModVersion);
        Assert.Equal(string.Empty, emptyHello.GameVersion);

        var nullHello = RoundTripUnion(new ProtocolHello
        {
            ConnectionId = 1u,
            ProtocolVersion = Protocol.Version,
            ModVersion = null!,
            GameVersion = null!
        });
        Assert.Null(nullHello.ModVersion);
        Assert.Null(nullHello.GameVersion);

        var nullPing = RoundTripUnion(new WorldPingPlaced
        {
            SenderId = 2u,
            Position = new QuantizedVector3
            {
                QuantizedX = short.MinValue,
                QuantizedY = 0,
                QuantizedZ = short.MaxValue
            },
            TargetNetplayId = uint.MaxValue,
            Label = null!
        });
        Assert.Null(nullPing.Label);
        Assert.Equal(uint.MaxValue, nullPing.TargetNetplayId);
        Assert.Equal(short.MinValue, nullPing.Position.QuantizedX);
        Assert.Equal(short.MaxValue, nullPing.Position.QuantizedZ);

        var emptyRestart = RoundTripUnion(new QuickRestartRequested());
        Assert.Equal(string.Empty, emptyRestart.StageData);
        Assert.Equal(string.Empty, emptyRestart.ChallengeName);

        var emptyPause = RoundTripUnion(new TeamPauseStateChanged());
        Assert.Equal(string.Empty, emptyPause.TriggeredByName);
        Assert.Equal(string.Empty, emptyPause.Reason);

        var emptyStasis = RoundTripUnion(new PlayerEnteredStasis());
        Assert.Equal(string.Empty, emptyStasis.PlayerName);

        var emptyCheckpoint = RoundTripUnion(new PlayerProgressCheckpoint());
        Assert.Equal(string.Empty, emptyCheckpoint.Skin);
        Assert.Empty(emptyCheckpoint.Weapons);
        Assert.Empty(emptyCheckpoint.Tomes);
        Assert.Empty(emptyCheckpoint.Items);
    }

    [Fact]
    public void PlayerRejoinedFromStasis_LargePayload_RoundTripsCompletely()
    {
        var weapons = Enumerable.Range(1, 6).Select(w => new WeaponCheckpointEntry
        {
            WeaponId = w * 10,
            Level = w + 2,
            Upgrades = Enumerable.Range(1, 5).Select(u => new StatModifierModel
            {
                StatType = u,
                Value = u * 1.25f,
                ModificationType = u % 3
            }).ToList()
        }).ToList();

        var tomes = Enumerable.Range(1, 6).Select(t => new TomeCheckpointEntry
        {
            TomeId = t * 100,
            Level = t + 1,
            Rarity = t % 4,
            Upgrades = Enumerable.Range(1, 4).Select(u => new StatModifierModel
            {
                StatType = u + 10,
                Value = u * 0.5f,
                ModificationType = 1
            }).ToList()
        }).ToList();

        var items = Enumerable.Range(1, 30).Select(i => new ItemCheckpointEntry
        {
            ItemId = i,
            Count = i * 2
        }).ToList();

        var roster = Enumerable.Range(1, 8).Select(p => new Player
        {
            ConnectionId = (uint)p,
            IsHost = p == 1,
            Character = (uint)(p % 5),
            Skin = $"skin_{p}",
            IsReady = true,
            Name = $"Игрок_{p}_🎮",
            Hp = 100u + (uint)p,
            MaxHp = 200u,
            Hat = (uint)p
        }).ToList();

        var msg = new PlayerRejoinedFromStasis
        {
            ConnectionId = 8u,
            PreviousConnectionId = 4u,
            PlayerName = "Игрок_4_🎮",
            MapData = 5,
            StageData = new string('S', 256),
            MapTierIndex = 3,
            MusicTrackIndex = 7,
            ChallengeName = "Challenge_ОченьДлинноеНазвание_123",
            Seed = int.MaxValue,
            StageIndex = 4,
            StageTimer = 321.75f,
            RunTimer = 1543.5f,
            FinalSwarmTimer = 60.25f,
            DifficultyTimer = 900.125f,
            CryptTimer = 45.5f,
            IsDungeonTimerStarted = true,
            EnabledSharedExperience = true,
            EndlessActive = true,
            EndlessTransitions = 5,
            EndlessCompletedLoops = 2,
            RosterPlayers = roster,
            Checkpoint = new PlayerProgressCheckpoint
            {
                ConnectionId = 4u,
                Level = 42,
                Xp = 99999,
                LeftOverXp = 77.5f,
                Gold = 123456,
                Character = 3u,
                Skin = "void_skin",
                Hat = 9u,
                Weapons = weapons,
                Tomes = tomes,
                Items = items,
                StageIndex = 4,
                EndlessTransitions = 5,
                EndlessCompletedLoops = 2
            },
            SpawnPosition = new QuantizedVector3 { QuantizedX = 1234, QuantizedY = -567, QuantizedZ = 8901 }
        };

        var decoded = RoundTripUnion(msg);
        Assert.Equal(8, decoded.RosterPlayers.Count);
        Assert.Equal("Игрок_8_🎮", decoded.RosterPlayers[7].Name);
        Assert.Equal(6, decoded.Checkpoint.Weapons.Count);
        Assert.All(decoded.Checkpoint.Weapons, w => Assert.Equal(5, w.Upgrades.Count));
        Assert.Equal(6, decoded.Checkpoint.Tomes.Count);
        Assert.All(decoded.Checkpoint.Tomes, t => Assert.Equal(4, t.Upgrades.Count));
        Assert.Equal(30, decoded.Checkpoint.Items.Count);
        Assert.Equal(30 * 2, decoded.Checkpoint.Items[29].Count);
        Assert.Equal(new string('S', 256), decoded.StageData);
        Assert.Equal(int.MaxValue, decoded.Seed);
    }

    [Fact]
    public void ProtocolHello_UnionWrappedLegacyAndTruncatedBuffers_FailWithMemoryPackSerializationException()
    {
        // Legacy 3-member ProtocolHello wrapped in IGameNetworkMessage union tag 83 (0x53)
        var modBytes = Encoding.UTF8.GetBytes("1.0.2");
        var unionLegacy = new byte[1 + 1 + 4 + 4 + 4 + modBytes.Length];
        unionLegacy[0] = 83; // MemoryPackUnion tag for ProtocolHello
        unionLegacy[1] = 3;  // Legacy 3 members
        BinaryPrimitives.WriteUInt32LittleEndian(unionLegacy.AsSpan(2, 4), 10u);
        BinaryPrimitives.WriteInt32LittleEndian(unionLegacy.AsSpan(6, 4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(unionLegacy.AsSpan(10, 4), modBytes.Length);
        Buffer.BlockCopy(modBytes, 0, unionLegacy, 14, modBytes.Length);

        Assert.Throws<MemoryPackSerializationException>(() =>
            MemoryPackSerializer.Deserialize<IGameNetworkMessage>(unionLegacy));

        // Truncated modern ProtocolHello buffer (cut off mid-payload)
        var validBytes = MemoryPackSerializer.Serialize<IGameNetworkMessage>(new ProtocolHello
        {
            ConnectionId = 1u,
            ProtocolVersion = Protocol.Version,
            ModVersion = "1.3.0",
            GameVersion = "1.0.21750826"
        });

        Assert.Throws<MemoryPackSerializationException>(() =>
            MemoryPackSerializer.Deserialize<IGameNetworkMessage>(validBytes.AsSpan(0, 6)));
        Assert.Throws<MemoryPackSerializationException>(() =>
            MemoryPackSerializer.Deserialize<ProtocolHello>(Array.Empty<byte>()));
    }
}
