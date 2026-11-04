namespace OmniBonk.Helpers
{
    /// <summary>
    /// Mirrors <c>Interact</c>'s cook guards so a peer that cannot cook opts out of the barrier instead of
    /// soft-locking it. CONFIRMED: <c>CanInteract</c> (0x1804CBCA0) ignores gold; <c>Interact</c> (0x1804CC180),
    /// on <c>!hasItem</c> only, fails silently if gold &lt; price or fewer than 2 unique items of the rarity.
    /// </summary>
    internal static class MicrowaveHelper
    {
        /// <summary>Only meaningful when <c>hasItem</c> is false.</summary>
        internal static bool CanStartCooking(InteractableMicrowave microwave)
        {
            return CanAfford(microwave) && HasEnoughItemsInRarity(microwave);
        }

        /// <summary>Mirrors the first guard in <c>Interact()</c>.</summary>
        internal static bool CanAfford(InteractableMicrowave microwave)
        {
            var inventory = GetInventory();
            if (microwave == null || inventory == null)
            {
                return false;
            }

            return microwave.GetPrice() <= inventory.gold;
        }

        /// <summary>Mirrors the second guard in <c>Interact()</c>.</summary>
        internal static bool HasEnoughItemsInRarity(InteractableMicrowave microwave)
        {
            var inventory = GetInventory();
            if (microwave == null || inventory == null || inventory.itemInventory == null)
            {
                return false;
            }

            return inventory.itemInventory.GetUniqueItemsInRarity(microwave.rarity) >= 2;
        }

        private static PlayerInventory GetInventory()
        {
            var gameManager = GameManager.Instance;
            if (gameManager == null || gameManager.player == null)
            {
                return null;
            }

            return gameManager.player.inventory;
        }
    }
}
