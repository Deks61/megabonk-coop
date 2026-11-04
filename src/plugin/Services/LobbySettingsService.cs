using BepInEx.Logging;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Configuration;
using OmniBonk.Patches;

namespace OmniBonk.Services
{
    /// <summary>The host's <c>[Lobby]</c> config; clients never read their own, all off until the host's arrives.</summary>
    public interface ILobbySettingsService
    {
        bool NoProjectileCap { get; }

        bool NoEnemyCap { get; }

        bool EndlessEnabled { get; }

        bool ShrineDuoBoost { get; }

        /// <summary>OB-65: under Shared XP only the lobby setting decides, so no peer waits at the barrier.</summary>
        bool SkipsChestAnimation();

        /// <summary>Host only, just before <c>RunStarted</c>.</summary>
        void BroadcastToClients();

        void Reset();
    }

    internal class LobbySettingsService : ILobbySettingsService
    {
        private readonly INetTransport transport;
        private readonly ManualLogSource logger;

        private LobbySettings current = new();

        public LobbySettingsService(INetTransport transport, ManualLogSource logger)
        {
            this.transport = transport;
            this.logger = logger;
            EventManager.SubscribeLobbySettingsEvents(OnReceivedLobbySettings);
        }

        public bool NoProjectileCap => current.NoProjectileCap;

        public bool NoEnemyCap => current.NoEnemyCap;

        public bool EndlessEnabled => current.EndlessEnabled;

        public bool ShrineDuoBoost => current.ShrineDuoBoost;

        public bool SkipsChestAnimation()
        {
            if (current.SkipChestAnimation)
            {
                return true;
            }

            if (current.SharedExperience)
            {
                return false;
            }

            return SaveManager.Instance?.config?.cfGameSettings?.skip_chest_animation == 1;
        }

        public void BroadcastToClients()
        {
            current = new LobbySettings
            {
                NoProjectileCap = ModConfig.NoProjectileCap.Value,
                EndlessEnabled = ModConfig.EndlessRun.Value,
                SharedExperience = ModConfig.EnabledSharedExperience.Value,
                NoEnemyCap = ModConfig.NoEnemyCap.Value,
                SkipChestAnimation = ModConfig.SkipChestAnimation.Value,
                ShrineDuoBoost = ModConfig.ShrineDuoBoost.Value,
            };

            // At run start: the toggle lives in the open lobby.
            Plugin.Instance.Mode.EnabledSharedExperience = current.SharedExperience;
            Patches.Enemies.EnemyPoolSize.Apply(current.NoEnemyCap);

            transport.SendToAllClients(current, NetDelivery.ReliableOrdered);
            logger.LogInfo($"[lobby-settings] Host settings for this session: {Describe(current)}.");
        }

        private void OnReceivedLobbySettings(LobbySettings settings)
        {
            current = settings ?? new LobbySettings();
            Plugin.Instance.Mode.EnabledSharedExperience = current.SharedExperience;
            Patches.Enemies.EnemyPoolSize.Apply(current.NoEnemyCap);
            logger.LogInfo($"[lobby-settings] Applying the host's settings: {Describe(current)}.");
        }

        public void Reset()
        {
            current = new LobbySettings();
            NoProjectileCapPatches.RestoreAll();
            Patches.Enemies.EnemyPoolSize.Restore();
        }

        private static string Describe(LobbySettings settings)
            => $"no projectile cap {(settings.NoProjectileCap ? "ON" : "off")}, endless {(settings.EndlessEnabled ? "ON" : "off")}, "
               + $"shared experience {(settings.SharedExperience ? "ON" : "off")}, no enemy cap {(settings.NoEnemyCap ? "ON" : "off")}, "
               + $"skip chest animation {(settings.SkipChestAnimation ? "ON" : "off")}, duo shrines {(settings.ShrineDuoBoost ? "ON" : "off")}";
    }
}
