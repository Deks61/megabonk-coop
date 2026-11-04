using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches.MapGeneration
{
    [HarmonyPatch(typeof(MapGenerator))]
    internal static class MapGeneratorPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetRequiredService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetRequiredService<IPlayerManagerService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(MapGenerator.GenerateMap), [typeof(int)])]
        public static void GenerateMap_Prefix(ref int seed)
        {
            if (!synchronizationService.HasNetplaySessionInitialized())
            {
                return;
            }

            seed = playerManagerService.GetSeed();
        }

    }
}
