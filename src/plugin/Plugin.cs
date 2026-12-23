using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Managers;
using Assets.Scripts.Game.MapGeneration.MapEvents;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Inventory__Items__Pickups.Stats;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Menu.Shop;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Inventory__Items__Pickups.Xp_and_Levels;
using OmniBonk.Common;
using OmniBonk.Common.Models;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Scripts;
using OmniBonk.Scripts.Button;
using OmniBonk.Scripts.Enemies;
using OmniBonk.Scripts.Interactables;
using OmniBonk.Scripts.Modal;
using OmniBonk.Scripts.NetPlayer;
using OmniBonk.Scripts.Ping;
using OmniBonk.Scripts.Snapshot;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace OmniBonk
{
    public enum DistanceToPlayer
    {
        Close,
        Medium,
        Far
    }

    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    // Pre-1.0 GUID: both builds installed would run every patch twice.
    [BepInIncompatibility("MegabonkTogether")]
    public class Plugin : BasePlugin
    {
        public static Plugin Instance = null!;
        public NetworkHandler NetworkHandler = null;
        public Dictionary<ECharacter, RawImage> CharactersIcon = [];
        public NetPlayersDisplayer NetPlayersDisplayer = null;
        public CameraSwitcher CameraSwitcher = null;
        public WorldPingController WorldPingController = null;
        public PlayTogetherButton PlayTogetherButton = null;
        public AchievementPopup AchievementPopup = null;
        public NotificationQueueManager NotificationQueueManager = null;
        private MainMenu MainMenu = null;
        private MapEventsManager mapEventsManager = null;
        private MapEventsDesert mapEventsDesert = null;
        private LoadingModal modal;
        public NetworkMode Mode = new();

        public static IServiceProvider Services { get; private set; } = null!;
        public static string GameVersion { get; private set; } = string.Empty;

        internal static void RefreshGameVersion()
        {
            if (!string.IsNullOrWhiteSpace(GameVersion))
            {
                return;
            }

            try
            {
                GameVersion = Application.version ?? string.Empty;
            }
            catch
            {
                GameVersion = string.Empty;
            }
        }

        internal static new ManualLogSource Log;
        public static float PLAYER_FEET_OFFSET_Y = 1.50f;

        public static bool CAN_SPAWN_PICKUPS = false;
        public static bool CAN_SPAWN_CHESTS = false;
        public static bool CAN_SEND_MESSAGES = true;
        public static bool CAN_ENEMY_EXPLODE = false;
        public static bool CAN_ENEMY_USE_SPECIAL_ATTACK = false;
        public bool CAN_SPAWN_TORNADOES = false;
        public bool CAN_START_STOP_STORMS = false;
        public bool CAN_DAMAGE_ENEMIES = false;
        public bool IS_HOST_READY = false;
        public bool IS_MANUAL_INVINCIBLE = false;
        public bool IS_NETPLAYER_ADDING_TOME = false;

        /// <summary>FIX P1-10: a skipped restore silences this peer for the run. Restores the previous value so scopes nest.</summary>
        public readonly struct OutboundSuppression : IDisposable
        {
            private readonly bool previous;

            internal OutboundSuppression(bool previous)
            {
                this.previous = previous;
            }

            public void Dispose()
            {
                CAN_SEND_MESSAGES = previous;
            }
        }

        /// <summary>Always use with <c>using</c>.</summary>
        public static OutboundSuppression SuppressOutbound()
        {
            var scope = new OutboundSuppression(CAN_SEND_MESSAGES);
            CAN_SEND_MESSAGES = false;
            return scope;
        }

        public uint? CurrentReviver = null;
        public uint? CurrentReviverOwner = null;

        private Vector3 WorldSize = Vector3.zero;
        public Vector3 OriginalWorldSize = Vector3.zero;
        public bool HasDungeonTimerStarted = false;

        private readonly ConcurrentDictionary<string, GameObject> prefabs = new();

        private Il2CppSystem.Action originalDiedAction = null;
        private Il2CppSystem.Action<WeaponBase> originalWeaponAddedAction = null;
        private Il2CppSystem.Action<EStat> originalStatUpdateAction = null;
        private Il2CppSystem.Action<EStat> originalStatInventoryChangedAction = null;
        private Il2CppSystem.Action<EStat> originalItemStatsChangedAction = null;
        private Il2CppSystem.Action<int> originalXpLevelUpAction = null;
        private Il2CppSystem.Action<PlayerHealth> originalHealthMaxValuesChangedAction = null;
        private Il2CppSystem.Action<PlayerHealth, float, bool> originalHealthHealAction = null;
        private Il2CppSystem.Action<PlayerHealth, DamageContainer, bool> originalHealthTakeDamageAction = null;
        private Il2CppSystem.Action<PlayerHealth> originalHealthOverhealUpdateAction = null;
        private Il2CppSystem.Action<PlayerInventory, int> originalGoldChangeAction = null;
        private Il2CppSystem.Action<PlayerInventory> originalPlayerInventoryInitializedAction = null;

        // Separate flag / depth counter: saved originals can legitimately be null, and scopes may nest.
        private bool hasPreventedDeath = false;
        private int inventoryActionSuppressionDepth = 0;

        private static int distanceTargetFrame = -1;
        private static Vector3 distanceTarget;

        public override void Load()
        {
            Instance = this;

            Log = base.Log;
            Log.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} is loaded!");

            RefreshGameVersion();
            ModConfig.Initialize(Config);

            Helpers.UnityDiagnostics.EnableStackTraces();
            Log.LogInfo($"Player name set to: {ModConfig.PlayerName.Value}");

            // Caught at the call site: a MissingMethodException is thrown at JIT time. Fully qualified: "Services." binds to Plugin.Services.
            try
            {
                OmniBonk.Services.UnityExceptionDiagnostics.Hook();
            }
            catch (System.Exception ex)
            {
                Log.LogWarning($"[unity-exc] Diagnostic unavailable, continuing without it: {ex.GetType().Name}: {ex.Message}");
            }

            // Same call-site guard as above.
            try
            {
                OmniBonk.Services.LogCaptureDiagnostics.Report();
            }
            catch (System.Exception ex)
            {
                Log.LogWarning($"[log-capture] Diagnostic unavailable, continuing without it: {ex.GetType().Name}: {ex.Message}");
            }

            ClassInjector.RegisterTypeInIl2Cpp<NetPlayer>();
            ClassInjector.RegisterTypeInIl2Cpp<CoroutineRunner>();
            ClassInjector.RegisterTypeInIl2Cpp<MainThreadDispatcher>();
            ClassInjector.RegisterTypeInIl2Cpp<NetworkHandler>();
#if DEBUG
            ClassInjector.RegisterTypeInIl2Cpp<Scripts.Bot.BotController>();
#endif
            ClassInjector.RegisterTypeInIl2Cpp<PlayerInterpolator>();
            ClassInjector.RegisterTypeInIl2Cpp<EnemyInterpolator>();
            ClassInjector.RegisterTypeInIl2Cpp<BossOrbInterpolator>();
            ClassInjector.RegisterTypeInIl2Cpp<ProjectileInterpolator>();
            ClassInjector.RegisterTypeInIl2Cpp<TumbleWeedInterpolator>();
            ClassInjector.RegisterTypeInIl2Cpp<NetPlayersDisplayer>();
            ClassInjector.RegisterTypeInIl2Cpp<NetPlayerCard>();
            ClassInjector.RegisterTypeInIl2Cpp<DisplayBar>();
            ClassInjector.RegisterTypeInIl2Cpp<CustomInventoryHud>();
            ClassInjector.RegisterTypeInIl2Cpp<CameraSwitcher>();
            ClassInjector.RegisterTypeInIl2Cpp<WorldPingController>();
            ClassInjector.RegisterTypeInIl2Cpp<PlayTogetherButton>();
            ClassInjector.RegisterTypeInIl2Cpp<CustomButton>();
            ClassInjector.RegisterTypeInIl2Cpp<ModalBase>();
            ClassInjector.RegisterTypeInIl2Cpp<Scripts.Modal.LobbyPanel>();
            ClassInjector.RegisterTypeInIl2Cpp<LoadingModal>();
            ClassInjector.RegisterTypeInIl2Cpp<ChangelogModal>();
            ClassInjector.RegisterTypeInIl2Cpp<VersionMismatchModal>();
            ClassInjector.RegisterTypeInIl2Cpp<TeamRunSummaryPanel>();
            ClassInjector.RegisterTypeInIl2Cpp<TargetSwitcher>();
            ClassInjector.RegisterTypeInIl2Cpp<TargetSwitcherManager>();
            ClassInjector.RegisterTypeInIl2Cpp<EnemyInterpolatorManager>();
            ClassInjector.RegisterTypeInIl2Cpp<SteamTicker>();

            // Not MonoBehaviours, but Steamworks callback subclasses; still need IL2CPP registration.
            ClassInjector.RegisterTypeInIl2Cpp<Services.SteamCallResult>();
            ClassInjector.RegisterTypeInIl2Cpp<Services.SteamCallback>();
            ClassInjector.RegisterTypeInIl2Cpp<InteractableReviver>();
            ClassInjector.RegisterTypeInIl2Cpp<NotificationQueueManager>();

            var services = new ServiceCollection();

            services.AddSingleton(Log);
            services.AddSingleton<IWebsocketClientService, WebsocketClientService>();

            services.AddSingleton<IUdpClientService, UdpClientService>();

            // Forwards to the existing singleton (never a second socket); chosen once so it cannot change mid-session.
            services.AddSingleton<INetTransport>(sp =>
                Configuration.ModConfig.UseSteamTransport.Value
                    ? sp.GetRequiredService<ISteamNetTransport>()
                    : sp.GetRequiredService<IUdpClientService>());

            services.AddSingleton<INetMessageRouter, NetMessageRouter>();

            services.AddSingleton<IStateBroadcastService, StateBroadcastService>();
            services.AddSingleton<IPlayerManagerService, PlayerManagerService>();
            services.AddSingleton<IEnemyManagerService, EnemyManagerService>();
            services.AddSingleton<IPlayerStatsSyncService, PlayerStatsSyncService>();
            services.AddSingleton<IDesyncDetectorService, DesyncDetectorService>();
            services.AddSingleton<IProjectileManagerService, ProjectileManagerService>();
            services.AddSingleton<ISynchronizationService, SynchronizationService>();
            services.AddSingleton<IPickupManagerService, PickupManagerService>();
            services.AddSingleton<IChestManagerService, ChestManagerService>();
            services.AddSingleton<ISpawnedObjectManagerService, SpawnedObjectManagerService>();
            services.AddSingleton<IFinalBossOrbManagerService, FinalBossOrbManagerService>();
            services.AddSingleton<ILocalizationService, LocalizationService>();
            services.AddSingleton<IGameBalanceService, GameBalanceService>();
            services.AddSingleton<IChangelogService, ChangelogService>();
            services.AddSingleton<IEncounterService, EncounterService>();
            services.AddSingleton<IReadinessService, ReadinessService>();
            services.AddSingleton<ILobbyViewService, LobbyViewService>();
            services.AddSingleton<IUiAssetService, UiAssetService>();
            services.AddSingleton<ITrackerService, TrackerService>();
            services.AddSingleton<ILobbySettingsService, LobbySettingsService>();
            services.AddSingleton<IItemProjectileVisualService, ItemProjectileVisualService>();
            services.AddSingleton<IEndlessRunService, EndlessRunService>();
            services.AddSingleton<ITeamRunStatsTrackerService, TeamRunStatsTrackerService>();
            services.AddSingleton<ITeamPauseService, TeamPauseService>();
            services.AddSingleton<IPlayerStasisService, PlayerStasisService>();
            services.AddSingleton<ISteamService, SteamService>();
            services.AddSingleton<ISteamLobbyService, SteamLobbyService>();
            services.AddSingleton<ISteamAvatarService, SteamAvatarService>();

            services.AddSingleton<ISteamNetTransport, SteamNetTransport>();
            services.AddSingleton<ISteamNetSessionService, SteamNetSessionService>();
            services.AddSingleton<SteamNetSelfTest>();
            services.AddSingleton<SteamLobbySelfTest>();
            services.AddSingleton<SteamLobbyPresenceService>();
            services.AddSingleton<SteamInviteService>();
            services.AddSingleton<SteamPersonaService>();
            services.AddSingleton<INetplaySessionService, NetplaySessionService>();
            services.AddSingleton<IDiscordRichPresenceService, DiscordRichPresenceService>();
            services.AddSingleton<ICustomMusicService, CustomMusicService>();

            Services = services.BuildServiceProvider();

            // Not from the constructor: a DI cycle deadlocks startup.
            Services.GetRequiredService<ILobbyViewService>().SubscribeToLobbyMessages();


            _ = Services.GetRequiredService<ISynchronizationService>();
            _ = Services.GetRequiredService<IItemProjectileVisualService>(); // Eager: it subscribes in its constructor.
            Services.GetRequiredService<IDiscordRichPresenceService>().Start();
            Services.GetRequiredService<ICustomMusicService>().StartBackgroundSync();
            try
            {
                var harmony = new HarmonyLib.Harmony(MyPluginInfo.PLUGIN_GUID);
                harmony.PatchAll();
            }
            catch (Exception ex)
            {
                Log.LogError($"Harmony patching failed: {ex}");
            }

            // Outside the try on purpose.
            Helpers.EncounterInputGrace.MarkRuntimeReady();

            var go = new GameObject("MainThreadDispatcher");
            GameObject.DontDestroyOnLoad(go);
            go.AddComponent<MainThreadDispatcher>();

            var goNetworkHandler = new GameObject("NetworkHandler");
            GameObject.DontDestroyOnLoad(goNetworkHandler);
            NetworkHandler = goNetworkHandler.AddComponent<NetworkHandler>();
#if DEBUG
            // Read once at load; toggling BotMode needs a restart.
            if (Configuration.ModConfig.BotMode.Value)
            {
                goNetworkHandler.AddComponent<Scripts.Bot.BotController>();
            }
#endif

            var goNetPlayersDisplayer = new GameObject("NetPlayersDisplayer");
            GameObject.DontDestroyOnLoad(goNetPlayersDisplayer);
            NetPlayersDisplayer = goNetPlayersDisplayer.AddComponent<NetPlayersDisplayer>();

            var goCameraSwitcher = new GameObject("CameraSwitcher");
            GameObject.DontDestroyOnLoad(goCameraSwitcher);
            CameraSwitcher = goCameraSwitcher.AddComponent<CameraSwitcher>();

            var goWorldPingController = new GameObject("WorldPingController");
            GameObject.DontDestroyOnLoad(goWorldPingController);
            WorldPingController = goWorldPingController.AddComponent<WorldPingController>();

            var goNotificationQueueManager = new GameObject("NotificationQueueManager");
            GameObject.DontDestroyOnLoad(goNotificationQueueManager);
            NotificationQueueManager = goNotificationQueueManager.AddComponent<NotificationQueueManager>();

            // PERF 1A: one Update for all TargetSwitchers instead of ~600.
            var goTargetSwitcherManager = new GameObject("TargetSwitcherManager");
            GameObject.DontDestroyOnLoad(goTargetSwitcherManager);
            goTargetSwitcherManager.AddComponent<TargetSwitcherManager>();

            var goEnemyInterpolatorManager = new GameObject("EnemyInterpolatorManager");
            GameObject.DontDestroyOnLoad(goEnemyInterpolatorManager);
            goEnemyInterpolatorManager.AddComponent<EnemyInterpolatorManager>();

            // SteamManager initialises after plugin load, so a ticker retries at 1 Hz until it exists.
            var goSteamTicker = new GameObject("SteamTicker");
            GameObject.DontDestroyOnLoad(goSteamTicker);
            goSteamTicker.AddComponent<SteamTicker>();
        }

        public override bool Unload()
        {
            Services?.GetService<ICustomMusicService>()?.Stop();
            Services?.GetService<IDiscordRichPresenceService>()?.Stop();
            return base.Unload();
        }

        public void AddPrefab(GameObject prefab)
        {
            prefabs.TryAdd(prefab.name, prefab);
        }

        public GameObject GetPrefab(string name)
        {
            if (prefabs.TryGetValue(name.Trim(), out var prefab))
            {
                return prefab;
            }

            Plugin.Log.LogWarning($"Prefab not found: {name}");

            return null;
        }

        public void ClearPrefabs()
        {
            prefabs.Clear();
        }

        public void ClearCharacterIcons()
        {
            CharactersIcon.Clear();
        }

        public void AddCharacterIcons(Il2CppSystem.Collections.Generic.List<MyButtonCharacter> characterButtons)
        {
            if (CharactersIcon.Count > 0)
            {
                Log.LogWarning("Character icons already added");
                return;
            }

            foreach (var button in characterButtons)
            {
                var iconObj = UnityEngine.Object.Instantiate(button.i_icon);
                UnityEngine.Object.DontDestroyOnLoad(iconObj);
                CharactersIcon.Add(button.characterData.eCharacter, iconObj);
            }

        }

        public void EnsureFallbackCharacterIcons()
        {
            var dataManager = DataManager.Instance;
            if (dataManager == null || dataManager.characterData == null)
            {
                return;
            }

            foreach (var kv in dataManager.characterData)
            {
                if (CharactersIcon.ContainsKey(kv.Key))
                {
                    continue;
                }

                var iconTex = kv.Value?.icon;
                if (iconTex == null)
                {
                    continue;
                }

                var go = new GameObject($"CharIconFallback_{kv.Key}");
                go.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(go);
                var raw = go.AddComponent<RawImage>();
                raw.texture = iconTex;
                CharactersIcon[kv.Key] = raw;
            }
        }

        public void PreventDeath()
        {
            if (hasPreventedDeath)
            {
                Log.LogWarning("Death already prevented");
                return;
            }

            originalDiedAction = PlayerHealth.A_Died;
            hasPreventedDeath = true;
            PlayerHealth.A_Died = new Action(OnPlayerDied);
        }

        private void OnPlayerDied()
        {
            if (CameraSwitcher == null || CameraSwitcher.IsSpectating)
            {
                return;
            }

            var playerTransform = GameManager.Instance?.player?.transform;
            var deathOrigin = playerTransform != null ? playerTransform.position : Vector3.zero;
            Scripts.CameraSwitcher.EnterSpectatorOnDeath(deathOrigin);
        }

        public void RestoreDeath(bool invokeDeathEvent)
        {
            if (!hasPreventedDeath)
            {
                return;
            }

            if (CameraSwitcher != null)
            {
                CameraSwitcher.ResetToLocalPlayer();
            }

            // Restore first: everything below can throw, and a leaked handler reaches singleplayer.
            var restored = originalDiedAction;
            PlayerHealth.A_Died = restored;
            originalDiedAction = null;
            hasPreventedDeath = false;

            if (!invokeDeathEvent)
            {
                return;
            }

            if (restored == null)
            {
                Log.LogWarning("Cannot invoke the game's death handler: there was none installed when the session started.");
                return;
            }

            // The game's death sequence throws an NRE at Animator.set_speed every session (undiagnosed); contained here.
            try
            {
                GameManager.Instance.player.playerRenderer.gameObject.SetActive(true);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"Could not re-enable the player renderer before the death handler: {ex}");
            }

            // Individually: a multicast Invoke stops at the thrower and could skip GameManager.OnDied (VA 0x180503950).
            // Try around the call: a MissingMethodException from GetInvocationList fires at JIT time.
            try
            {
                InvokeDeathSubscribersIsolated(restored);
            }
            catch (Exception ex)
            {
                Log.LogWarning(
                    $"Could not split the death subscriber list ({ex.GetType().Name}: {ex.Message}); " +
                    "falling back to a single invoke.");

                try
                {
                    restored.Invoke();
                }
                catch (Exception inner)
                {
                    Log.LogWarning($"The game's death handler threw while being restored (invokeDeathEvent): {inner}");
                }
            }
        }

        /// <summary>No <c>GameManager.OnDied</c> fallback: it could run the death animation twice.</summary>
        private static void InvokeDeathSubscribersIsolated(Il2CppSystem.Action subscribers)
        {
            var invocationList = subscribers.GetInvocationList();

            if (invocationList == null || invocationList.Length == 0)
            {
                subscribers.Invoke();
                return;
            }

            for (var i = 0; i < invocationList.Length; i++)
            {
                // TryCast, never a C# cast, on Il2CppInterop proxies.
                var subscriber = invocationList[i]?.TryCast<Il2CppSystem.Action>();
                if (subscriber == null)
                {
                    continue;
                }

                try
                {
                    subscriber.Invoke();
                }
                catch (Exception ex)
                {
                    Log.LogWarning(
                        $"Death subscriber {i + 1} of {invocationList.Length} threw; continuing with the rest: {ex}");
                }
            }
        }

        public AchievementPopup GetAchievementPopup()
        {
            if (AchievementPopup == null)
            {
                var gameObject = Il2CppFindHelper.FindAllGameObjects()
                    .FirstOrDefault(go => go.GetComponent<AchievementPopup>() != null);
                if (gameObject != null)
                {
                    AchievementPopup = gameObject.GetComponent<AchievementPopup>();

                    if (AchievementPopup != null && NotificationQueueManager != null)
                    {
                        NotificationQueueManager.Initialize();
                    }
                }
            }
            return AchievementPopup;
        }

        public MainMenu GetMainMenu()
        {
            return MainMenu;
        }

        public void SetMainMenu(MainMenu mainMenu)
        {
            MainMenu = mainMenu;
        }

        public static bool StartNotification(
            (string tableReference, string tableEntryReference) localizedName,
            (string tableReference, string tableEntryReference) localizedDescription,
            IEnumerable<string> descriptionArgs,
            RandomSfx sfx = null,
            EItem item = EItem.Key
        )
        {
            if (Instance?.NotificationQueueManager == null)
            {
                Log.LogWarning("NotificationQueueManager is not initialized");
                return false;
            }

            Instance.NotificationQueueManager.EnqueueNotification(
                localizedName,
                localizedDescription,
                descriptionArgs,
                sfx,
                item
            );

            return true;
        }

        public static void GoToMainMenu()
        {
            if (GameManager.Instance == null || GameManager.Instance.player == null)
            {
                var menu = Helpers.WindowCast.AsCharacterMenu(WindowManager.activeWindow);
                if (menu != null)
                {
                    menu.b_back.button.onClick.Invoke();
                }

                if (WindowManager.activeWindow.name.Contains("Maps And Stats"))
                {
                    WindowManager.activeWindow.allButtons.ToArray().FirstOrDefault(b => b.name == "B_Back")?.button.onClick.Invoke();
                    Helpers.WindowCast.AsCharacterMenu(WindowManager.activeWindow)?.b_back.button.onClick.Invoke();
                }
            }
            else
            {
                TransitionUI.Instance.LoadMenu();
            }
        }

        public void ShowModal(string message)
        {
            if (modal != null)
            {
                modal.UpdateMessage(message);
                return;
            }
            modal = LoadingModal.Show(message);
        }

        public void HideModal()
        {
            if (modal != null)
            {
                modal.Close();
                modal = null;
            }
        }

        internal bool HasActiveBlockingModal()
        {
            return modal != null;
        }

        /// <summary>Re-entrant; always pair with <see cref="RestorePlayerInventoryActions"/> in a <c>finally</c>, or singleplayer breaks too.</summary>
        public void SavePlayerInventoryActions()
        {
            if (inventoryActionSuppressionDepth == 0)
            {
                originalWeaponAddedAction = WeaponInventory.A_WeaponAdded;
                originalStatUpdateAction = PlayerStatsNew.A_StatUpdate;
                originalStatInventoryChangedAction = StatInventory.A_StatsChanged;
                originalItemStatsChangedAction = ItemInventory.A_StatsChanged;
                originalXpLevelUpAction = PlayerXp.A_LevelUp;
                originalHealthMaxValuesChangedAction = PlayerHealth.A_MaxValuesChanged;
                originalHealthHealAction = PlayerHealth.A_Heal;
                originalHealthTakeDamageAction = PlayerHealth.A_TakeDamage;
                originalHealthOverhealUpdateAction = PlayerHealth.A_OverhealUpdate;
                originalGoldChangeAction = PlayerInventory.A_GoldChange;
                originalPlayerInventoryInitializedAction = MyPlayer.A_PlayerInventoryInitialized;

                WeaponInventory.A_WeaponAdded = null;
                PlayerStatsNew.A_StatUpdate = null;
                StatInventory.A_StatsChanged = null;
                ItemInventory.A_StatsChanged = null;
                PlayerXp.A_LevelUp = null;
                PlayerHealth.A_MaxValuesChanged = null;
                PlayerHealth.A_Heal = null;
                PlayerHealth.A_TakeDamage = null;
                PlayerHealth.A_OverhealUpdate = null;
                PlayerInventory.A_GoldChange = null;
                MyPlayer.A_PlayerInventoryInitialized = null;
            }

            inventoryActionSuppressionDepth++;
        }

        public void RestorePlayerInventoryActions()
        {
            if (inventoryActionSuppressionDepth <= 0)
            {
                Log.LogWarning("Player inventory actions not saved");
                return;
            }

            inventoryActionSuppressionDepth--;
            if (inventoryActionSuppressionDepth > 0)
            {
                return;
            }

            WeaponInventory.A_WeaponAdded = originalWeaponAddedAction;
            PlayerStatsNew.A_StatUpdate = originalStatUpdateAction;
            StatInventory.A_StatsChanged = originalStatInventoryChangedAction;
            ItemInventory.A_StatsChanged = originalItemStatsChangedAction;
            PlayerXp.A_LevelUp = originalXpLevelUpAction;
            PlayerHealth.A_MaxValuesChanged = originalHealthMaxValuesChangedAction;
            PlayerHealth.A_Heal = originalHealthHealAction;
            PlayerHealth.A_TakeDamage = originalHealthTakeDamageAction;
            PlayerHealth.A_OverhealUpdate = originalHealthOverhealUpdateAction;
            PlayerInventory.A_GoldChange = originalGoldChangeAction;
            MyPlayer.A_PlayerInventoryInitialized = originalPlayerInventoryInitializedAction;

            originalWeaponAddedAction = null;
            originalStatUpdateAction = null;
            originalStatInventoryChangedAction = null;
            originalItemStatsChangedAction = null;
            originalXpLevelUpAction = null;
            originalHealthMaxValuesChangedAction = null;
            originalHealthHealAction = null;
            originalHealthTakeDamageAction = null;
            originalHealthOverhealUpdateAction = null;
            originalGoldChangeAction = null;
            originalPlayerInventoryInitializedAction = null;
        }

        /// <summary>Null off the Desert or before they exist (storm messages can arrive late).</summary>
        public MapEventsDesert GetMapEventsDesert()
        {
            if (MapController.currentMap == null || MapController.currentMap.eMap != Assets.Scripts._Data.MapsAndStages.EMap.Desert)
            {
                return null;
            }

            if (mapEventsDesert == null)
            {
                mapEventsDesert = GetMapEventsManager()?.mapEvents?.TryCast<MapEventsDesert>();
            }

            return mapEventsDesert;
        }

        private MapEventsManager GetMapEventsManager()
        {
            if (mapEventsManager == null)
            {
                mapEventsManager = Il2CppFindHelper.FindAllGameObjects()
                    .FirstOrDefault(go => go.GetComponent<MapEventsManager>() != null)
                    ?.GetComponent<MapEventsManager>();
            }
            return mapEventsManager;
        }

        public void ClearMapEventsManager()
        {
            mapEventsManager = null;
            mapEventsDesert = null;
        }

        public void SetWorldSize(Vector3 size)
        {
            WorldSize = size;
        }

        public Vector3 GetWorldSize()
        {
            return WorldSize;
        }

        public void ResetWorldSize()
        {
            WorldSize = Vector3.zero;
            OriginalWorldSize = Vector3.zero;
        }

        public static DistanceToPlayer GetDistanceToPlayer(Vector3 position)
        {
            if (Time.frameCount != distanceTargetFrame)
            {
                var player = GameManager.Instance.player;
                if (player == null)
                {
                    return DistanceToPlayer.Far;
                }

                var target = player.transform.position;
                if (player.IsDead())
                {
                    // FIX P2-1: the spectate target may be a destroyed NetPlayer; fall back to the local player.
                    var cameraSwitcher = Instance?.CameraSwitcher;
                    if (cameraSwitcher != null) // Unity's overloaded == also catches a destroyed object.
                    {
                        if (cameraSwitcher.IsGhostFreeFly && GameManager.Instance?.playerCamera?.camera != null)
                        {
                            target = GameManager.Instance.playerCamera.camera.transform.position;
                        }
                        else
                        {
                            var spectateTarget = cameraSwitcher.GetCurrentTarget();
                            if (spectateTarget != null)
                            {
                                target = spectateTarget.position;
                            }
                        }
                    }
                }

                distanceTarget = target;
                distanceTargetFrame = Time.frameCount;
            }

            var distance = Vector3.Distance(position, distanceTarget);
            if (distance < Tunables.DISTANCE_CLOSE)
            {
                return DistanceToPlayer.Close;
            }
            else if (distance < Tunables.DISTANCE_MEDIUM)
            {
                return DistanceToPlayer.Medium;
            }
            else
            {
                return DistanceToPlayer.Far;
            }
        }

    }
}
