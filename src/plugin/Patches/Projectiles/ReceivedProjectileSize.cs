using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Attacks;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using UnityEngine;

namespace OmniBonk.Patches.Projectiles
{
    /// <summary>
    /// OB-61: the size setup a client skips for a received projectile. <c>SpawnProjectile</c> (0x1804506F0)
    /// scales the root by <c>GetSize()</c> (0x1804503A0); <c>Set</c> (0x18042C870) sets projectileRadius =
    /// baseProjectileRadius x size; <c>TryInit</c> of Arrow (0x1804E0CA0), Bananarang (0x1804E3970) and Axe (0x1804E1990)
    /// scale the trail (Axe: size x 0.25, .rdata 0x18262EC44).
    /// </summary>
    internal static class ReceivedProjectileSize
    {
        private const float AXE_TRAIL_WIDTH = 0.25f;

        internal static void Apply(ProjectileBase projectile, WeaponAttack attack, WeaponBase weapon)
        {
            if (projectile == null || attack == null || weapon == null)
            {
                return;
            }

            var size = attack.GetSize();
            Helpers.ProjectileSizeDiagnostics.Applied(size);

            if (projectile.baseProjectileRadius <= 0f)
            {
                projectile.baseProjectileRadius = projectile.projectileRadius;
            }

            projectile.projectileRadius = projectile.baseProjectileRadius * size;

            if (projectile.GetComponent<ProjectileMines>() != null
                || projectile.GetComponent<ProjectilePoisonFlask>() != null
                || projectile.GetComponent<ProjectileRocket>() != null)
            {
                return;
            }

            projectile.transform.localScale *= size;

            var attackSize = WeaponUtility.GetAttackSizeMultiplier(weapon);

            var arrow = projectile.GetComponent<ProjectileArrow>();
            if (arrow != null && arrow.trailRenderer != null)
            {
                arrow.trailRenderer.startWidth *= attackSize;
                return;
            }

            var banana = projectile.GetComponent<ProjectileBanana>();
            if (banana != null && banana.trailRenderer != null)
            {
                banana.trailRenderer.startWidth *= attackSize;
                return;
            }

            var axe = projectile.GetComponent<ProjectileAxe>();
            if (axe != null && axe.trailRenderer != null)
            {
                axe.trailRenderer.startWidth = attackSize * AXE_TRAIL_WIDTH;
            }
        }
    }
}
