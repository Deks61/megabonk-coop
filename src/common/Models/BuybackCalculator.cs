using System;
using System.Collections.Generic;

namespace OmniBonk.Common.Models
{
    public static class BuybackCalculator
    {
        public const int BaseCost = 50;
        public const int CostPerLevel = 20;
        public const float RepeatBuybackStep = 0.25f;
        public const float MinMultiplier = 0.1f;

        /// <summary>Weight per <c>EItemRarity</c> integer value (0=Common, 1=Rare, 2=Epic, 3=Legendary, 4=Corrupted, 5=Quest).</summary>
        public static int GetRarityWeight(int rarity) => rarity switch
        {
            0 => 15,  // Common
            1 => 35,  // Rare
            2 => 75,  // Epic
            3 => 160, // Legendary
            4 => 120, // Corrupted
            5 => 50,  // Quest
            _ => 0
        };

        public static int CalculateCost(
            int level,
            IReadOnlyDictionary<int, int>? rarityCounts,
            int buybacksUsed,
            float multiplier = 1f)
        {
            var clampedLevel = Math.Max(0, level);
            var clampedBuybacks = Math.Max(0, buybacksUsed);
            var clampedMultiplier = float.IsNaN(multiplier) || float.IsInfinity(multiplier)
                ? 1f
                : Math.Max(MinMultiplier, multiplier);

            long itemCost = 0;
            if (rarityCounts != null)
            {
                foreach (var kvp in rarityCounts)
                {
                    if (kvp.Value <= 0)
                    {
                        continue;
                    }

                    var weight = GetRarityWeight(kvp.Key);
                    if (weight > 0)
                    {
                        itemCost += (long)kvp.Value * weight;
                    }
                }
            }

            double rawBase = BaseCost + (double)CostPerLevel * clampedLevel + itemCost;
            double repeatFactor = 1.0 + RepeatBuybackStep * clampedBuybacks;
            double rawTotal = rawBase * repeatFactor * clampedMultiplier;
            double rounded = Math.Round(rawTotal / 5.0, MidpointRounding.AwayFromZero) * 5.0;

            return (int)Math.Clamp(rounded, 0.0, int.MaxValue);
        }
    }
}
