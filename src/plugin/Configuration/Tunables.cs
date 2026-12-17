namespace OmniBonk.Configuration
{
    /// <summary><c>const</c>, not <see cref="ModConfig"/>: player edits would cause hangs and desyncs. None changes the wire format.</summary>
    internal static class Tunables
    {
        #region Send rates

        /// <summary>Own player state to host, Hz. Unreliable, superseded each tick.</summary>
        internal const float LOBBY_UPDATE_TICK_RATE = 60f;

        /// <summary>Hz. The dominant bandwidth cost; also the <c>EnemyDamageAggregator</c> flush cadence.</summary>
        internal const float ENEMY_UPDATE_TICK_RATE = 40f;

        /// <summary>Host projectile snapshots, Hz.</summary>
        internal const float PROJECTILE_UPDATE_TICK_RATE = 20f;

        /// <summary>Host tumbleweed state, Hz (Desert only).</summary>
        internal const float TUMBLEWEED_UPDATE_TICK_RATE = 20f;

        #endregion

        #region Enemy delta stream

        /// <summary>Min move, world units, to include an enemy in the delta. Cheapest, risk-free bandwidth lever.</summary>
        internal const float ENEMY_POSITION_THRESHOLD = 0.1f;

        /// <summary>Min rotation, degrees, to include an enemy in the delta.</summary>
        internal const float ENEMY_YAW_THRESHOLD = 5.0f;

        /// <summary>Min HP change to include an enemy. Do not raise: suppressed changes look like enemies that won't die.</summary>
        internal const ushort ENEMY_HP_THRESHOLD = 1;

        /// <summary>Measured serialized size of one <c>EnemyModel</c>, bytes. Re-measure if its shape changes.</summary>
        internal const int ENEMY_MODEL_WIRE_BYTES = 19;

        /// <summary>Byte budget for one enemy tick, before splitting.</summary>
        internal const int MAX_ENEMY_TICK_BYTES = 3600;

        /// <summary>Derived enemy cap per tick (currently 189), regardless of how many are alive.</summary>
        internal const int MAX_ENEMIES_PER_TICK = MAX_ENEMY_TICK_BYTES / ENEMY_MODEL_WIRE_BYTES;

        /// <summary>Ticks before an unchanged enemy is re-sent. Correctness bound for lost unreliable packets.</summary>
        internal const int ENEMY_REFRESH_PERIOD_TICKS = 40;

        /// <summary>Queued enemy spawns a client applies per frame.</summary>
        internal const int MAX_ENEMY_SPAWNS_PER_FRAME = 32;

        #endregion

        #region Transport

        /// <summary>Keep below MTU: LiteNetLib fragments reliable only, so larger unreliable sends are lost.</summary>
        internal const int MAX_PACKET_SIZE_BYTES = 1000;

        /// <summary>Steam transport promotes unreliable sends above this to reliable, bytes. Backstop; logs when it fires.</summary>
        internal const int MAX_UNRELIABLE_BYTES = 1200;

        /// <summary>Both SendRateMin and Max: Steam's 256 KB/s default was too low for large swarms. <b>UNVERIFIED</b> in play.</summary>
        internal const int STEAM_SEND_RATE_BYTES_PER_SECOND = 512 * 1024;

        /// <summary>Steam send buffer size per connection, bytes (raised from Steam's 512 KB default).</summary>
        internal const int STEAM_SEND_BUFFER_BYTES = 2 * 1024 * 1024;

        /// <summary>Pending unreliable bytes above which unreliable sends are shed to protect reliable control traffic.</summary>
        internal const int STEAM_UNRELIABLE_DROP_PENDING_BYTES = 64 * 1024;

        /// <summary>Steam queue time (ms) above which unreliable sends are shed.</summary>
        internal const float STEAM_UNRELIABLE_DROP_QUEUE_MS = 150f;

        /// <summary>Max queued reliable messages per peer when SendMessageToConnection returns LimitExceeded.</summary>
        internal const int STEAM_MAX_RELIABLE_RETRY_QUEUE = 512;

        #endregion

        #region Distance throttling

        /// <summary>Within this distance an entity updates every tick.</summary>
        internal const float DISTANCE_CLOSE = 25f;

        /// <summary>Beyond this an entity is <c>Far</c>: updates dropped but still drawn (OB-30).</summary>
        internal const float DISTANCE_MEDIUM = 60f;

        /// <summary><c>Medium</c>-distance update interval, seconds.</summary>
        internal const float MEDIUM_DISTANCE_UPDATE_INTERVAL_SECONDS = 1f;

        #endregion

        #region Session timing

        /// <summary>Delay between readiness re-reports, seconds. Needed even on clean links.</summary>
        internal const float READY_RETRY_SECONDS = 2f;

        /// <summary>Readiness re-report attempts. Lowering this turns hiccups into hangs.</summary>
        internal const int READY_RETRY_ATTEMPTS = 15;

        /// <summary>Host stage timer broadcast cadence, seconds (Unreliable).</summary>
        internal const float STAGE_TIMER_SYNC_INTERVAL_SECONDS = 1.0f;

        /// <summary>Client drift threshold before snapping local MyTime timers, seconds.</summary>
        internal const float STAGE_TIMER_DRIFT_THRESHOLD_SECONDS = 0.5f;

        /// <summary>Maximum half-RTT compensation applied to incoming StageTimerSync packets, seconds.</summary>
        internal const float STAGE_TIMER_MAX_HALF_RTT_SECONDS = 0.25f;

        /// <summary>Periodic PlayerProgressCheckpoint upload cadence, seconds.</summary>
        internal const float STASIS_CHECKPOINT_INTERVAL_SECONDS = 15f;

        /// <summary>Post-rejoin invulnerability grace period, seconds.</summary>
        internal const float REJOIN_GRACE_SECONDS = 3f;

        #endregion

        #region Spawn fairness (OB-11)

        /// <summary><b>UNVERIFIED</b>: the game's own distances were not decompiled.</summary>
        internal const float MIN_BOSS_RING_RADIUS = 20f;

        /// <summary>Max ring radius, world units. Coffin spawns otherwise derive radii of hundreds.</summary>
        internal const float MAX_BOSS_RING_RADIUS = 60f;

        /// <summary>Ring width as a fraction of radius.</summary>
        internal const float BOSS_RING_BAND = 0.35f;

        /// <summary>Sanity bound on world coordinates; rejects free-falling avatars as anchors.</summary>
        internal const float MAX_PLAUSIBLE_WORLD_COORDINATE = 100000f;

        internal const int BOSS_RING_ATTEMPTS = 50;

        #endregion

        #region Balance

        /// <summary>Extra enemy HP per additional player, fraction. Read on both peers, so builds must match.</summary>
        internal const float HP_SCALING_PER_ADDITIONAL_PLAYER = 0.1f;

        /// <summary>Capped at two players so stacking never beats splitting up. Host only. Untuned.</summary>
        internal const float SHRINE_DUO_CHARGE_SPEED = 1.5f;

        /// <summary>Players counted toward <see cref="SHRINE_DUO_CHARGE_SPEED"/>; more add nothing.</summary>
        internal const int SHRINE_DUO_MAX_CHARGERS = 2;

        #endregion

        #region Diagnostics

        /// <summary>Bandwidth/allocation report cadence, seconds.</summary>
        internal const float DIAGNOSTIC_REPORT_INTERVAL_SECONDS = 10f;

        #endregion

        #region Endless Run scaling (Phase 4)

        /// <summary>Compounding enemy HP/damage multipliers per boss loop cleared. All peers must run the same build.</summary>
        internal const float ENDLESS_LOOP_HP_MULTIPLIER = 1.5f;
        internal const float ENDLESS_LOOP_DAMAGE_MULTIPLIER = 1.25f;

        #endregion
    }
}
