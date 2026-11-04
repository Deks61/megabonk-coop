namespace OmniBonk.Helpers
{
    /// <summary>
    /// <c>RunStats.OnEnemyDamaged</c> (VA <c>0x180411930</c>) uses damageSource as a dictionary key
    /// unchecked, so null throws inside <c>Enemy.Damage</c> and the damage is lost.
    /// </summary>
    internal static class DamageSourceHelper
    {
        internal static string Normalize(string damageSource)
        {
            return damageSource ?? string.Empty;
        }
    }
}
