using System.Collections.Generic;
using System.Linq;

namespace OmniBonk.Services
{
    public interface ILocalizationService
    {
        public string GetCustomLocalizedString(string category, string key);
        public void EnqueueNextLocalizedDescription(IEnumerable<string> descriptionArgs);

        public string GetNextCustomLocalizedDescription(string category, string key);
    }
    public class LocalizationService : ILocalizationService
    {
        public readonly Dictionary<(string, string), string> LocalizationOverrides = new()
        {
            { ("OmniBonk", "MatchSuccess"), "Матч" },
            { ("OmniBonk", "MatchSuccessDesc"), "Вы вошли как {0} в лобби ({1} игр.)!" },
            { ("OmniBonk", "PlayerDisconnected"), "Отключение" },
            { ("OmniBonk", "PlayerDisconnected_Description"), "Игрок {0} отключился" },
            { ("OmniBonk", "AllPlayerDisconnected"), "Отключение" },
            { ("OmniBonk", "AllPlayerDisconnected_Description"), "Все игроки покинули лобби!" },
            { ("OmniBonk", "HostDisconnected"), "Отключение" },
            { ("OmniBonk", "HostDisconnected_Description"), "Хост отключился!" },
            { ("OmniBonk", "ClientDisconnected"), "Отключение" },
            { ("OmniBonk", "ClientDisconnected_Description"), "Клиент отключился" },
            { ("OmniBonk", "FriendliesHostSuccess"), "Кооп-лобби" },
            { ("OmniBonk", "FriendliesHostSuccessDesc"), "Лобби создано" },
            { ("OmniBonk", "FriendliesClientSuccess"), "Кооп-лобби" },
            { ("OmniBonk", "FriendliesClientSuccessDesc"), "Вы вошли в лобби {0}" },
            { ("OmniBonk", "FriendliesClientJoinSuccess"), "Кооп-лобби" },
            { ("OmniBonk", "FriendliesClientJoinSuccessDesc"), "{0} присоединился" },
            { ("OmniBonk", "VersionMismatch"), "Несовпадение версий" },
            { ("OmniBonk", "VersionMismatch_Description"), "У игрока {0} другая версия мода. Для старта у всех должна быть одинаковая версия." },
            { ("OmniBonk", "BuybackToastTitle"), "Выкуп" },
            { ("OmniBonk", "BuybackToastDesc"), "{0} выкупился за {1} золота!" }
        };

        private readonly Queue<IEnumerable<string>> NextLocalizedDescription = new();

        public string GetCustomLocalizedString(string category, string key)
        {
            if (LocalizationOverrides.TryGetValue((category, key), out var localizedValue))
            {
                return localizedValue;
            }
            return string.Empty;
        }

        public void EnqueueNextLocalizedDescription(IEnumerable<string> descriptionArgs)
        {
            NextLocalizedDescription.Enqueue(descriptionArgs);
        }

        public string GetNextCustomLocalizedDescription(string category, string key)
        {
            var customString = GetCustomLocalizedString(category, key);
            if (string.IsNullOrEmpty(customString))
            {
                return "";
            }

            if (NextLocalizedDescription.Count > 0)
            {
                var args = NextLocalizedDescription.Dequeue();
                try
                {
                    return string.Format(customString, args.ToArray());
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogError($"Error formatting localized string: {ex.Message}");
                    return customString;
                }
            }

            return customString;
        }
    }
}
